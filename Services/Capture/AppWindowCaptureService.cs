using System.Text.RegularExpressions;
using DeskFreeze.Models;

namespace DeskFreeze.Services.Capture;

public sealed record BrowserWindowInfo(
    IntPtr Handle,
    string ProcessName,
    string ExecutablePath,
    string WindowTitle,
    int X,
    int Y,
    int Width,
    int Height,
    SavedWindowState WindowState,
    string? PwaArguments,
    bool IsPwaByCommandLine,
    string? AppUserModelId = null,
    int? ZOrder = null);

public sealed record AppCaptureOutput(
    List<AppWindowState> Apps,
    List<BrowserWindowInfo> Browsers);

public sealed partial class AppWindowCaptureService
{
    internal static readonly HashSet<string> ExcludedProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer",
        "TextInputHost",
        "SearchHost",
        "SearchApp",
        "ShellExperienceHost",
        "StartMenuExperienceHost",
        "LockApp",
        "ApplicationFrameHost",
        "SystemSettings",
        "dwm",
        "csrss",
        "winlogon",
        "Idle",
        "System"
    };

    internal static readonly HashSet<string> BrowserProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome",
        "msedge",
        "brave",
        "opera",
        "vivaldi",
        "firefox"
    };

    private readonly Action<string, Exception> _errorLogger;

    public AppWindowCaptureService(Action<string, Exception>? errorLogger = null)
    {
        _errorLogger = errorLogger ?? Program.LogError;
    }

    public AppCaptureOutput CaptureApplications(IReadOnlyDictionary<IntPtr, int>? zOrderMap = null)
    {
        var apps = new List<AppWindowState>();
        var browsers = new List<BrowserWindowInfo>();
        var currentPid = (uint)Environment.ProcessId;
        var cmdLineCache = new Dictionary<uint, string?>();

        try
        {
            NativeWindowInterop.EnumWindows((hWnd, lParam) =>
            {
                try
                {
                    if (!NativeWindowInterop.IsWindowVisible(hWnd) ||
                        NativeWindowInterop.IsCloaked(hWnd))
                    {
                        return true;
                    }

                    var exStyle = NativeWindowInterop.GetWindowLong(hWnd, NativeWindowInterop.GWL_EXSTYLE);
                    if ((exStyle & NativeWindowInterop.WS_EX_TOOLWINDOW) != 0)
                    {
                        return true;
                    }

                    var title = NativeWindowInterop.GetTitle(hWnd);
                    if (string.IsNullOrWhiteSpace(title))
                    {
                        return true;
                    }

                    NativeWindowInterop.GetWindowThreadProcessId(hWnd, out var pid);
                    if (pid == 0 || pid == currentPid)
                    {
                        return true;
                    }

                    var exePath = NativeWindowInterop.TryGetProcessImagePath(pid);
                    if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                    {
                        return true;
                    }

                    var processName = Path.GetFileNameWithoutExtension(exePath);
                    if (ExcludedProcesses.Contains(processName))
                    {
                        return true;
                    }

                    if (!NativeWindowInterop.TryGetWindowGeometry(
                        hWnd,
                        out var x,
                        out var y,
                        out var width,
                        out var height,
                        out var windowState) ||
                        width < 50 || height < 50)
                    {
                        return true;
                    }

                    int? zOrder = zOrderMap is not null && zOrderMap.TryGetValue(hWnd, out var z) ? z : null;

                    if (BrowserProcesses.Contains(processName))
                    {
                        if (!cmdLineCache.TryGetValue(pid, out var cmdLine))
                        {
                            cmdLine = NativeWindowInterop.TryGetProcessCommandLine(pid);
                            cmdLineCache[pid] = cmdLine;
                        }

                        var pwaArgs = ExtractSafePwaArguments(cmdLine);
                        var isPwaByCmd = !string.IsNullOrWhiteSpace(pwaArgs);
                        var aumid = NativeWindowInterop.TryGetWindowAppUserModelId(hWnd);

                        browsers.Add(new BrowserWindowInfo(
                            hWnd,
                            processName,
                            exePath,
                            title,
                            x,
                            y,
                            width,
                            height,
                            windowState,
                            pwaArgs,
                            isPwaByCmd,
                            aumid,
                            zOrder));
                        return true;
                    }

                    apps.Add(new AppWindowState
                    {
                        ProcessName = processName,
                        ExecutablePath = exePath,
                        Arguments = string.Empty,
                        WindowTitle = title,
                        X = x,
                        Y = y,
                        Width = width,
                        Height = height,
                        WindowState = windowState,
                        ZOrder = zOrder
                    });
                }
                catch (Exception ex)
                {
                    _errorLogger("AppWindowCaptureService.EnumWindowItem", ex);
                }

                return true;
            }, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            _errorLogger("AppWindowCaptureService.CaptureApplications", ex);
        }

        return new AppCaptureOutput(apps, browsers);
    }

    internal static bool IsPwaAppUserModelId(string? aumid)
    {
        return !string.IsNullOrWhiteSpace(aumid) &&
               aumid.Contains("_crx_", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool MatchesCrxAppId(string? aumid, string fullAppId)
    {
        if (string.IsNullOrWhiteSpace(aumid) || string.IsNullOrWhiteSpace(fullAppId))
        {
            return false;
        }

        var crxIdx = aumid.IndexOf("_crx_", StringComparison.OrdinalIgnoreCase);
        if (crxIdx < 0)
        {
            return false;
        }

        var token = aumid[(crxIdx + 5)..].Trim();
        if (token.Length < 10)
        {
            return false;
        }

        if (fullAppId.Equals(token, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Chromium 32 karakterlik app-id'yi AUMID içinde kısaltır (ilk 10 + son 16 karakter)
        var prefixLen = Math.Min(10, token.Length);
        var suffixLen = Math.Min(12, token.Length);
        return fullAppId.StartsWith(token[..prefixLen], StringComparison.OrdinalIgnoreCase) &&
               fullAppId.EndsWith(token[^suffixLen..], StringComparison.OrdinalIgnoreCase);
    }

    private static readonly object PwaShortcutCacheLock = new();
    private static List<(string FullAppId, string? SafeArgs, string DisplayName, string? IconLocation)>? _cachedPwaShortcuts;
    private static long _pwaShortcutCacheTickMs;
    private const long PwaShortcutCacheTtlMs = 60_000;

    internal static (string? Arguments, string? DisplayName, string? IconPath) ResolveInstalledPwaMetadata(
        string? aumid,
        string processName)
    {
        if (!IsPwaAppUserModelId(aumid))
        {
            return (null, null, null);
        }

        try
        {
            var shortcuts = GetCachedPwaShortcuts();
            foreach (var entry in shortcuts)
            {
                if (!MatchesCrxAppId(aumid, entry.FullAppId))
                {
                    continue;
                }

                var iconPath = ExtractIconFilePath(entry.IconLocation) ??
                               FindWebAppIconFile(processName, entry.FullAppId);
                return (entry.SafeArgs, entry.DisplayName, iconPath);
            }
        }
        catch
        {
            // Yoksay.
        }

        return (null, null, null);
    }

    private static List<(string FullAppId, string? SafeArgs, string DisplayName, string? IconLocation)> GetCachedPwaShortcuts()
    {
        var now = Environment.TickCount64;
        lock (PwaShortcutCacheLock)
        {
            if (_cachedPwaShortcuts is not null && (now - _pwaShortcutCacheTickMs) < PwaShortcutCacheTtlMs)
            {
                return _cachedPwaShortcuts;
            }
        }

        var list = new List<(string FullAppId, string? SafeArgs, string DisplayName, string? IconLocation)>();
        var startMenuPrograms = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        if (Directory.Exists(startMenuPrograms))
        {
            foreach (var lnkPath in Directory.EnumerateFiles(startMenuPrograms, "*.lnk", SearchOption.AllDirectories))
            {
                var info = SystemIntegrationService.ReadShortcutInfo(lnkPath);
                if (info is null || !info.Value.Arguments.Contains("--app-id=", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var idMatch = AppIdArgRegex().Match(info.Value.Arguments);
                if (!idMatch.Success)
                {
                    continue;
                }

                var fullAppId = idMatch.Value["--app-id=".Length..];
                var safeArgs = ExtractSafePwaArguments(info.Value.Arguments);
                var displayName = Path.GetFileNameWithoutExtension(lnkPath);
                list.Add((fullAppId, safeArgs, displayName, info.Value.IconLocation));
            }
        }

        lock (PwaShortcutCacheLock)
        {
            _cachedPwaShortcuts = list;
            _pwaShortcutCacheTickMs = Environment.TickCount64;
        }

        return list;
    }

    private static string? ExtractIconFilePath(string? iconLocation)
    {
        if (string.IsNullOrWhiteSpace(iconLocation))
        {
            return null;
        }

        var comma = iconLocation.LastIndexOf(',');
        var path = (comma > 0 ? iconLocation[..comma] : iconLocation).Trim().Trim('"');
        return File.Exists(path) ? path : null;
    }

    private static string? FindWebAppIconFile(string processName, string fullAppId)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var userData = processName.ToLowerInvariant() switch
        {
            "brave" => Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data"),
            "chrome" => Path.Combine(localAppData, "Google", "Chrome", "User Data"),
            "msedge" => Path.Combine(localAppData, "Microsoft", "Edge", "User Data"),
            _ => null
        };

        return string.IsNullOrWhiteSpace(userData)
            ? null
            : FindWebAppIconInUserData(userData, fullAppId);
    }

    internal static string? FindWebAppIconInUserData(string userDataDirectory, string fullAppId)
    {
        if (string.IsNullOrWhiteSpace(userDataDirectory) ||
            string.IsNullOrWhiteSpace(fullAppId) ||
            !Directory.Exists(userDataDirectory))
        {
            return null;
        }

        var crxFolderName = $"_crx_{fullAppId}";

        var defaultIcon = TryFindIconInProfile(Path.Combine(userDataDirectory, "Default"), crxFolderName);
        if (defaultIcon is not null)
        {
            return defaultIcon;
        }

        try
        {
            foreach (var profileDir in Directory.EnumerateDirectories(userDataDirectory, "Profile *")
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                var icon = TryFindIconInProfile(profileDir, crxFolderName);
                if (icon is not null)
                {
                    return icon;
                }
            }
        }
        catch
        {
            // Yoksay.
        }

        return null;
    }

    private static string? TryFindIconInProfile(string profileDirectory, string crxFolderName)
    {
        var webAppDir = Path.Combine(profileDirectory, "Web Applications", crxFolderName);
        if (!Directory.Exists(webAppDir))
        {
            return null;
        }

        try
        {
            return Directory.EnumerateFiles(webAppDir, "*.ico").FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    internal static string? ExtractSafePwaArguments(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return null;
        }

        var parts = new List<string>(2);

        var profileMatch = ProfileArgRegex().Match(commandLine);
        if (profileMatch.Success)
        {
            parts.Add(profileMatch.Value.Trim());
        }

        var appIdMatch = AppIdArgRegex().Match(commandLine);
        if (appIdMatch.Success)
        {
            parts.Add(appIdMatch.Value.Trim());
            return string.Join(" ", parts);
        }

        var appUrlMatch = AppUrlArgRegex().Match(commandLine);
        if (appUrlMatch.Success)
        {
            parts.Add(appUrlMatch.Value.Trim());
            return string.Join(" ", parts);
        }

        return null;
    }

    internal static string FormatBrowserDisplayName(string processName) => processName.ToLowerInvariant() switch
    {
        "chrome" => "Chrome",
        "msedge" => "Edge",
        "brave" => "Brave",
        "opera" => "Opera",
        "vivaldi" => "Vivaldi",
        "firefox" => "Firefox",
        _ => processName
    };

    [GeneratedRegex(@"--profile-directory=(?:""[^""]+""|[^\s""&|;<>`]+)", RegexOptions.IgnoreCase)]
    private static partial Regex ProfileArgRegex();

    [GeneratedRegex(@"--app-id=[A-Za-z0-9_-]+", RegexOptions.IgnoreCase)]
    private static partial Regex AppIdArgRegex();

    [GeneratedRegex(@"--app=https?://[^\s""&|;<>`]+", RegexOptions.IgnoreCase)]
    private static partial Regex AppUrlArgRegex();
}
