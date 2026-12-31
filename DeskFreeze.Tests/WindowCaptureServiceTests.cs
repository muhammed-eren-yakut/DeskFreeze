using DeskFreeze.Models;
using DeskFreeze.Services;
using DeskFreeze.Services.Capture;
using Xunit;

namespace DeskFreeze.Tests;

public sealed class WindowCaptureServiceTests
{
    [Fact]
    public void ParseCdpTabsJson_ExtractsOnlyHttpPageTabs_AndDeduplicatesCaseInsensitively()
    {
        const string json = """
            [
              { "type": "page", "title": "GitHub", "url": "https://github.com/openai" },
              { "type": "page", "title": "GitHub Dup", "url": "https://GITHUB.COM/openai" },
              { "type": "page", "title": "Local Dev", "url": "http://localhost:3000/dashboard" },
              { "type": "page", "title": "New Tab", "url": "chrome://newtab/" },
              { "type": "page", "title": "DevTools", "url": "devtools://devtools/bundled/inspector.html" },
              { "type": "service_worker", "title": "SW", "url": "https://example.com/sw.js" },
              { "type": "background_page", "title": "Ext", "url": "https://example.com/ext" }
            ]
            """;

        var tabs = WindowCaptureService.ParseCdpTabsJson(json);

        Assert.Equal(2, tabs.Count);
        Assert.Equal("https://github.com/openai", tabs[0].Url);
        Assert.Equal("GitHub", tabs[0].Title);
        Assert.Equal("http://localhost:3000/dashboard", tabs[1].Url);
        Assert.Equal("Local Dev", tabs[1].Title);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ not an array")]
    [InlineData("{ \"type\": \"page\" }")]
    public void ParseCdpTabsJson_HandlesMalformedOrNonArrayJson_WithoutThrowing(string invalidJson)
    {
        var tabs = WindowCaptureService.ParseCdpTabsJson(invalidJson);
        Assert.Empty(tabs);
    }

    [Theory]
    [InlineData("https://example.com/page", "https://example.com/page")]
    [InlineData("http://localhost:8080", "http://localhost:8080")]
    [InlineData("github.com/user/repo", "https://github.com/user/repo")]
    [InlineData("chrome://settings", null)]
    [InlineData("about:blank", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("file:///C:/Windows", null)]
    [InlineData("search query with spaces", null)]
    public void NormalizeCapturedBrowserUrl_FiltersAndNormalizesCorrectly(string raw, string? expected)
    {
        var result = WindowCaptureService.NormalizeCapturedBrowserUrl(raw);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void ResolveKnownFolderPath_ResolvesFileUri_VirtualClsid_AndLocalizedKnownFolderNames()
    {
        var expectedDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var expectedDocs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        if (!string.IsNullOrWhiteSpace(expectedDesktop))
        {
            Assert.Equal(
                expectedDesktop,
                WindowCaptureService.ResolveKnownFolderPath(new Uri(expectedDesktop).AbsoluteUri, null, null),
                ignoreCase: true);

            Assert.Equal(
                expectedDesktop,
                WindowCaptureService.ResolveKnownFolderPath("", "::{00021400-0000-0000-C000-000000000046}", null),
                ignoreCase: true);

            Assert.Equal(
                expectedDesktop,
                WindowCaptureService.ResolveKnownFolderPath("", null, "Masaüstü"),
                ignoreCase: true);
        }

        if (!string.IsNullOrWhiteSpace(expectedDocs))
        {
            Assert.Equal(
                expectedDocs,
                WindowCaptureService.ResolveKnownFolderPath(null, "::{FDD39AD0-238F-46AF-ADB4-6C85480369C7}", "Belgeler"),
                ignoreCase: true);
        }

        var downloads = WindowCaptureService.ResolveKnownFolderPath("", "::{374DE290-123F-4565-9164-39C4925E467B}", "İndirilenler");
        if (!string.IsNullOrWhiteSpace(downloads))
        {
            Assert.True(Directory.Exists(downloads));
        }
    }

    [Theory]
    [InlineData("Belgeler - Dosya Gezgini", "Belgeler")]
    [InlineData("Belgeler ve 2 diğer sekme - Dosya Gezgini", "Belgeler")]
    [InlineData("Desktop - File Explorer", "Desktop")]
    [InlineData("Documents and 3 more tabs - File Explorer", "Documents")]
    public void CleanExplorerWindowTitle_StripsExplorerSuffixesAndTabCounts(string raw, string expected)
    {
        Assert.Equal(expected, WindowCaptureService.CleanExplorerWindowTitle(raw));
    }

    [Fact]
    public void DeduplicateBrowserAppWindows_RemovesHandledPwaAndBrowserEntries_KeepsNativeApps()
    {
        var browserCapture = new BrowserTabCaptureService(
            errorLogger: (_, _) => { },
            uiaInspector: _ => (null, [], false));

        var pwa = new BrowserWindowInfo(
            new IntPtr(1001),
            "brave",
            @"C:\brave.exe",
            "YouTube",
            100, 100, 1200, 800,
            SavedWindowState.Normal,
            "--profile-directory=Default --app-id=agimnkijcaahngcdmfeangaknmldooml",
            IsPwaByCommandLine: true);

        var result = browserCapture.CaptureAndClassifyBrowsers([pwa], captureBrowserTabs: true);

        Assert.Single(result.PwaAndBrowserApps);
        Assert.Equal("YouTube", result.PwaAndBrowserApps[0].ProcessName);
        Assert.Equal("Brave Web Uygulaması", result.PwaAndBrowserApps[0].WindowTitle);
        Assert.Contains("--app-id=agimnkijcaahngcdmfeangaknmldooml", result.PwaAndBrowserApps[0].Arguments);
        Assert.Empty(result.NormalBrowserTabs);
    }

    [Fact]
    public void ClassifyBrowserWindow_NormalWindowSharingPwaPid_IsClassifiedAsWebSitesNotApps()
    {
        // Senaryo 1: Aynı PID'de --app-id= olsa bile başlığı "YouTube - Brave" ve adres çubuğu olan normal tarayıcı
        var browserCapture = new BrowserTabCaptureService(
            errorLogger: (_, _) => { },
            uiaInspector: _ => ("https://www.youtube.com/", ["YouTube"], true));

        var normalSharingPwaPid = new BrowserWindowInfo(
            new IntPtr(2001),
            "brave",
            @"C:\brave.exe",
            "YouTube - Brave",
            0, 0, 1400, 900,
            SavedWindowState.Maximized,
            "--profile-directory=Default --app-id=cinhimbnkkaeohfgghhklpknlkffjgod",
            IsPwaByCommandLine: true);

        var result = browserCapture.CaptureAndClassifyBrowsers([normalSharingPwaPid], captureBrowserTabs: true);

        Assert.Empty(result.PwaAndBrowserApps);
        Assert.Single(result.NormalBrowserTabs);
        Assert.Equal("https://www.youtube.com/", result.NormalBrowserTabs[0].Url);
        Assert.Equal("YouTube", result.NormalBrowserTabs[0].Title);
    }

    [Fact]
    public void ClassifyBrowserWindow_SimultaneousPwaAndNormalBrowser_SeparatesCleanly()
    {
        // Senaryo 3: 1 PWA (YouTube Music) + 1 normal tarayıcı penceresi (2 sekmeli) aynı anda açık
        var pwaHandle = new IntPtr(3001);
        var normalHandle = new IntPtr(3002);

        var browserCapture = new BrowserTabCaptureService(
            errorLogger: (_, _) => { },
            uiaInspector: bw => bw.Handle == pwaHandle
                ? (null, [], false)
                : ("https://github.com/deskfreeze", ["DeskFreeze", "Google"], true));

        var pwaWin = new BrowserWindowInfo(
            pwaHandle,
            "brave",
            @"C:\brave.exe",
            "YouTube Music",
            50, 50, 1100, 750,
            SavedWindowState.Normal,
            "--profile-directory=Default --app-id=cinhimbnkkaeohfgghhklpknlkffjgod",
            IsPwaByCommandLine: true);

        var normalWin = new BrowserWindowInfo(
            normalHandle,
            "brave",
            @"C:\brave.exe",
            "DeskFreeze - Brave",
            0, 0, 1920, 1080,
            SavedWindowState.Maximized,
            "--profile-directory=Default --app-id=cinhimbnkkaeohfgghhklpknlkffjgod",
            IsPwaByCommandLine: true);

        var result = browserCapture.CaptureAndClassifyBrowsers([pwaWin, normalWin], captureBrowserTabs: true);

        // PWA yalnızca Uygulamalar'da
        Assert.Single(result.PwaAndBrowserApps);
        Assert.Equal("YouTube Music", result.PwaAndBrowserApps[0].ProcessName);
        Assert.Equal("Brave Web Uygulaması", result.PwaAndBrowserApps[0].WindowTitle);

        // Normal tarayıcı sekmesi Web Siteleri'nde, PWA URL'si karışmaz
        Assert.Contains(result.NormalBrowserTabs, t => t.Url == "https://github.com/deskfreeze");
        Assert.DoesNotContain(result.NormalBrowserTabs, t => t.Title.Contains("YouTube Music", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void IsNormalBrowserWindow_MinimizedWindowWithBrowserSuffix_RemainsNormalBrowser()
    {
        // UIA zaman aşımı / simge durumunda (hasAddressBar=false, tabCount=0) ama başlık " - Brave" ile bitiyor
        Assert.True(BrowserTabCaptureService.IsNormalBrowserWindow("Kariyer.net - Brave", hasAddressBar: false, tabCount: 0));
        Assert.True(BrowserTabCaptureService.IsNormalBrowserWindow("Docs - Google Chrome", hasAddressBar: false, tabCount: 0));
        Assert.True(BrowserTabCaptureService.IsNormalBrowserWindow("Mail - Microsoft\u200B Edge", hasAddressBar: false, tabCount: 0));
        Assert.False(BrowserTabCaptureService.IsNormalBrowserWindow("YouTube", hasAddressBar: false, tabCount: 0));

        // OS seviyesi AUMID (_crx_) kesin kanıtı
        Assert.False(BrowserTabCaptureService.IsNormalBrowserWindow("YouTube - Brave", hasAddressBar: true, tabCount: 1, appUserModelId: "Brave._crx_agimnkijcamfeangaknmldooml"));
        Assert.True(BrowserTabCaptureService.IsNormalBrowserWindow("YouTube", hasAddressBar: false, tabCount: 0, appUserModelId: "Brave.UFBO54N55OLLBBCS4TVD5UUEBM"));
        Assert.True(AppWindowCaptureService.MatchesCrxAppId("Brave._crx_agimnkijcamfeangaknmldooml", "agimnkijcaahngcdmfeangaknmldooml"));
        Assert.True(AppWindowCaptureService.MatchesCrxAppId("Brave._crx_cinhimbnkkghhklpknlkffjgod", "cinhimbnkkaeohfgghhklpknlkffjgod"));
        Assert.False(AppWindowCaptureService.MatchesCrxAppId("Brave.UFBO54N55OLLBBCS4TVD5UUEBM", "agimnkijcaahngcdmfeangaknmldooml"));
    }

    [Theory]
    [InlineData("\"C:\\brave.exe\" --profile-directory=Default --app-id=agimnkijcaahngcdmfeangaknmldooml", "--profile-directory=Default --app-id=agimnkijcaahngcdmfeangaknmldooml")]
    [InlineData("\"C:\\chrome.exe\" --app=https://music.youtube.com/", "--app=https://music.youtube.com/")]
    [InlineData("\"C:\\brave.exe\" --profile-directory=\"Profile 1\" --new-window", null)]
    public void ExtractSafePwaArguments_DetectsAndExtractsOnlySafePwaFlags(string cmdLine, string? expected)
    {
        Assert.Equal(expected, AppWindowCaptureService.ExtractSafePwaArguments(cmdLine));
    }

    [Fact]
    public void ExplorerCaptureService_PrefersUnicodeSelfPathOverAnsiLocationUrl_AndExtractsToolbarAddress()
    {
        // Shell COM Türkçe 'ö' karakterini ANSI %F6 olarak döndürdüğünde Self.Path öncelikli olmalı
        var resolved = ExplorerCaptureService.ResolveKnownFolderPath(
            locationUrl: "file:///C:/Users/TestUser/Desktop/Ana%20Klas%F6r",
            selfPath: @"C:\Users\TestUser\Desktop\Ana Klasör",
            locationName: "Ana Klasör");

        Assert.Equal(@"C:\Users\TestUser\Desktop\Ana Klasör", resolved);
        Assert.Equal(@"C:\Users\TestUser\Desktop\Ana Klasör", ExplorerCaptureService.ExtractAddressText(@"Adres: C:\Users\TestUser\Desktop\Ana Klasör"));
        Assert.Equal(@"C:\Users\TestUser\Documents", ExplorerCaptureService.ExtractAddressText(@"Address: C:\Users\TestUser\Documents"));
    }

    [Fact]
    public void FindWebAppIconInUserData_PrefersDefault_AndFallsBackToProfileDirectories()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "DeskFreeze_PwaIcon_" + Guid.NewGuid().ToString("N"));
        try
        {
            const string appId = "agimnkijcaahngcdmfeangaknmldooml";
            var profile2AppDir = Path.Combine(tempRoot, "Profile 2", "Web Applications", $"_crx_{appId}");
            Directory.CreateDirectory(profile2AppDir);
            var profile2Icon = Path.Combine(profile2AppDir, "YouTube.ico");
            File.WriteAllBytes(profile2Icon, [0, 0, 1, 0]);

            // Default'ta yoksa Profile * altından bulmalı
            Assert.Equal(profile2Icon, AppWindowCaptureService.FindWebAppIconInUserData(tempRoot, appId));

            // Default'ta varsa Default öncelikli olmalı
            var defaultAppDir = Path.Combine(tempRoot, "Default", "Web Applications", $"_crx_{appId}");
            Directory.CreateDirectory(defaultAppDir);
            var defaultIcon = Path.Combine(defaultAppDir, "YouTube.ico");
            File.WriteAllBytes(defaultIcon, [0, 0, 1, 0]);

            Assert.Equal(defaultIcon, AppWindowCaptureService.FindWebAppIconInUserData(tempRoot, appId));

            // Mevcut olmayan appId için null dönmeli
            Assert.Null(AppWindowCaptureService.FindWebAppIconInUserData(tempRoot, "nonexistentappid"));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
