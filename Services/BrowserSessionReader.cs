using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace DeskFreeze.Services;

public sealed record BrowserTabInfo(string Url, string Title, string Browser);

public sealed class BrowserSessionReader
{
    private const long MaxSessionFileBytes = 16 * 1024 * 1024;
    private const int HistoryChunkSize = 256 * 1024;
    private const int HistoryOverlapSize = 4 * 1024;

    private static readonly byte[] SnssMagic = "SNSS"u8.ToArray();
    private static readonly byte[] MozLz4Magic = "mozLz40\0"u8.ToArray();

    private readonly Action<string, Exception> _errorLogger;

    public BrowserSessionReader(Action<string, Exception>? errorLogger = null)
    {
        _errorLogger = errorLogger ?? Program.LogError;
    }

    private static (string Process, string DisplayName, string UserDataPath)[] GetChromiumBrowsers()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roamingAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        return
        [
            ("chrome", "Chrome", Path.Combine(localAppData, "Google", "Chrome", "User Data")),
            ("msedge", "Edge", Path.Combine(localAppData, "Microsoft", "Edge", "User Data")),
            ("brave", "Brave", Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data")),
            ("vivaldi", "Vivaldi", Path.Combine(localAppData, "Vivaldi", "User Data")),
            ("opera", "Opera", Path.Combine(roamingAppData, "Opera Software", "Opera Stable"))
        ];
    }

    public IReadOnlyList<BrowserTabInfo> ReadOpenTabs(IReadOnlyCollection<string> runningBrowserProcesses)
    {
        if (runningBrowserProcesses.Count == 0)
        {
            return [];
        }

        var results = new List<BrowserTabInfo>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var roamingAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        foreach (var (proc, displayName, userDataPath) in GetChromiumBrowsers())
        {
            if (!runningBrowserProcesses.Contains(proc, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var tab in ReadChromiumUserData(userDataPath, displayName))
            {
                if (seenUrls.Add(tab.Url))
                {
                    results.Add(tab);
                }
            }
        }

        if (runningBrowserProcesses.Contains("firefox", StringComparer.OrdinalIgnoreCase))
        {
            var ffProfilesRoot = Path.Combine(roamingAppData, "Mozilla", "Firefox", "Profiles");
            foreach (var tab in ReadFirefoxProfiles(ffProfilesRoot))
            {
                if (seenUrls.Add(tab.Url))
                {
                    results.Add(tab);
                }
            }
        }

        return results;
    }

    public IReadOnlyList<BrowserTabInfo> ResolveUrlsForTabTitles(
        string processName,
        IReadOnlyList<string> tabTitles)
    {
        if (tabTitles.Count == 0)
        {
            return [];
        }

        var browser = GetChromiumBrowsers()
            .FirstOrDefault(b => b.Process.Equals(processName, StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrEmpty(browser.UserDataPath) || !Directory.Exists(browser.UserDataPath))
        {
            return [];
        }

        var profileDirs = EnumerateChromiumProfileDirs(browser.UserDataPath);
        var cleanTitles = tabTitles
            .Select(t => t.Trim())
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (cleanTitles.Count == 0)
        {
            return [];
        }

        var matchedByTitle = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var snssTabs = new List<BrowserTabInfo>();

        foreach (var profileDir in profileDirs)
        {
            var remaining = cleanTitles.Where(t => !matchedByTitle.ContainsKey(t)).ToList();
            if (remaining.Count == 0)
            {
                break;
            }

            var historyPath = Path.Combine(profileDir, "History");
            if (File.Exists(historyPath))
            {
                ScanHistoryFileStreaming(historyPath, remaining, matchedByTitle);
            }

            if (cleanTitles.Any(t => !matchedByTitle.ContainsKey(t)))
            {
                var sessionsDir = Path.Combine(profileDir, "Sessions");
                if (Directory.Exists(sessionsDir))
                {
                    foreach (var sessionFile in Directory.EnumerateFiles(sessionsDir, "Session_*")
                        .OrderByDescending(File.GetLastWriteTimeUtc)
                        .Take(3))
                    {
                        var bytes = ReadLockedFileSafely(sessionFile, logIfLocked: false);
                        if (bytes is { Length: > 8 })
                        {
                            snssTabs.AddRange(ParseSnssSession(bytes, browser.DisplayName, isTabsFile: false));
                            break;
                        }
                    }
                }
            }
        }

        var resolved = new List<BrowserTabInfo>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var title in cleanTitles)
        {
            matchedByTitle.TryGetValue(title, out var matchedUrl);

            if (matchedUrl is null)
            {
                var snssMatch = snssTabs.FirstOrDefault(t =>
                    string.Equals(t.Title, title, StringComparison.OrdinalIgnoreCase) ||
                    t.Title.Contains(title, StringComparison.OrdinalIgnoreCase) ||
                    title.Contains(t.Title, StringComparison.OrdinalIgnoreCase));
                matchedUrl = snssMatch?.Url;
            }

            if (!string.IsNullOrWhiteSpace(matchedUrl) && seenUrls.Add(matchedUrl))
            {
                resolved.Add(new BrowserTabInfo(matchedUrl, title, browser.DisplayName));
            }
        }

        return resolved;
    }

    private void ScanHistoryFileStreaming(
        string historyPath,
        IReadOnlyList<string> titles,
        Dictionary<string, string> matchedByTitle)
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"deskfreeze_hist_{Guid.NewGuid():N}.tmp");
        try
        {
            using (var src = new FileStream(historyPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                src.CopyTo(dst);
            }

            var buffer = new byte[HistoryChunkSize + HistoryOverlapSize];
            var carry = 0;

            using var stream = new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            while (true)
            {
                var read = stream.Read(buffer, carry, HistoryChunkSize);
                if (read <= 0)
                {
                    break;
                }

                var total = carry + read;
                var span = buffer.AsSpan(0, total);

                foreach (var title in titles)
                {
                    var found = FindUrlForTitleInHistoryBytes(span, title);
                    if (found is not null)
                    {
                        matchedByTitle[title] = found;
                    }
                }

                if (total > HistoryOverlapSize)
                {
                    Buffer.BlockCopy(buffer, total - HistoryOverlapSize, buffer, 0, HistoryOverlapSize);
                    carry = HistoryOverlapSize;
                }
                else
                {
                    carry = total;
                }
            }
        }
        catch (IOException)
        {
            // Kilitliyse sessizce atla.
        }
        catch (Exception ex)
        {
            _errorLogger("BrowserSessionReader.ScanHistoryFileStreaming", ex);
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // Yoksay.
            }
        }
    }

    internal static string? FindUrlForTitleInHistoryBytes(ReadOnlySpan<byte> historyBytes, string title)
    {
        if (historyBytes.Length < 16 || string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var titleUtf8 = Encoding.UTF8.GetBytes(title);
        if (titleUtf8.Length < 2 || titleUtf8.Length > 1024)
        {
            return null;
        }

        // En güncel eşleşmeleri yakalamak için tüm eşleşmelerden son geçerli http/https URL'yi seç
        string? bestUrl = null;
        var searchStart = 0;

        while (searchStart <= historyBytes.Length - titleUtf8.Length)
        {
            var relIdx = historyBytes[searchStart..].IndexOf(titleUtf8);
            if (relIdx < 0)
            {
                break;
            }

            var matchIdx = searchStart + relIdx;
            searchStart = matchIdx + titleUtf8.Length;

            // SQLite urls tablosunda url sütunu title sütununun hemen öncesinde yer alır
            var lookbackStart = Math.Max(0, matchIdx - 2048);
            var urlCandidate = ExtractPrecedingUrl(historyBytes.Slice(lookbackStart, matchIdx - lookbackStart));
            if (urlCandidate is not null)
            {
                bestUrl = urlCandidate;
            }
        }

        return bestUrl;
    }

    private static string? ExtractPrecedingUrl(ReadOnlySpan<byte> slice)
    {
        var httpsPrefix = "https://"u8;
        var httpPrefix = "http://"u8;

        var idxHttps = slice.LastIndexOf(httpsPrefix);
        var idxHttp = slice.LastIndexOf(httpPrefix);
        var urlStart = Math.Max(idxHttps, idxHttp);
        if (urlStart < 0)
        {
            return null;
        }

        var rawSpan = slice[urlStart..];
        // SQLite urls satırında url ve title sütunları bitişiktir; arada boşluk/kontrol karakteri varsa
        // bu bir alt-metin eşleşmesidir, tam başlık başlangıcı değildir.
        for (var i = 0; i < rawSpan.Length; i++)
        {
            var b = rawSpan[i];
            if (b <= 0x20 || b >= 0x7F)
            {
                return null;
            }
        }

        if (rawSpan.Length < 10)
        {
            return null;
        }

        var candidate = Encoding.ASCII.GetString(rawSpan);
        return IsAllowedWebUrl(candidate) ? candidate : null;
    }

    private static List<string> EnumerateChromiumProfileDirs(string userDataPath)
    {
        var profileDirs = new List<string>();
        var defaultProfile = Path.Combine(userDataPath, "Default");
        if (Directory.Exists(defaultProfile))
        {
            profileDirs.Add(defaultProfile);
        }

        foreach (var dir in Directory.EnumerateDirectories(userDataPath, "Profile *"))
        {
            profileDirs.Add(dir);
        }

        if (Directory.Exists(Path.Combine(userDataPath, "Sessions")) ||
            File.Exists(Path.Combine(userDataPath, "History")))
        {
            profileDirs.Add(userDataPath);
        }

        return profileDirs;
    }

    private List<BrowserTabInfo> ReadChromiumUserData(string userDataPath, string browserName)
    {
        var tabs = new List<BrowserTabInfo>();
        if (!Directory.Exists(userDataPath))
        {
            return tabs;
        }

        try
        {
            foreach (var profileDir in EnumerateChromiumProfileDirs(userDataPath))
            {
                var sessionsDir = Path.Combine(profileDir, "Sessions");
                if (!Directory.Exists(sessionsDir))
                {
                    continue;
                }

                // Yalnızca en güncel Session_* dosyası okunabiliyorsa kullan (kilitliyse eski oturumu canlı sanma)
                var latestSession = Directory.EnumerateFiles(sessionsDir, "Session_*")
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();

                if (latestSession is not null)
                {
                    var bytes = ReadLockedFileSafely(latestSession, logIfLocked: false);
                    if (bytes is { Length: > 8 })
                    {
                        var parsed = ParseSnssSession(bytes, browserName, isTabsFile: false);
                        if (parsed.Count > 0)
                        {
                            tabs.AddRange(parsed);
                            continue;
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _errorLogger($"BrowserSessionReader.ReadChromiumUserData({browserName})", ex);
        }

        return tabs;
    }

    private List<BrowserTabInfo> ReadFirefoxProfiles(string profilesRoot)
    {
        var tabs = new List<BrowserTabInfo>();
        if (!Directory.Exists(profilesRoot))
        {
            return tabs;
        }

        try
        {
            foreach (var profileDir in Directory.EnumerateDirectories(profilesRoot))
            {
                var backupDir = Path.Combine(profileDir, "sessionstore-backups");
                if (!Directory.Exists(backupDir))
                {
                    continue;
                }

                var candidate = Path.Combine(backupDir, "recovery.jsonlz4");
                if (!File.Exists(candidate))
                {
                    candidate = Path.Combine(backupDir, "previous.jsonlz4");
                }

                if (!File.Exists(candidate))
                {
                    continue;
                }

                var bytes = ReadLockedFileSafely(candidate, logIfLocked: false);
                if (bytes is { Length: > 12 })
                {
                    tabs.AddRange(ParseFirefoxJsonLz4(bytes));
                }
            }
        }
        catch (Exception ex)
        {
            _errorLogger("BrowserSessionReader.ReadFirefoxProfiles", ex);
        }

        return tabs;
    }

    private byte[]? ReadLockedFileSafely(string sourcePath, bool logIfLocked = true)
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"deskfreeze_sess_{Guid.NewGuid():N}.tmp");
        try
        {
            using (var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (src.Length > MaxSessionFileBytes)
                {
                    return null;
                }

                using var dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None);
                src.CopyTo(dst);
            }

            return File.ReadAllBytes(tempPath);
        }
        catch (IOException ex) when (!logIfLocked)
        {
            // Chromium aktif Session_* dosyasını özel kilitle tutar; History + UIA yoluna sessizce geç.
            _ = ex;
            return null;
        }
        catch (Exception ex)
        {
            _errorLogger($"BrowserSessionReader.ReadLockedFileSafely({Path.GetFileName(sourcePath)})", ex);
            return null;
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // Geçici dosya silinemezse yoksay.
            }
        }
    }

    internal static IReadOnlyList<BrowserTabInfo> ParseSnssSession(
        ReadOnlySpan<byte> data,
        string browserName,
        bool isTabsFile = false)
    {
        if (data.Length < 8 || !data[..4].SequenceEqual(SnssMagic))
        {
            return [];
        }

        var tabEntries = new Dictionary<int, (int Index, string Url, string Title)>();
        var tabOrder = new List<int>();
        var navCommandId = isTabsFile ? (byte)1 : (byte)6;
        const byte tabClosedCommandId = 16;

        var offset = 8;
        while (offset + 2 <= data.Length)
        {
            var size = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));
            offset += 2;
            if (size == 0 || offset + size > data.Length)
            {
                break;
            }

            var cmdId = data[offset];
            var payload = data.Slice(offset + 1, size - 1);
            offset += size;

            if (cmdId == navCommandId)
            {
                if (TryParseTabNavigationPickle(payload, out var tabId, out var index, out var url, out var title))
                {
                    if (!tabEntries.ContainsKey(tabId))
                    {
                        tabOrder.Add(tabId);
                    }

                    if (!tabEntries.TryGetValue(tabId, out var existing) || index >= existing.Index)
                    {
                        tabEntries[tabId] = (index, url, title);
                    }
                }
            }
            else if (!isTabsFile && cmdId == tabClosedCommandId && payload.Length >= 4)
            {
                var closedTabId = BinaryPrimitives.ReadInt32LittleEndian(payload[..4]);
                tabEntries.Remove(closedTabId);
            }
        }

        var result = new List<BrowserTabInfo>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var tabId in tabOrder)
        {
            if (!tabEntries.TryGetValue(tabId, out var entry))
            {
                continue;
            }

            if (IsAllowedWebUrl(entry.Url) && seenUrls.Add(entry.Url))
            {
                var cleanTitle = string.IsNullOrWhiteSpace(entry.Title) ? FormatHostFallback(entry.Url) : entry.Title;
                result.Add(new BrowserTabInfo(entry.Url, cleanTitle, browserName));
            }
        }

        return result;
    }

    private static bool TryParseTabNavigationPickle(
        ReadOnlySpan<byte> payload,
        out int tabId,
        out int index,
        out string url,
        out string title)
    {
        tabId = 0;
        index = 0;
        url = string.Empty;
        title = string.Empty;

        if (payload.Length < 16)
        {
            return false;
        }

        // Chromium Pickle başlığı (4 byte payload size) varsa atla
        var pos = 0;
        var possiblePickleSize = BinaryPrimitives.ReadUInt32LittleEndian(payload[..4]);
        if (possiblePickleSize <= (uint)(payload.Length - 4) && possiblePickleSize >= 12)
        {
            pos = 4;
        }

        if (pos + 12 > payload.Length)
        {
            return false;
        }

        tabId = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(pos, 4));
        pos += 4;
        index = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(pos, 4));
        pos += 4;

        var urlLen = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(pos, 4));
        pos += 4;
        if (urlLen <= 0 || urlLen > 8192 || pos + urlLen > payload.Length)
        {
            return false;
        }

        url = Encoding.UTF8.GetString(payload.Slice(pos, urlLen)).Trim();
        pos += Align4(urlLen);

        if (pos + 4 <= payload.Length)
        {
            var titleCharLen = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(pos, 4));
            pos += 4;
            var titleByteLen = titleCharLen * 2;
            if (titleCharLen > 0 && titleCharLen <= 2048 && pos + titleByteLen <= payload.Length)
            {
                title = Encoding.Unicode.GetString(payload.Slice(pos, titleByteLen)).Trim();
            }
        }

        return !string.IsNullOrWhiteSpace(url);
    }

    internal static IReadOnlyList<BrowserTabInfo> ParseFirefoxJsonLz4(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12 || !data[..8].SequenceEqual(MozLz4Magic))
        {
            return [];
        }

        var uncompressedSize = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(8, 4));
        if (uncompressedSize <= 0 || uncompressedSize > 64 * 1024 * 1024)
        {
            return [];
        }

        var decompressed = DecompressLz4Block(data[12..], uncompressedSize);
        if (decompressed is null)
        {
            return [];
        }

        return ParseFirefoxSessionJson(Encoding.UTF8.GetString(decompressed));
    }

    internal static IReadOnlyList<BrowserTabInfo> ParseFirefoxSessionJson(string json)
    {
        var results = new List<BrowserTabInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("windows", out var windows) ||
                windows.ValueKind != JsonValueKind.Array)
            {
                return results;
            }

            foreach (var win in windows.EnumerateArray())
            {
                if (!win.TryGetProperty("tabs", out var tabs) || tabs.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var tab in tabs.EnumerateArray())
                {
                    if (!tab.TryGetProperty("entries", out var entries) ||
                        entries.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    var entryCount = entries.GetArrayLength();
                    if (entryCount == 0)
                    {
                        continue;
                    }

                    var idx = tab.TryGetProperty("index", out var indexProp) && indexProp.TryGetInt32(out var oneBased)
                        ? Math.Clamp(oneBased - 1, 0, entryCount - 1)
                        : entryCount - 1;

                    var entry = entries[idx];
                    var url = entry.TryGetProperty("url", out var urlProp) ? urlProp.GetString()?.Trim() : null;
                    if (!IsAllowedWebUrl(url) || !seen.Add(url!))
                    {
                        continue;
                    }

                    var title = entry.TryGetProperty("title", out var titleProp)
                        ? titleProp.GetString()?.Trim()
                        : null;

                    results.Add(new BrowserTabInfo(
                        url!,
                        string.IsNullOrWhiteSpace(title) ? FormatHostFallback(url!) : title,
                        "Firefox"));
                }
            }
        }
        catch (JsonException)
        {
            // Bozuk JSON sessizce atlanır.
        }

        return results;
    }

    internal static byte[]? DecompressLz4Block(ReadOnlySpan<byte> src, int uncompressedSize)
    {
        var dst = new byte[uncompressedSize];
        var s = 0;
        var d = 0;

        while (s < src.Length)
        {
            var token = src[s++];
            var literalLength = token >> 4;

            if (literalLength == 15)
            {
                byte b;
                do
                {
                    if (s >= src.Length)
                    {
                        return null;
                    }

                    b = src[s++];
                    literalLength += b;
                }
                while (b == 255);
            }

            if (s + literalLength > src.Length || d + literalLength > dst.Length)
            {
                return null;
            }

            src.Slice(s, literalLength).CopyTo(dst.AsSpan(d, literalLength));
            s += literalLength;
            d += literalLength;

            if (s >= src.Length)
            {
                break;
            }

            if (s + 2 > src.Length)
            {
                return null;
            }

            var matchOffset = src[s] | (src[s + 1] << 8);
            s += 2;
            if (matchOffset == 0 || matchOffset > d)
            {
                return null;
            }

            var matchLength = (token & 0x0F) + 4;
            if ((token & 0x0F) == 15)
            {
                byte b;
                do
                {
                    if (s >= src.Length)
                    {
                        return null;
                    }

                    b = src[s++];
                    matchLength += b;
                }
                while (b == 255);
            }

            if (d + matchLength > dst.Length)
            {
                return null;
            }

            var matchPos = d - matchOffset;
            for (var i = 0; i < matchLength; i++)
            {
                dst[d++] = dst[matchPos + i];
            }
        }

        return d == uncompressedSize ? dst : null;
    }

    internal static bool IsAllowedWebUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
               uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatHostFallback(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host)
            ? uri.Host
            : url;
    }

    private static int Align4(int length) => (length + 3) & ~3;
}
