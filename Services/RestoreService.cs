using System.Collections.Concurrent;
using System.Diagnostics;
using DeskFreeze.Models;
using DeskFreeze.Services.Capture;

namespace DeskFreeze.Services;

public sealed class RestoreService : IRestoreService
{
    private static readonly HashSet<string> DangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".js", ".jse",
        ".hta", ".msi", ".msp", ".scr", ".pif", ".com", ".reg", ".wsf", ".wsh"
    };

    private static readonly string[] UnsafeArgumentTokens =
    [
        "&", "|", ";", ">", "<", "`", "$(", "%COMSPEC%"
    ];

    private readonly Action<string> _launcher;
    private readonly Action<string, Exception> _errorLogger;
    private readonly Func<CaptureResult>? _currentStateProvider;
    private readonly WorkspaceSwitchCloser _switchCloser;
    private readonly bool _useNativeWindowPlacement;

    public RestoreService(
        Action<string>? launcher = null,
        Action<string, Exception>? errorLogger = null,
        Func<CaptureResult>? currentStateProvider = null)
        : this(
            launcher,
            errorLogger,
            currentStateProvider,
            openWindowsProvider: null,
            windowCloser: null,
            isWindowAlive: null,
            switchCloseTimeout: null)
    {
    }

    internal RestoreService(
        Action<string>? launcher,
        Action<string, Exception>? errorLogger,
        Func<CaptureResult>? currentStateProvider,
        Func<IReadOnlyList<OpenWindowCandidate>>? openWindowsProvider,
        Func<IntPtr, bool>? windowCloser,
        Func<IntPtr, bool>? isWindowAlive,
        TimeSpan? switchCloseTimeout = null)
    {
        _useNativeWindowPlacement = launcher is null;
        _launcher = launcher ?? LaunchWithShell;
        _errorLogger = errorLogger ?? Program.LogError;
        _currentStateProvider = currentStateProvider;
        _switchCloser = new WorkspaceSwitchCloser(
            _errorLogger,
            allowNativeEnumeration: _useNativeWindowPlacement,
            openWindowsProvider: openWindowsProvider,
            windowCloser: windowCloser,
            isWindowAlive: isWindowAlive,
            closeTimeout: switchCloseTimeout);
    }

    public RestoreReport Restore(WorkspaceSnapshot snapshot, bool switchMode = false)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var opened = new List<string>();
        var alreadyOpen = new List<string>();
        var skipped = new List<string>();
        var closed = new List<string>();
        var closeFailed = new List<string>();
        var restoredFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedHandles = new ConcurrentDictionary<IntPtr, byte>();
        var zOrderEntries = new ConcurrentBag<(IntPtr Handle, int? ZOrder, SavedWindowState State)>();

        // 0. Temiz Geçiş (Switch Mode): Hedef snapshot'ta olmayan pencereleri nazikçe (WM_CLOSE) kapat
        if (switchMode)
        {
            var (closedItems, failedItems) = _switchCloser.CloseUnmatchedWindows(snapshot);
            closed.AddRange(closedItems);
            closeFailed.AddRange(failedItems);
        }

        // 1. Mevcut açık durumu tek seferde ve hızlıca al
        var needsBrowserTabs = snapshot.Urls is { Count: > 0 };
        var liveState = CaptureCurrentOpenState(needsBrowserTabs);
        var liveFolders = new HashSet<string>(
            liveState.FolderWindows.Select(f => NormalizeFolderKey(f.Path)),
            StringComparer.OrdinalIgnoreCase);
        var liveUrls = new HashSet<string>(
            liveState.Urls.Select(BrowserTabCaptureService.NormalizeUrlForComparison),
            StringComparer.OrdinalIgnoreCase);
        var liveApps = liveState.Apps.ToList();
        var liveExplorerHandles = _useNativeWindowPlacement && snapshot.FolderWindows is { Count: > 0 }
            ? ExplorerCaptureService.EnumerateOpenExplorerHandles()
            : new Dictionary<IntPtr, string>();

        var placementTasks = new List<Task>();

        // 2. FolderWindows
        foreach (var folderWindow in snapshot.FolderWindows ?? [])
        {
            var candidate = folderWindow?.Path?.Trim();
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            if (!Directory.Exists(candidate))
            {
                skipped.Add(candidate);
                continue;
            }

            var normKey = NormalizeFolderKey(candidate);
            restoredFolders.Add(normKey);

            if (liveFolders.Contains(normKey))
            {
                alreadyOpen.Add(candidate);
                if (_useNativeWindowPlacement && folderWindow!.Width > 0 && folderWindow.Height > 0)
                {
                    var matchHwnd = liveExplorerHandles
                        .FirstOrDefault(kv => !usedHandles.ContainsKey(kv.Key) &&
                                              string.Equals(NormalizeFolderKey(kv.Value), normKey, StringComparison.OrdinalIgnoreCase))
                        .Key;
                    if (matchHwnd != IntPtr.Zero && usedHandles.TryAdd(matchHwnd, 0))
                    {
                        AlignWindowIfDifferent(matchHwnd, folderWindow.X, folderWindow.Y, folderWindow.Width, folderWindow.Height, folderWindow.WindowState);
                        zOrderEntries.Add((matchHwnd, folderWindow.ZOrder, folderWindow.WindowState));
                    }
                }
                continue;
            }

            if (!_useNativeWindowPlacement)
            {
                TryOpen(candidate, opened, skipped);
                continue;
            }

            try
            {
                Process.Start(new ProcessStartInfo(candidate) { UseShellExecute = true });
                opened.Add(candidate);

                if (folderWindow!.Width > 0 && folderWindow.Height > 0)
                {
                    var fwCopy = folderWindow;
                    var beforeSnapshot = new Dictionary<IntPtr, string>(liveExplorerHandles);
                    placementTasks.Add(Task.Run(() =>
                    {
                        var hwnd = PollForExplorerHandle(normKey, beforeSnapshot, usedHandles, TimeSpan.FromMilliseconds(2500));
                        if (hwnd != IntPtr.Zero && usedHandles.TryAdd(hwnd, 0))
                        {
                            NativeWindowInterop.ApplyWindowPlacement(hwnd, fwCopy.X, fwCopy.Y, fwCopy.Width, fwCopy.Height, fwCopy.WindowState);
                            zOrderEntries.Add((hwnd, fwCopy.ZOrder, fwCopy.WindowState));
                        }
                    }));
                }
            }
            catch (Exception ex)
            {
                _errorLogger($"RestoreService.OpenFolder({candidate})", ex);
                skipped.Add(candidate);
            }
        }

        // 3. Eski format Folders
        foreach (var folder in snapshot.Folders ?? [])
        {
            var candidate = folder?.Trim();
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            var normKey = NormalizeFolderKey(candidate);
            if (restoredFolders.Contains(normKey))
            {
                continue;
            }

            if (!Directory.Exists(candidate))
            {
                skipped.Add(candidate);
                continue;
            }

            if (liveFolders.Contains(normKey))
            {
                alreadyOpen.Add(candidate);
                continue;
            }

            TryOpen(candidate, opened, skipped);
        }

        // 4. Uygulamalar ve PWA'lar
        foreach (var app in snapshot.Apps ?? [])
        {
            if (app is null)
            {
                continue;
            }

            var exePath = app.ExecutablePath?.Trim();
            if (string.IsNullOrWhiteSpace(exePath))
            {
                continue;
            }

            if (!IsSafeExecutablePath(exePath) || !IsSafeArguments(app.Arguments) || !File.Exists(exePath))
            {
                skipped.Add(exePath);
                continue;
            }

            if (IsAppAlreadyOpenInLiveState(app, liveApps))
            {
                alreadyOpen.Add(exePath);
                if (_useNativeWindowPlacement && app.Width > 0 && app.Height > 0)
                {
                    var existingHandle = FindRunningWindowHandle(app, exePath, usedHandles);
                    if (existingHandle != IntPtr.Zero && usedHandles.TryAdd(existingHandle, 0))
                    {
                        AlignWindowIfDifferent(existingHandle, app.X, app.Y, app.Width, app.Height, app.WindowState);
                        zOrderEntries.Add((existingHandle, app.ZOrder, app.WindowState));
                    }
                }
                continue;
            }

            if (!_useNativeWindowPlacement)
            {
                TryOpen(exePath, opened, skipped);
                continue;
            }

            var existingNativeHandle = FindRunningWindowHandle(app, exePath, usedHandles);
            if (existingNativeHandle != IntPtr.Zero && usedHandles.TryAdd(existingNativeHandle, 0))
            {
                alreadyOpen.Add(exePath);
                if (app.Width > 0 && app.Height > 0)
                {
                    AlignWindowIfDifferent(existingNativeHandle, app.X, app.Y, app.Width, app.Height, app.WindowState);
                }
                zOrderEntries.Add((existingNativeHandle, app.ZOrder, app.WindowState));
                continue;
            }

            try
            {
                var startInfo = new ProcessStartInfo(exePath)
                {
                    Arguments = app.Arguments ?? string.Empty,
                    UseShellExecute = true
                };

                var proc = Process.Start(startInfo);
                opened.Add(exePath);

                if (proc is not null && app.Width > 0 && app.Height > 0)
                {
                    var appCopy = app;
                    placementTasks.Add(Task.Run(() =>
                    {
                        try
                        {
                            try { proc.WaitForInputIdle(2000); } catch { }
                            var handle = PollForProcessMainWindow(proc, appCopy, exePath, usedHandles, TimeSpan.FromMilliseconds(2500));
                            if (handle != IntPtr.Zero && usedHandles.TryAdd(handle, 0))
                            {
                                NativeWindowInterop.ApplyWindowPlacement(handle, appCopy.X, appCopy.Y, appCopy.Width, appCopy.Height, appCopy.WindowState);
                                zOrderEntries.Add((handle, appCopy.ZOrder, appCopy.WindowState));
                            }
                        }
                        finally
                        {
                            proc.Dispose();
                        }
                    }));
                }
                else
                {
                    proc?.Dispose();
                }
            }
            catch (Exception ex)
            {
                _errorLogger($"RestoreService.OpenApp({exePath})", ex);
                skipped.Add(exePath);
            }
        }

        // 5. Dosyalar
        foreach (var file in snapshot.Files ?? [])
        {
            var candidate = file?.Trim();
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            if (!IsSafeFileToOpen(candidate) || !File.Exists(candidate))
            {
                skipped.Add(candidate);
                continue;
            }

            TryOpen(candidate, opened, skipped);
        }

        // 6. Web Siteleri (zaten açık olan URL'leri tekrar açma)
        var openedUrlCount = 0;
        foreach (var url in snapshot.Urls ?? [])
        {
            var candidate = url?.Trim();
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            if (!IsValidHttpUrl(candidate))
            {
                skipped.Add(candidate);
                continue;
            }

            var normUrl = BrowserTabCaptureService.NormalizeUrlForComparison(candidate);
            if (liveUrls.Contains(normUrl))
            {
                alreadyOpen.Add(candidate);
                continue;
            }

            if (switchMode && _useNativeWindowPlacement && openedUrlCount == 1)
            {
                // İlk sekme yeni tarayıcı penceresini oluştururken sonraki sekmelerin aynı pencerede açılmasını sağla
                Thread.Sleep(350);
            }

            var beforeCount = opened.Count;
            TryOpen(candidate, opened, skipped);
            if (opened.Count > beforeCount)
            {
                openedUrlCount++;
            }
        }

        // 7. Normal tarayıcı penceresi konum/boyut ve Z-Order hizalaması
        if (_useNativeWindowPlacement && snapshot.BrowserWindows is { Count: > 0 })
        {
            foreach (var bw in snapshot.BrowserWindows)
            {
                if (bw is null || bw.Width <= 0 || bw.Height <= 0)
                {
                    continue;
                }

                var bwCopy = bw;
                placementTasks.Add(Task.Run(() =>
                {
                    var handle = PollForNormalBrowserWindowHandle(bwCopy, usedHandles, TimeSpan.FromMilliseconds(2500));
                    if (handle != IntPtr.Zero && usedHandles.TryAdd(handle, 0))
                    {
                        AlignWindowIfDifferent(handle, bwCopy.X, bwCopy.Y, bwCopy.Width, bwCopy.Height, bwCopy.WindowState);
                        zOrderEntries.Add((handle, bwCopy.ZOrder, bwCopy.WindowState));
                    }
                }));
            }
        }

        // Paralel pencere hizalamalarını tek bütçede tamamla
        if (placementTasks.Count > 0)
        {
            try
            {
                Task.WaitAll([.. placementTasks], TimeSpan.FromSeconds(3));
            }
            catch
            {
                // Zaman aşımı geri yüklemeyi bozmamalı.
            }
        }

        // 8. Tüm pencereleri kaydedilen ön-arka katman sırasına (Z-Order) diz
        if (_useNativeWindowPlacement && !zOrderEntries.IsEmpty)
        {
            var orderedHandles = NativeWindowInterop.OrderHandlesFrontToBack(zOrderEntries);
            NativeWindowInterop.ApplyZOrderStack(orderedHandles);

            // Çoklu sekme açan tarayıcılar son sekmede penceresini öne çekebileceğinden kısa bekleme sonrası Z-Order'ı sabitle
            if (openedUrlCount > 0)
            {
                Thread.Sleep(300);
                NativeWindowInterop.ApplyZOrderStack(orderedHandles);
            }
        }

        return new RestoreReport(opened, skipped, alreadyOpen, closed, closeFailed);
    }

    internal static IReadOnlyList<OpenWindowCandidate> SelectWindowsToClose(
        WorkspaceSnapshot targetSnapshot,
        IReadOnlyList<OpenWindowCandidate> openWindows)
        => WorkspaceSwitchCloser.SelectWindowsToClose(targetSnapshot, openWindows);

    private CaptureResult CaptureCurrentOpenState(bool captureBrowserTabs)
    {
        if (_currentStateProvider is not null)
        {
            try
            {
                return _currentStateProvider();
            }
            catch
            {
                return new CaptureResult([], [], []);
            }
        }

        if (!_useNativeWindowPlacement)
        {
            return new CaptureResult([], [], []);
        }

        try
        {
            return new WindowCaptureService(_errorLogger).CaptureWorkspace(captureBrowserTabs: captureBrowserTabs);
        }
        catch
        {
            return new CaptureResult([], [], []);
        }
    }

    private static bool IsAppAlreadyOpenInLiveState(AppWindowState target, List<AppWindowState> liveApps)
    {
        for (var i = 0; i < liveApps.Count; i++)
        {
            var live = liveApps[i];
            if (!string.Equals(live.ExecutablePath, target.ExecutablePath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // PWA pencereleri aynı tarayıcı exe'sini paylaşır; ProcessName (uygulama adı) veya Arguments eşleşmeli
            var isTargetPwa = !string.IsNullOrWhiteSpace(target.Arguments) &&
                              (target.Arguments.Contains("--app-id=", StringComparison.OrdinalIgnoreCase) ||
                               target.Arguments.Contains("--app=", StringComparison.OrdinalIgnoreCase));

            if (isTargetPwa)
            {
                var sameArgs = !string.IsNullOrWhiteSpace(live.Arguments) &&
                               string.Equals(live.Arguments, target.Arguments, StringComparison.OrdinalIgnoreCase);
                var sameName = string.Equals(live.ProcessName, target.ProcessName, StringComparison.OrdinalIgnoreCase);
                if (!sameArgs && !sameName)
                {
                    continue;
                }
            }

            liveApps.RemoveAt(i);
            return true;
        }

        return false;
    }

    private static void AlignWindowIfDifferent(
        IntPtr hWnd,
        int x,
        int y,
        int width,
        int height,
        SavedWindowState state)
    {
        if (NativeWindowInterop.TryGetWindowGeometry(hWnd, out var cx, out var cy, out var cw, out var ch, out var cs))
        {
            var sameRect = cx == x && cy == y && cw == width && ch == height;
            if (sameRect && cs == state)
            {
                return;
            }
        }

        NativeWindowInterop.ApplyWindowPlacement(hWnd, x, y, width, height, state);
    }

    private static IntPtr PollForExplorerHandle(
        string normalizedTarget,
        Dictionary<IntPtr, string> beforeHandles,
        ConcurrentDictionary<IntPtr, byte> usedHandles,
        TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            var current = ExplorerCaptureService.EnumerateOpenExplorerHandles();
            foreach (var (hwnd, openPath) in current)
            {
                if (!usedHandles.ContainsKey(hwnd) &&
                    !beforeHandles.ContainsKey(hwnd) &&
                    string.Equals(NormalizeFolderKey(openPath), normalizedTarget, StringComparison.OrdinalIgnoreCase))
                {
                    return hwnd;
                }
            }

            Thread.Sleep(120);
        }

        return IntPtr.Zero;
    }

    private static IntPtr PollForProcessMainWindow(
        Process process,
        AppWindowState app,
        string exePath,
        ConcurrentDictionary<IntPtr, byte> usedHandles,
        TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            try
            {
                process.Refresh();
                if (!process.HasExited &&
                    process.MainWindowHandle != IntPtr.Zero &&
                    !usedHandles.ContainsKey(process.MainWindowHandle))
                {
                    return process.MainWindowHandle;
                }
            }
            catch
            {
                // Launcher süreci devretmiş olabilir.
            }

            var fallback = FindRunningWindowHandle(app, exePath, usedHandles);
            if (fallback != IntPtr.Zero)
            {
                return fallback;
            }

            Thread.Sleep(120);
        }

        return IntPtr.Zero;
    }

    private static IntPtr FindRunningWindowHandle(
        AppWindowState app,
        string exePath,
        ConcurrentDictionary<IntPtr, byte> usedHandles)
    {
        var targetName = string.IsNullOrWhiteSpace(app.ProcessName)
            ? Path.GetFileNameWithoutExtension(exePath)
            : app.ProcessName;
        var isPwa = !string.IsNullOrWhiteSpace(app.Arguments) &&
                    (app.Arguments.Contains("--app-id=", StringComparison.OrdinalIgnoreCase) ||
                     app.Arguments.Contains("--app=", StringComparison.OrdinalIgnoreCase));
        var matched = IntPtr.Zero;

        try
        {
            NativeWindowInterop.EnumWindows((hWnd, lParam) =>
            {
                if (usedHandles.ContainsKey(hWnd) ||
                    !NativeWindowInterop.IsWindowVisible(hWnd) ||
                    NativeWindowInterop.IsCloaked(hWnd))
                {
                    return true;
                }

                var exStyle = NativeWindowInterop.GetWindowLong(hWnd, NativeWindowInterop.GWL_EXSTYLE);
                if ((exStyle & NativeWindowInterop.WS_EX_TOOLWINDOW) != 0)
                {
                    return true;
                }

                NativeWindowInterop.GetWindowThreadProcessId(hWnd, out var pid);
                if (pid == 0)
                {
                    return true;
                }

                var runningExe = NativeWindowInterop.TryGetProcessImagePath(pid);
                if (string.IsNullOrWhiteSpace(runningExe))
                {
                    return true;
                }

                if (!string.Equals(runningExe, exePath, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(Path.GetFileNameWithoutExtension(runningExe), targetName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (isPwa)
                {
                    var appId = ExtractAppId(app.Arguments);
                    if (!string.IsNullOrWhiteSpace(appId))
                    {
                        var aumid = NativeWindowInterop.TryGetWindowAppUserModelId(hWnd);
                        if (!string.IsNullOrWhiteSpace(aumid))
                        {
                            if (!AppWindowCaptureService.MatchesCrxAppId(aumid, appId))
                            {
                                return true;
                            }

                            matched = hWnd;
                            return false;
                        }
                    }

                    var title = NativeWindowInterop.GetTitle(hWnd);
                    if (!title.Contains(targetName, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }

                matched = hWnd;
                return false;
            }, IntPtr.Zero);
        }
        catch
        {
            // Yoksay.
        }

        return matched;
    }

    private static IntPtr PollForNormalBrowserWindowHandle(
        BrowserWindowState browserWindow,
        ConcurrentDictionary<IntPtr, byte> usedHandles,
        TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            var found = FindNormalBrowserWindowHandle(browserWindow, usedHandles);
            if (found != IntPtr.Zero)
            {
                return found;
            }

            Thread.Sleep(120);
        }

        return IntPtr.Zero;
    }

    private static IntPtr FindNormalBrowserWindowHandle(
        BrowserWindowState browserWindow,
        ConcurrentDictionary<IntPtr, byte> usedHandles)
    {
        var matched = IntPtr.Zero;
        var targetExe = browserWindow.ExecutablePath;
        var targetProc = browserWindow.ProcessName;

        try
        {
            NativeWindowInterop.EnumWindows((hWnd, lParam) =>
            {
                if (usedHandles.ContainsKey(hWnd) ||
                    !NativeWindowInterop.IsWindowVisible(hWnd) ||
                    NativeWindowInterop.IsCloaked(hWnd))
                {
                    return true;
                }

                var exStyle = NativeWindowInterop.GetWindowLong(hWnd, NativeWindowInterop.GWL_EXSTYLE);
                if ((exStyle & NativeWindowInterop.WS_EX_TOOLWINDOW) != 0)
                {
                    return true;
                }

                NativeWindowInterop.GetWindowThreadProcessId(hWnd, out var pid);
                if (pid == 0)
                {
                    return true;
                }

                var runningExe = NativeWindowInterop.TryGetProcessImagePath(pid);
                if (string.IsNullOrWhiteSpace(runningExe))
                {
                    return true;
                }

                var exeMatch = !string.IsNullOrWhiteSpace(targetExe) &&
                               string.Equals(runningExe, targetExe, StringComparison.OrdinalIgnoreCase);
                var procMatch = !string.IsNullOrWhiteSpace(targetProc) &&
                                string.Equals(Path.GetFileNameWithoutExtension(runningExe), targetProc, StringComparison.OrdinalIgnoreCase);
                if (!exeMatch && !procMatch)
                {
                    return true;
                }

                var aumid = NativeWindowInterop.TryGetWindowAppUserModelId(hWnd);
                if (AppWindowCaptureService.IsPwaAppUserModelId(aumid))
                {
                    return true;
                }

                matched = hWnd;
                return false;
            }, IntPtr.Zero);
        }
        catch
        {
            // Yoksay.
        }

        return matched;
    }

    private void TryOpen(string target, List<string> opened, List<string> skipped)
    {
        try
        {
            _launcher(target);
            opened.Add(target);
        }
        catch (Exception ex)
        {
            _errorLogger($"RestoreService.TryOpen({target})", ex);
            skipped.Add(target);
        }
    }

    private static void LaunchWithShell(string target)
    {
        Process.Start(new ProcessStartInfo(target)
        {
            UseShellExecute = true
        });
    }

    internal static string NormalizeFolderKey(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full);
            return string.Equals(full, root, StringComparison.OrdinalIgnoreCase)
                ? full
                : full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }

    internal static bool IsSafeExecutablePath(string path)
    {
        var ext = Path.GetExtension(path);
        return string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsSafeFileToOpen(string path)
    {
        var ext = Path.GetExtension(path);
        return string.IsNullOrEmpty(ext) || !DangerousExtensions.Contains(ext);
    }

    internal static bool IsSafeArguments(string? arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments))
        {
            return true;
        }

        foreach (var token in UnsafeArgumentTokens)
        {
            if (arguments.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidHttpUrl(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
               uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }

    internal static string? ExtractAppId(string? arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments))
        {
            return null;
        }

        const string prefix = "--app-id=";
        var idx = arguments.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return null;
        }

        var start = idx + prefix.Length;
        var end = start;
        while (end < arguments.Length && !char.IsWhiteSpace(arguments[end]) && arguments[end] != '"')
        {
            end++;
        }

        return end > start ? arguments[start..end] : null;
    }
}
