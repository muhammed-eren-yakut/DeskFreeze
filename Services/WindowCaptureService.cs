using DeskFreeze.Models;
using DeskFreeze.Services.Capture;

namespace DeskFreeze.Services;

public sealed record CaptureResult(
    IReadOnlyList<AppWindowState> Apps,
    IReadOnlyList<FolderWindowState> FolderWindows,
    IReadOnlyList<string> Urls,
    IReadOnlyList<BrowserTabInfo>? BrowserTabs = null,
    IReadOnlyList<BrowserWindowState>? BrowserWindows = null);

public sealed class WindowCaptureService
{
    private readonly ExplorerCaptureService _explorerCapture;
    private readonly AppWindowCaptureService _appCapture;
    private readonly BrowserTabCaptureService _browserCapture;

    public WindowCaptureService(
        Action<string, Exception>? errorLogger = null,
        int[]? cdpPorts = null)
    {
        _explorerCapture = new ExplorerCaptureService(errorLogger);
        _appCapture = new AppWindowCaptureService(errorLogger);
        _browserCapture = new BrowserTabCaptureService(errorLogger, cdpPorts);
    }

    public CaptureResult CaptureWorkspace(bool captureBrowserTabs = true)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            return CaptureWorkspaceOnStaThread(captureBrowserTabs);
        }

        CaptureResult result = new([], [], []);
        var staThread = new Thread(() => result = CaptureWorkspaceOnStaThread(captureBrowserTabs));
        staThread.SetApartmentState(ApartmentState.STA);
        staThread.IsBackground = true;
        staThread.Start();
        staThread.Join();
        return result;
    }

    public IReadOnlyList<string> CaptureOpenExplorerFolders()
    {
        return _explorerCapture.CaptureOpenFolders().Select(f => f.Path).ToList();
    }

    private CaptureResult CaptureWorkspaceOnStaThread(bool captureBrowserTabs)
    {
        var zOrderMap = NativeWindowInterop.CaptureTopLevelZOrderMap();
        var appTask = Task.Run(() => _appCapture.CaptureApplications(zOrderMap));
        var folderWindows = _explorerCapture.CaptureOpenFolders(zOrderMap);
        var appOutput = appTask.GetAwaiter().GetResult();
        var browserResult = _browserCapture.CaptureAndClassifyBrowsers(appOutput.Browsers, captureBrowserTabs);

        var allApps = new List<AppWindowState>(appOutput.Apps.Count + browserResult.PwaAndBrowserApps.Count);
        allApps.AddRange(appOutput.Apps);
        allApps.AddRange(browserResult.PwaAndBrowserApps);

        var urls = browserResult.NormalBrowserTabs.Select(t => t.Url).ToList();
        return new CaptureResult(allApps, folderWindows, urls, browserResult.NormalBrowserTabs, browserResult.NormalBrowserWindows);
    }

    // Geriye dönük uyumluluk ve birim testleri için köprü yardımcıları
    internal static Dictionary<IntPtr, string> EnumerateOpenExplorerHandles()
        => ExplorerCaptureService.EnumerateOpenExplorerHandles();

    internal static string? ResolveKnownFolderPath(string? locationUrl, string? selfPath, string? locationName)
        => ExplorerCaptureService.ResolveKnownFolderPath(locationUrl, selfPath, locationName);

    internal static string CleanExplorerWindowTitle(string title)
        => ExplorerCaptureService.CleanExplorerWindowTitle(title);

    internal static IReadOnlyList<(string Url, string Title)> ParseCdpTabsJson(string json)
        => BrowserTabCaptureService.ParseCdpTabsJson(json);

    internal static string? NormalizeCapturedBrowserUrl(string? raw)
        => BrowserTabCaptureService.NormalizeCapturedBrowserUrl(raw);

    internal static string CleanBrowserTabTitle(string rawName)
        => BrowserTabCaptureService.CleanBrowserTabTitle(rawName);
}
