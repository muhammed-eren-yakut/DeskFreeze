using System.Net.Http;
using System.Text.Json;
using System.Windows.Automation;
using DeskFreeze.Models;

namespace DeskFreeze.Services.Capture;

public sealed record BrowserClassificationResult(
    List<AppWindowState> PwaAndBrowserApps,
    List<BrowserTabInfo> NormalBrowserTabs,
    List<BrowserWindowState>? NormalBrowserWindows = null);

public sealed class BrowserTabCaptureService
{
    private static readonly string[] BrowserTitleSuffixes =
    [
        " - Brave",
        " - Google Chrome",
        " - Microsoft Edge",
        " - Microsoft\u200B Edge",
        " - Mozilla Firefox",
        " - Opera",
        " - Vivaldi"
    ];

    private static readonly HttpClient CdpHttpClient = new()
    {
        Timeout = TimeSpan.FromMilliseconds(400)
    };

    private readonly BrowserSessionReader _sessionReader;
    private readonly int[] _cdpPorts;
    private readonly Func<BrowserWindowInfo, (string? ActiveUrl, List<string> TabTitles, bool HasAddressBar)> _uiaInspector;

    public BrowserTabCaptureService(
        Action<string, Exception>? errorLogger = null,
        int[]? cdpPorts = null,
        Func<BrowserWindowInfo, (string? ActiveUrl, List<string> TabTitles, bool HasAddressBar)>? uiaInspector = null)
    {
        _sessionReader = new BrowserSessionReader(errorLogger);
        _cdpPorts = cdpPorts is { Length: > 0 } ? cdpPorts : [9222];
        _uiaInspector = uiaInspector ?? (bw => TryReadBrowserUiaWithTimeout(bw.Handle, bw.ProcessName, TimeSpan.FromMilliseconds(600)));
    }

    internal static bool HasBrowserTitleSuffix(string? windowTitle)
    {
        if (string.IsNullOrWhiteSpace(windowTitle))
        {
            return false;
        }

        var trimmed = windowTitle.Trim();
        foreach (var suffix in BrowserTitleSuffixes)
        {
            if (trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsNormalBrowserWindow(
        string? windowTitle,
        bool hasAddressBar,
        int tabCount,
        string? appUserModelId = null)
    {
        // 1. OS seviyesi kesin kanıt: AUMID içinde "_crx_" varsa %100 PWA'dır (normal tarayıcı DEĞİL)
        if (AppWindowCaptureService.IsPwaAppUserModelId(appUserModelId))
        {
            return false;
        }

        // 2. OS seviyesi kesin kanıt: _crx_ içermeyen tarayıcı AUMID'si (Brave.UFBO..., Chrome, MSEdge) %100 normal tarayıcıdır
        if (!string.IsNullOrWhiteSpace(appUserModelId))
        {
            return true;
        }

        // 3. Fallback (AUMID okunamadıysa): UIA ve başlık kanıtı
        return hasAddressBar || tabCount > 0 || HasBrowserTitleSuffix(windowTitle);
    }

    public BrowserClassificationResult CaptureAndClassifyBrowsers(
        IReadOnlyList<BrowserWindowInfo> browserWindows,
        bool captureBrowserTabs)
    {
        var extraApps = new List<AppWindowState>();
        var normalTabs = new List<BrowserTabInfo>();

        if (browserWindows.Count == 0)
        {
            return new BrowserClassificationResult(extraApps, normalTabs);
        }

        var normalBrowsers = new List<(BrowserWindowInfo Info, string? ActiveUrl, List<string> TabTitles)>();
        var pwaUrlsToExclude = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var bw in browserWindows)
        {
            var displayBrowser = AppWindowCaptureService.FormatBrowserDisplayName(bw.ProcessName);
            var cleanTitle = CleanBrowserWindowTitle(bw.WindowTitle, displayBrowser);

            // 1. Önce OS seviyesi AUMID (_crx_) ile kesin PWA tespiti — UIA taramasına bile gerek kalmaz!
            if (AppWindowCaptureService.IsPwaAppUserModelId(bw.AppUserModelId))
            {
                AddClassifiedPwa(bw, cleanTitle, displayBrowser, activeUrl: null, extraApps, pwaUrlsToExclude);
                continue;
            }

            // 2. OS seviyesi non-_crx_ AUMID varsa kesin NORMAL TARAYICI'dır; UIA ile aktif sekme + sekmeleri al
            var (activeUrl, tabTitles, hasAddressBar) = _uiaInspector(bw);

            if (IsNormalBrowserWindow(bw.WindowTitle, hasAddressBar, tabTitles.Count, bw.AppUserModelId))
            {
                normalBrowsers.Add((bw, activeUrl, tabTitles));
                continue;
            }

            // 3. Fallback PWA (AUMID yok, adres çubuğu yok, sekme yok, tarayıcı son eki yok)
            AddClassifiedPwa(bw, cleanTitle, displayBrowser, activeUrl, extraApps, pwaUrlsToExclude);
        }

        var normalBrowserWindows = normalBrowsers
            .Select(b => new BrowserWindowState
            {
                ProcessName = b.Info.ProcessName,
                ExecutablePath = b.Info.ExecutablePath,
                X = b.Info.X,
                Y = b.Info.Y,
                Width = b.Info.Width,
                Height = b.Info.Height,
                WindowState = b.Info.WindowState,
                ZOrder = b.Info.ZOrder
            })
            .ToList();

        if (!captureBrowserTabs || normalBrowsers.Count == 0)
        {
            // Sekme yakalama kapalıysa normal tarayıcı pencerelerini Uygulamalar'da göster
            if (!captureBrowserTabs)
            {
                foreach (var (bw, _, _) in normalBrowsers)
                {
                    extraApps.Add(new AppWindowState
                    {
                        ProcessName = bw.ProcessName,
                        ExecutablePath = bw.ExecutablePath,
                        Arguments = string.Empty,
                        WindowTitle = bw.WindowTitle,
                        X = bw.X,
                        Y = bw.Y,
                        Width = bw.Width,
                        Height = bw.Height,
                        WindowState = bw.WindowState,
                        ZOrder = bw.ZOrder
                    });
                }
            }

            return new BrowserClassificationResult(extraApps, normalTabs, normalBrowserWindows);
        }

        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var browsersWithSessionTabs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Açık normal tarayıcıların kilitli olmayan oturum dosyalarını (Firefox jsonlz4 vb.) oku
        var normalProcessNames = normalBrowsers
            .Select(b => b.Info.ProcessName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        foreach (var tab in _sessionReader.ReadOpenTabs(normalProcessNames))
        {
            if (pwaUrlsToExclude.Contains(NormalizeUrlForComparison(tab.Url)))
            {
                continue;
            }

            if (seenUrls.Add(tab.Url))
            {
                normalTabs.Add(tab);
                browsersWithSessionTabs.Add(tab.Browser);
            }
        }

        // Sessiz CDP birleştirme (port açıksa)
        foreach (var (url, title) in TryFetchCdpTabs(_cdpPorts))
        {
            if (pwaUrlsToExclude.Contains(NormalizeUrlForComparison(url)))
            {
                continue;
            }

            if (seenUrls.Add(url))
            {
                normalTabs.Add(new BrowserTabInfo(url, string.IsNullOrWhiteSpace(title) ? url : title, "Tarayıcı"));
            }
        }

        // Normal tarayıcıların aktif + arka plan sekmelerini ekle
        foreach (var (bw, activeUrl, openTabTitles) in normalBrowsers)
        {
            var displayBrowser = AppWindowCaptureService.FormatBrowserDisplayName(bw.ProcessName);
            if (browsersWithSessionTabs.Contains(displayBrowser))
            {
                continue;
            }

            var activeTitle = CleanBrowserWindowTitle(bw.WindowTitle, displayBrowser);
            var capturedAny = false;

            if (!string.IsNullOrWhiteSpace(activeUrl) &&
                !pwaUrlsToExclude.Contains(NormalizeUrlForComparison(activeUrl)))
            {
                capturedAny = true;
                if (seenUrls.Add(activeUrl))
                {
                    normalTabs.Add(new BrowserTabInfo(activeUrl, activeTitle, displayBrowser));
                }
            }

            var backgroundTitles = string.IsNullOrWhiteSpace(activeUrl)
                ? openTabTitles
                : openTabTitles
                    .Where(t => !string.Equals(t, activeTitle, StringComparison.OrdinalIgnoreCase))
                    .ToList();

            if (backgroundTitles.Count > 0)
            {
                foreach (var resolved in _sessionReader.ResolveUrlsForTabTitles(bw.ProcessName, backgroundTitles))
                {
                    if (pwaUrlsToExclude.Contains(NormalizeUrlForComparison(resolved.Url)))
                    {
                        continue;
                    }

                    capturedAny = true;
                    if (seenUrls.Add(resolved.Url))
                    {
                        normalTabs.Add(resolved);
                    }
                }
            }

            // Bu tarayıcıdan hiç URL yakalanamadıysa pencere kaybolmasın diye Uygulamalar'da tut
            if (!capturedAny)
            {
                extraApps.Add(new AppWindowState
                {
                    ProcessName = bw.ProcessName,
                    ExecutablePath = bw.ExecutablePath,
                    Arguments = string.Empty,
                    WindowTitle = bw.WindowTitle,
                    X = bw.X,
                    Y = bw.Y,
                    Width = bw.Width,
                    Height = bw.Height,
                    WindowState = bw.WindowState,
                    ZOrder = bw.ZOrder
                });
            }
        }

        return new BrowserClassificationResult(extraApps, normalTabs, normalBrowserWindows);
    }

    private void TrackPwaExcludedUrl(
        string? pwaArgs,
        string processName,
        string cleanTitle,
        HashSet<string> excludedUrls)
    {
        if (!string.IsNullOrWhiteSpace(pwaArgs))
        {
            var appIdx = pwaArgs.IndexOf("--app=", StringComparison.OrdinalIgnoreCase);
            if (appIdx >= 0)
            {
                var raw = pwaArgs[(appIdx + 6)..].Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    excludedUrls.Add(NormalizeUrlForComparison(raw));
                    return;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(cleanTitle))
        {
            var resolved = _sessionReader.ResolveUrlsForTabTitles(processName, [cleanTitle]).FirstOrDefault()?.Url;
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                excludedUrls.Add(NormalizeUrlForComparison(resolved));
            }
        }
    }

    private void AddClassifiedPwa(
        BrowserWindowInfo bw,
        string cleanTitle,
        string displayBrowser,
        string? activeUrl,
        List<AppWindowState> extraApps,
        HashSet<string> pwaUrlsToExclude)
    {
        var (shortcutArgs, shortcutName, iconPath) =
            AppWindowCaptureService.ResolveInstalledPwaMetadata(bw.AppUserModelId, bw.ProcessName);

        var appName = !string.IsNullOrWhiteSpace(shortcutName) ? shortcutName : cleanTitle;
        string launchArgs;

        if (!string.IsNullOrWhiteSpace(shortcutArgs))
        {
            launchArgs = shortcutArgs;
            TrackPwaExcludedUrl(shortcutArgs, bw.ProcessName, appName, pwaUrlsToExclude);
        }
        else if (bw.IsPwaByCommandLine && !string.IsNullOrWhiteSpace(bw.PwaArguments))
        {
            launchArgs = bw.PwaArguments;
            TrackPwaExcludedUrl(bw.PwaArguments, bw.ProcessName, appName, pwaUrlsToExclude);
        }
        else
        {
            var pwaUrl = activeUrl;
            if (string.IsNullOrWhiteSpace(pwaUrl) && !string.IsNullOrWhiteSpace(appName))
            {
                pwaUrl = _sessionReader.ResolveUrlsForTabTitles(bw.ProcessName, [appName]).FirstOrDefault()?.Url;
            }

            launchArgs = !string.IsNullOrWhiteSpace(pwaUrl) ? $"--app={pwaUrl}" : string.Empty;
            if (!string.IsNullOrWhiteSpace(pwaUrl))
            {
                pwaUrlsToExclude.Add(NormalizeUrlForComparison(pwaUrl));
            }
        }

        extraApps.Add(BuildPwaAppState(bw, appName, displayBrowser, launchArgs, iconPath));
    }

    private static AppWindowState BuildPwaAppState(
        BrowserWindowInfo bw,
        string cleanTitle,
        string displayBrowser,
        string launchArgs,
        string? iconPath = null)
    {
        return new AppWindowState
        {
            ProcessName = string.IsNullOrWhiteSpace(cleanTitle) ? displayBrowser : cleanTitle,
            ExecutablePath = bw.ExecutablePath,
            Arguments = launchArgs,
            WindowTitle = $"{displayBrowser} Web Uygulaması",
            IconPath = iconPath,
            X = bw.X,
            Y = bw.Y,
            Width = bw.Width,
            Height = bw.Height,
            WindowState = bw.WindowState,
            ZOrder = bw.ZOrder
        };
    }

    internal static string NormalizeUrlForComparison(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return string.Empty;
        }

        var trimmed = url.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return trimmed.TrimEnd('/').ToLowerInvariant();
        }

        var host = uri.Host.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal))
        {
            host = host[4..];
        }

        var pathAndQuery = uri.PathAndQuery.TrimEnd('/');
        return $"{host}{pathAndQuery}".ToLowerInvariant();
    }

    internal static IReadOnlyList<(string Url, string Title)> ParseCdpTabsJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        var result = new List<(string Url, string Title)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return result;
            }

            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (!item.TryGetProperty("type", out var typeProp) ||
                    !string.Equals(typeProp.GetString(), "page", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!item.TryGetProperty("url", out var urlProp))
                {
                    continue;
                }

                var rawUrl = urlProp.GetString()?.Trim();
                if (string.IsNullOrWhiteSpace(rawUrl) ||
                    !Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) ||
                    (!uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                     !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (!seen.Add(rawUrl))
                {
                    continue;
                }

                var title = item.TryGetProperty("title", out var titleProp)
                    ? titleProp.GetString()?.Trim() ?? string.Empty
                    : string.Empty;

                result.Add((rawUrl, title));
            }
        }
        catch (JsonException)
        {
            // Yoksay.
        }

        return result;
    }

    internal static string? NormalizeCapturedBrowserUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Contains(' '))
        {
            return null;
        }

        if (raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return Uri.TryCreate(raw, UriKind.Absolute, out _) ? raw : null;
        }

        if (raw.Contains("://", StringComparison.Ordinal) ||
            raw.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("chrome:", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("edge:", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("brave:", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (raw.Contains('.') && Uri.TryCreate($"https://{raw}", UriKind.Absolute, out var uri) &&
            !string.IsNullOrWhiteSpace(uri.Host))
        {
            return uri.AbsoluteUri;
        }

        return null;
    }

    internal static string CleanBrowserTabTitle(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return string.Empty;
        }

        var cleaned = rawName.Trim();
        string[] suffixes =
        [
            " - Bellek kullanımı",
            " - Memory usage",
            " - Ses çalıyor",
            " - Audio playing",
            " - Ses kapatıldı",
            " - Muted"
        ];

        foreach (var suffix in suffixes)
        {
            var idx = cleaned.IndexOf(suffix, StringComparison.OrdinalIgnoreCase);
            if (idx > 0)
            {
                cleaned = cleaned[..idx].Trim();
            }
        }

        return cleaned;
    }

    private static string CleanBrowserWindowTitle(string windowTitle, string browserDisplayName)
    {
        if (string.IsNullOrWhiteSpace(windowTitle))
        {
            return browserDisplayName;
        }

        var trimmed = windowTitle.Trim();
        foreach (var suffix in BrowserTitleSuffixes)
        {
            if (trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && trimmed.Length > suffix.Length)
            {
                return trimmed[..^suffix.Length].Trim();
            }
        }

        var fallbackSuffix = $" - {browserDisplayName}";
        if (trimmed.EndsWith(fallbackSuffix, StringComparison.OrdinalIgnoreCase) &&
            trimmed.Length > fallbackSuffix.Length)
        {
            return trimmed[..^fallbackSuffix.Length].Trim();
        }

        return trimmed;
    }

    private static List<(string Url, string Title)> TryFetchCdpTabs(int[] ports)
    {
        var allTabs = new List<(string Url, string Title)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var port in ports)
        {
            if (port is <= 0 or > 65535)
            {
                continue;
            }

            try
            {
                if (!IsLoopbackPortOpen(port, timeoutMs: 30))
                {
                    continue;
                }

                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(180));
                using var response = CdpHttpClient
                    .GetAsync($"http://127.0.0.1:{port}/json/list", cts.Token)
                    .GetAwaiter()
                    .GetResult();

                if (!response.IsSuccessStatusCode)
                {
                    continue;
                }

                var json = response.Content.ReadAsStringAsync(cts.Token).GetAwaiter().GetResult();
                foreach (var tab in ParseCdpTabsJson(json))
                {
                    if (seen.Add(tab.Url))
                    {
                        allTabs.Add(tab);
                    }
                }
            }
            catch
            {
                // Port kapalıysa sessizce geç.
            }
        }

        return allTabs;
    }

    private static bool IsLoopbackPortOpen(int port, int timeoutMs)
    {
        try
        {
            using var client = new System.Net.Sockets.TcpClient();
            var task = client.ConnectAsync(System.Net.IPAddress.Loopback, port);
            return task.Wait(timeoutMs) && client.Connected;
        }
        catch
        {
            return false;
        }
    }

    private static (string? ActiveUrl, List<string> TabTitles, bool HasAddressBar) TryReadBrowserUiaWithTimeout(
        IntPtr hwnd,
        string processName,
        TimeSpan timeout)
    {
        try
        {
            var task = Task.Run(() => TryReadBrowserUia(hwnd, processName));
            return task.Wait(timeout) ? task.Result : (null, [], false);
        }
        catch
        {
            return (null, [], false);
        }
    }

    private static (string? ActiveUrl, List<string> TabTitles, bool HasAddressBar) TryReadBrowserUia(IntPtr hwnd, string processName)
    {
        string? activeUrl = null;
        string? fallbackUrl = null;
        var hasAddressBar = false;
        var tabTitles = new List<string>();

        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            if (root is null)
            {
                return (null, tabTitles, false);
            }

            var walker = TreeWalker.ControlViewWalker;
            var stack = new Stack<(AutomationElement Element, int Depth)>();
            stack.Push((root, 0));
            var visited = 0;

            while (stack.Count > 0 && visited < 400)
            {
                var (node, depth) = stack.Pop();
                visited++;

                ControlType? controlType;
                try
                {
                    controlType = node.Current.ControlType;
                }
                catch
                {
                    continue;
                }

                if (controlType == ControlType.Document)
                {
                    continue;
                }

                if (controlType == ControlType.TabItem)
                {
                    try
                    {
                        var className = node.Current.ClassName ?? string.Empty;
                        var isChromeTab =
                            className.Equals("Tab", StringComparison.OrdinalIgnoreCase) ||
                            className.Equals("BraveTab", StringComparison.OrdinalIgnoreCase) ||
                            className.Equals("EdgeTab", StringComparison.OrdinalIgnoreCase) ||
                            className.EndsWith("Tab", StringComparison.OrdinalIgnoreCase);

                        if (isChromeTab)
                        {
                            var cleaned = CleanBrowserTabTitle(node.Current.Name ?? string.Empty);
                            if (!string.IsNullOrWhiteSpace(cleaned))
                            {
                                tabTitles.Add(cleaned);
                            }
                        }
                    }
                    catch
                    {
                        // Yoksay.
                    }

                    continue;
                }

                if (controlType == ControlType.Edit)
                {
                    try
                    {
                        var name = node.Current.Name ?? string.Empty;
                        var automationId = node.Current.AutomationId ?? string.Empty;
                        var className = node.Current.ClassName ?? string.Empty;
                        var isKnownAddressBar =
                            automationId.Equals("urlbar-input", StringComparison.OrdinalIgnoreCase) ||
                            className.Contains("Omnibox", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("Address and search bar", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("Adres ve arama çubuğu", StringComparison.OrdinalIgnoreCase);

                        if (isKnownAddressBar)
                        {
                            hasAddressBar = true;
                        }

                        if (activeUrl is null)
                        {
                            var candidate = ExtractUrlFromElement(node);
                            if (candidate is not null)
                            {
                                if (isKnownAddressBar)
                                {
                                    activeUrl = candidate;
                                }
                                else
                                {
                                    fallbackUrl ??= candidate;
                                }
                            }
                        }
                    }
                    catch
                    {
                        // Yoksay.
                    }

                    continue;
                }

                if (depth >= 12)
                {
                    continue;
                }

                try
                {
                    var child = walker.GetFirstChild(node);
                    while (child is not null)
                    {
                        stack.Push((child, depth + 1));
                        child = walker.GetNextSibling(child);
                    }
                }
                catch
                {
                    // Yoksay.
                }
            }
        }
        catch
        {
            // Yoksay.
        }

        return (activeUrl ?? fallbackUrl, tabTitles, hasAddressBar);
    }

    private static string? ExtractUrlFromElement(AutomationElement? element)
    {
        if (element is null ||
            !element.TryGetCurrentPattern(ValuePattern.Pattern, out var patternObj) ||
            patternObj is not ValuePattern valuePattern)
        {
            return null;
        }

        return NormalizeCapturedBrowserUrl(valuePattern.Current.Value?.Trim());
    }
}
