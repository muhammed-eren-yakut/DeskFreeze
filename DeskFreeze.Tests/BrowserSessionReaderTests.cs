using System.Buffers.Binary;
using System.Text;
using DeskFreeze.Services;
using Xunit;

namespace DeskFreeze.Tests;

public sealed class BrowserSessionReaderTests
{
    [Fact]
    public void ParseSnssSession_ExtractsOpenTabs_RemovesClosedTabs_AndFiltersInternalUrls()
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);

        // Header: "SNSS" + version 1
        bw.Write("SNSS"u8.ToArray());
        bw.Write(1);

        // Tab 1: initial navigation -> then updated navigation (index 1)
        WriteSnssNavCommand(bw, cmdId: 6, tabId: 10, index: 0, "https://old.example.com", "Old");
        WriteSnssNavCommand(bw, cmdId: 6, tabId: 10, index: 1, "https://github.com/deskfreeze", "DeskFreeze Repo");

        // Tab 2: valid http tab
        WriteSnssNavCommand(bw, cmdId: 6, tabId: 20, index: 0, "http://localhost:5173/app", "Local App");

        // Tab 3: closed tab -> should be excluded
        WriteSnssNavCommand(bw, cmdId: 6, tabId: 30, index: 0, "https://closed.example.com", "Closed Tab");
        WriteSnssTabClosedCommand(bw, tabId: 30);

        // Tab 4: chrome:// internal URL -> should be filtered out
        WriteSnssNavCommand(bw, cmdId: 6, tabId: 40, index: 0, "chrome://settings/", "Settings");

        // Tab 5: duplicate URL case-insensitively -> should be deduplicated
        WriteSnssNavCommand(bw, cmdId: 6, tabId: 50, index: 0, "https://GITHUB.COM/deskfreeze", "Dup");

        var tabs = BrowserSessionReader.ParseSnssSession(ms.ToArray(), "Chrome", isTabsFile: false);

        Assert.Equal(2, tabs.Count);
        Assert.Equal("https://github.com/deskfreeze", tabs[0].Url);
        Assert.Equal("DeskFreeze Repo", tabs[0].Title);
        Assert.Equal("Chrome", tabs[0].Browser);

        Assert.Equal("http://localhost:5173/app", tabs[1].Url);
        Assert.Equal("Local App", tabs[1].Title);
    }

    [Fact]
    public void ParseFirefoxJsonLz4_DecompressesAndExtractsActiveEntries()
    {
        const string json = """
            {
              "windows": [
                {
                  "tabs": [
                    {
                      "index": 2,
                      "entries": [
                        { "url": "https://first.example.com", "title": "First" },
                        { "url": "https://mozilla.org/docs", "title": "MDN Docs" }
                      ]
                    },
                    {
                      "index": 1,
                      "entries": [
                        { "url": "about:preferences", "title": "Prefs" }
                      ]
                    }
                  ]
                }
              ]
            }
            """;

        var rawUtf8 = Encoding.UTF8.GetBytes(json);
        var lz4Payload = EncodeLiteralOnlyLz4Block(rawUtf8);

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        bw.Write("mozLz40\0"u8.ToArray());
        bw.Write(rawUtf8.Length);
        bw.Write(lz4Payload);

        var tabs = BrowserSessionReader.ParseFirefoxJsonLz4(ms.ToArray());

        Assert.Single(tabs);
        Assert.Equal("https://mozilla.org/docs", tabs[0].Url);
        Assert.Equal("MDN Docs", tabs[0].Title);
        Assert.Equal("Firefox", tabs[0].Browser);
    }

    [Fact]
    public void ParseSnssSession_SkipsUnknownCommands_AndHandlesVersion3Header()
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);

        // Brave SNSS v3 header
        bw.Write("SNSS"u8.ToArray());
        bw.Write(3);

        // Unknown command 255 & 14 before navigation records
        bw.Write((ushort)5);
        bw.Write((byte)255);
        bw.Write(12345);

        bw.Write((ushort)9);
        bw.Write((byte)14);
        bw.Write(1);
        bw.Write(2);

        WriteSnssNavCommand(bw, cmdId: 6, tabId: 915937231, index: 0, "chrome://newtab/", "Yeni Sekme");
        WriteSnssNavCommand(bw, cmdId: 6, tabId: 915937231, index: 1, "https://www.kariyer.net/", "İş ilanları & Kariyer Tavsiyeleri Kariyer.net'te!");
        WriteSnssNavCommand(bw, cmdId: 6, tabId: 915937232, index: 0, "https://www.youtube.com/", "YouTube");

        var tabs = BrowserSessionReader.ParseSnssSession(ms.ToArray(), "Brave", isTabsFile: false);

        Assert.Equal(2, tabs.Count);
        Assert.Equal("https://www.kariyer.net/", tabs[0].Url);
        Assert.Equal("İş ilanları & Kariyer Tavsiyeleri Kariyer.net'te!", tabs[0].Title);
        Assert.Equal("https://www.youtube.com/", tabs[1].Url);
        Assert.Equal("YouTube", tabs[1].Title);
    }

    [Fact]
    public void FindUrlForTitleInHistoryBytes_MatchesPrecedingHttpUrl_AndCleanBrowserTabTitleStripsMemorySuffix()
    {
        var payload = Encoding.UTF8.GetBytes(
            "\0\0\x05https://www.kariyer.net/İş ilanları & Kariyer Tavsiyeleri Kariyer.net'te!\0\x02https://www.youtube.com/YouTube\0");

        var cleanedKariyer = WindowCaptureService.CleanBrowserTabTitle(
            "İş ilanları & Kariyer Tavsiyeleri Kariyer.net'te! - Bellek kullanımı - 79,0 MB");
        var cleanedYoutube = WindowCaptureService.CleanBrowserTabTitle(
            "YouTube - Bellek kullanımı - 175 MB");

        Assert.Equal("İş ilanları & Kariyer Tavsiyeleri Kariyer.net'te!", cleanedKariyer);
        Assert.Equal("YouTube", cleanedYoutube);

        Assert.Equal(
            "https://www.kariyer.net/",
            BrowserSessionReader.FindUrlForTitleInHistoryBytes(payload, cleanedKariyer));
        Assert.Equal(
            "https://www.youtube.com/",
            BrowserSessionReader.FindUrlForTitleInHistoryBytes(payload, cleanedYoutube));
    }

    private static void WriteSnssNavCommand(BinaryWriter bw, byte cmdId, int tabId, int index, string url, string title)
    {
        using var pickle = new MemoryStream();
        using var pbw = new BinaryWriter(pickle);

        var urlBytes = Encoding.UTF8.GetBytes(url);
        var titleBytes = Encoding.Unicode.GetBytes(title);

        pbw.Write(tabId);
        pbw.Write(index);
        pbw.Write(urlBytes.Length);
        pbw.Write(urlBytes);
        WriteAlign4Padding(pbw, urlBytes.Length);
        pbw.Write(title.Length);
        pbw.Write(titleBytes);
        WriteAlign4Padding(pbw, titleBytes.Length);

        var pickleBody = pickle.ToArray();
        var recordSize = (ushort)(1 + 4 + pickleBody.Length);
        bw.Write(recordSize);
        bw.Write(cmdId);
        bw.Write((uint)pickleBody.Length);
        bw.Write(pickleBody);
    }

    private static void WriteSnssTabClosedCommand(BinaryWriter bw, int tabId)
    {
        bw.Write((ushort)5); // 1 cmdId + 4 tabId
        bw.Write((byte)16);
        bw.Write(tabId);
    }

    private static void WriteAlign4Padding(BinaryWriter bw, int len)
    {
        var rem = len % 4;
        if (rem != 0)
        {
            bw.Write(new byte[4 - rem]);
        }
    }

    private static byte[] EncodeLiteralOnlyLz4Block(byte[] input)
    {
        using var ms = new MemoryStream();
        var len = input.Length;
        if (len < 15)
        {
            ms.WriteByte((byte)(len << 4));
        }
        else
        {
            ms.WriteByte(0xF0);
            var rem = len - 15;
            while (rem >= 255)
            {
                ms.WriteByte(255);
                rem -= 255;
            }
            ms.WriteByte((byte)rem);
        }

        ms.Write(input, 0, input.Length);
        return ms.ToArray();
    }
}
