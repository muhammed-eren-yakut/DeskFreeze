using System.Diagnostics;
using DeskFreeze.Models;
using DeskFreeze.Services.Capture;

namespace DeskFreeze.Services;

internal enum OpenWindowKind
{
    App,
    Pwa,
    ExplorerFolder,
    NormalBrowser
}

internal sealed record OpenWindowCandidate(
    IntPtr Handle,
    OpenWindowKind Kind,
    string DisplayName,
    string? ExecutablePath = null,
    string? ProcessName = null,
    string? AppUserModelId = null,
    string? FolderPath = null,
    string? PwaArguments = null);

internal sealed class WorkspaceSwitchCloser
{
    private readonly Action<string, Exception> _errorLogger;
    private readonly Func<IReadOnlyList<OpenWindowCandidate>>? _openWindowsProvider;
    private readonly Func<IntPtr, bool> _windowCloser;
    private readonly Func<IntPtr, bool> _isWindowAlive;
    private readonly TimeSpan _closeTimeout;
    private readonly bool _allowNativeEnumeration;

    public WorkspaceSwitchCloser(
        Action<string, Exception> errorLogger,
        bool allowNativeEnumeration,
        Func<IReadOnlyList<OpenWindowCandidate>>? openWindowsProvider = null,
        Func<IntPtr, bool>? windowCloser = null,
        Func<IntPtr, bool>? isWindowAlive = null,
        TimeSpan? closeTimeout = null)
    {
        _errorLogger = errorLogger;
        _allowNativeEnumeration = allowNativeEnumeration;
        _openWindowsProvider = openWindowsProvider;
        _windowCloser = windowCloser ?? NativeWindowInterop.RequestGentleClose;
        _isWindowAlive = isWindowAlive ?? (h => NativeWindowInterop.IsWindow(h) && NativeWindowInterop.IsWindowVisible(h));
        _closeTimeout = closeTimeout ?? TimeSpan.FromMilliseconds(1800);
    }

    public (List<string> Closed, List<string> CloseFailed) CloseUnmatchedWindows(WorkspaceSnapshot targetSnapshot)
    {
        var closed = new List<string>();
        var closeFailed = new List<string>();

        IReadOnlyList<OpenWindowCandidate> openWindows;
        if (_openWindowsProvider is not null)
        {
            try
            {
                openWindows = _openWindowsProvider();
            }
            catch (Exception ex)
            {
                _errorLogger("WorkspaceSwitchCloser.OpenWindowsProvider", ex);
                return (closed, closeFailed);
            }
        }
        else if (_allowNativeEnumeration)
        {
            openWindows = EnumerateCurrentOpenWindows();
        }
        else
        {
            return (closed, closeFailed);
        }

        var toClose = SelectWindowsToClose(targetSnapshot, openWindows);
        if (toClose.Count == 0)
        {
            return (closed, closeFailed);
        }

        var pending = new List<OpenWindowCandidate>(toClose.Count);
        foreach (var candidate in toClose)
        {
            try
            {
                if (_windowCloser(candidate.Handle))
                {
                    pending.Add(candidate);
                }
                else
                {
                    closeFailed.Add(candidate.DisplayName);
                }
            }
            catch (Exception ex)
            {
                _errorLogger($"WorkspaceSwitchCloser.RequestGentleClose({candidate.DisplayName})", ex);
                closeFailed.Add(candidate.DisplayName);
            }
        }

        if (pending.Count == 0)
        {
            return (closed, closeFailed);
        }

        var sw = Stopwatch.StartNew();
        while (pending.Count > 0)
        {
            for (var i = pending.Count - 1; i >= 0; i--)
            {
                if (!_isWindowAlive(pending[i].Handle))
                {
                    closed.Add(pending[i].DisplayName);
                    pending.RemoveAt(i);
                }
            }

            if (pending.Count == 0 || sw.Elapsed >= _closeTimeout)
            {
                break;
            }

            Thread.Sleep(50);
        }

        foreach (var stuck in pending)
        {
            closeFailed.Add(stuck.DisplayName);
        }

        return (closed, closeFailed);
    }

    internal static IReadOnlyList<OpenWindowCandidate> SelectWindowsToClose(
        WorkspaceSnapshot targetSnapshot,
        IReadOnlyList<OpenWindowCandidate> openWindows)
    {
        var remainingPwas = new List<AppWindowState>();
        var remainingApps = new List<AppWindowState>();

        foreach (var app in targetSnapshot.Apps ?? [])
        {
            if (app is null)
            {
                continue;
            }

            if (IsPwaAppState(app))
            {
                remainingPwas.Add(app);
            }
            else
            {
                remainingApps.Add(app);
            }
        }

        var remainingFolders = new List<string>();
        var seenTargetFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var fw in targetSnapshot.FolderWindows ?? [])
        {
            var path = fw?.Path?.Trim();
            if (!string.IsNullOrWhiteSpace(path))
            {
                var norm = RestoreService.NormalizeFolderKey(path);
                seenTargetFolders.Add(norm);
                remainingFolders.Add(norm);
            }
        }

        foreach (var f in targetSnapshot.Folders ?? [])
        {
            var path = f?.Trim();
            if (!string.IsNullOrWhiteSpace(path))
            {
                var norm = RestoreService.NormalizeFolderKey(path);
                if (seenTargetFolders.Add(norm))
                {
                    remainingFolders.Add(norm);
                }
            }
        }

        var toClose = new List<OpenWindowCandidate>();
        foreach (var open in openWindows)
        {
            switch (open.Kind)
            {
                case OpenWindowKind.NormalBrowser:
                    toClose.Add(open);
                    break;

                case OpenWindowKind.ExplorerFolder:
                {
                    var normOpen = string.IsNullOrWhiteSpace(open.FolderPath)
                        ? string.Empty
                        : RestoreService.NormalizeFolderKey(open.FolderPath);
                    var idx = remainingFolders.FindIndex(f => string.Equals(f, normOpen, StringComparison.OrdinalIgnoreCase));
                    if (idx >= 0)
                    {
                        remainingFolders.RemoveAt(idx);
                    }
                    else
                    {
                        toClose.Add(open);
                    }
                    break;
                }

                case OpenWindowKind.Pwa:
                {
                    var idx = FindMatchingTargetPwaIndex(open, remainingPwas);
                    if (idx >= 0)
                    {
                        remainingPwas.RemoveAt(idx);
                    }
                    else
                    {
                        toClose.Add(open);
                    }
                    break;
                }

                case OpenWindowKind.App:
                {
                    var idx = FindMatchingTargetAppIndex(open, remainingApps);
                    if (idx >= 0)
                    {
                        remainingApps.RemoveAt(idx);
                    }
                    else
                    {
                        toClose.Add(open);
                    }
                    break;
                }
            }
        }

        return toClose;
    }

    private static bool IsPwaAppState(AppWindowState app) =>
        !string.IsNullOrWhiteSpace(app.Arguments) &&
        (app.Arguments.Contains("--app-id=", StringComparison.OrdinalIgnoreCase) ||
         app.Arguments.Contains("--app=", StringComparison.OrdinalIgnoreCase));

    private static int FindMatchingTargetPwaIndex(OpenWindowCandidate open, List<AppWindowState> targetPwas)
    {
        for (var i = 0; i < targetPwas.Count; i++)
        {
            var target = targetPwas[i];
            var targetAppId = RestoreService.ExtractAppId(target.Arguments);
            if (!string.IsNullOrWhiteSpace(targetAppId) &&
                !string.IsNullOrWhiteSpace(open.AppUserModelId) &&
                AppWindowCaptureService.MatchesCrxAppId(open.AppUserModelId, targetAppId))
            {
                return i;
            }

            if (!string.IsNullOrWhiteSpace(open.PwaArguments) &&
                !string.IsNullOrWhiteSpace(target.Arguments) &&
                string.Equals(open.PwaArguments, target.Arguments, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }

            if (!string.IsNullOrWhiteSpace(target.ProcessName) &&
                (string.Equals(open.ProcessName, target.ProcessName, StringComparison.OrdinalIgnoreCase) ||
                 open.DisplayName.Contains(target.ProcessName, StringComparison.OrdinalIgnoreCase)))
            {
                return i;
            }
        }

        return -1;
    }

    private static int FindMatchingTargetAppIndex(OpenWindowCandidate open, List<AppWindowState> targetApps)
    {
        for (var i = 0; i < targetApps.Count; i++)
        {
            var target = targetApps[i];
            if (!string.IsNullOrWhiteSpace(target.ExecutablePath) &&
                !string.IsNullOrWhiteSpace(open.ExecutablePath) &&
                string.Equals(target.ExecutablePath, open.ExecutablePath, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }

            if (!string.IsNullOrWhiteSpace(target.ProcessName) &&
                !string.IsNullOrWhiteSpace(open.ProcessName) &&
                string.Equals(target.ProcessName, open.ProcessName, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static List<OpenWindowCandidate> EnumerateCurrentOpenWindows()
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            return EnumerateCurrentOpenWindowsOnStaThread();
        }

        List<OpenWindowCandidate> result = [];
        var staThread = new Thread(() => result = EnumerateCurrentOpenWindowsOnStaThread());
        staThread.SetApartmentState(ApartmentState.STA);
        staThread.IsBackground = true;
        staThread.Start();
        staThread.Join();
        return result;
    }

    private static List<OpenWindowCandidate> EnumerateCurrentOpenWindowsOnStaThread()
    {
        var result = new List<OpenWindowCandidate>();
        var explorerHandles = ExplorerCaptureService.EnumerateOpenExplorerHandles();
        foreach (var (hwnd, folderPath) in explorerHandles)
        {
            var label = Path.GetFileName(folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            result.Add(new OpenWindowCandidate(
                hwnd,
                OpenWindowKind.ExplorerFolder,
                string.IsNullOrWhiteSpace(label) ? folderPath : label,
                FolderPath: folderPath));
        }

        var currentPid = (uint)Environment.ProcessId;
        var cmdLineCache = new Dictionary<uint, string?>();

        try
        {
            NativeWindowInterop.EnumWindows((hWnd, lParam) =>
            {
                if (explorerHandles.ContainsKey(hWnd) ||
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
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    return true;
                }

                var processName = Path.GetFileNameWithoutExtension(exePath);
                if (AppWindowCaptureService.ExcludedProcesses.Contains(processName))
                {
                    return true;
                }

                if (!NativeWindowInterop.TryGetWindowGeometry(hWnd, out _, out _, out var width, out var height, out _) ||
                    width < 50 || height < 50)
                {
                    return true;
                }

                if (AppWindowCaptureService.BrowserProcesses.Contains(processName))
                {
                    var aumid = NativeWindowInterop.TryGetWindowAppUserModelId(hWnd);
                    if (AppWindowCaptureService.IsPwaAppUserModelId(aumid))
                    {
                        result.Add(new OpenWindowCandidate(
                            hWnd,
                            OpenWindowKind.Pwa,
                            title,
                            ExecutablePath: exePath,
                            ProcessName: processName,
                            AppUserModelId: aumid));
                        return true;
                    }

                    if (!cmdLineCache.TryGetValue(pid, out var cmdLine))
                    {
                        cmdLine = NativeWindowInterop.TryGetProcessCommandLine(pid);
                        cmdLineCache[pid] = cmdLine;
                    }

                    var pwaArgs = AppWindowCaptureService.ExtractSafePwaArguments(cmdLine);
                    if (!string.IsNullOrWhiteSpace(pwaArgs))
                    {
                        result.Add(new OpenWindowCandidate(
                            hWnd,
                            OpenWindowKind.Pwa,
                            title,
                            ExecutablePath: exePath,
                            ProcessName: processName,
                            AppUserModelId: aumid,
                            PwaArguments: pwaArgs));
                        return true;
                    }

                    result.Add(new OpenWindowCandidate(
                        hWnd,
                        OpenWindowKind.NormalBrowser,
                        title,
                        ExecutablePath: exePath,
                        ProcessName: processName));
                    return true;
                }

                result.Add(new OpenWindowCandidate(
                    hWnd,
                    OpenWindowKind.App,
                    title,
                    ExecutablePath: exePath,
                    ProcessName: processName));
                return true;
            }, IntPtr.Zero);
        }
        catch
        {
            // Yoksay.
        }

        return result;
    }
}
