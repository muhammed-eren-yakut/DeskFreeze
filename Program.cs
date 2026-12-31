using DeskFreeze.Services;
using DeskFreeze.UI;

namespace DeskFreeze;

internal static class Program
{
    private const string MutexName = @"Local\DeskFreeze_SingleInstance_Mutex";
    private const string ShowEventName = @"Local\DeskFreeze_ShowWindow_Event";

    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            if (EventWaitHandle.TryOpenExisting(ShowEventName, out var existingEvent))
            {
                using (existingEvent)
                {
                    existingEvent.Set();
                }
            }

            return;
        }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, argsEx) => LogError("UIThreadException", argsEx.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, argsEx) =>
        {
            if (argsEx.ExceptionObject is Exception ex)
            {
                LogError("UnhandledException", ex);
            }
        };

        ApplicationConfiguration.Initialize();

        var startMinimizedArg = args.Any(a => a.Equals(SystemIntegrationService.MinimizedArgument, StringComparison.OrdinalIgnoreCase));

        using var showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var storage = new SnapshotStorage();
        var settingsStorage = new SettingsStorage();
        var systemIntegration = new SystemIntegrationService();
        var restoreService = new RestoreService();
        var captureService = new WindowCaptureService();

        Application.Run(new TrayContext(
            storage,
            settingsStorage,
            systemIntegration,
            restoreService,
            captureService,
            storage.SnapshotsDirectory,
            showWindowEvent,
            startMinimizedArg));
    }

    private const long MaxLogBytes = 1024 * 1024;
    private const int RetainedLogTailBytes = 256 * 1024;

    internal static void LogError(string context, Exception ex)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "DeskFreeze");
            Directory.CreateDirectory(dir);
            var logPath = Path.Combine(dir, "deskfreeze.log");

            TrimLogIfOversized(logPath);

            var line = $"[{DateTimeOffset.Now:O}] [{context}] {ex}{Environment.NewLine}";
            File.AppendAllText(logPath, line);
        }
        catch
        {
            // Loglama hatası uygulamayı çökertmemeli.
        }
    }

    internal static void ClearLog()
    {
        try
        {
            var logPath = SystemIntegrationService.GetLogFilePath();
            if (File.Exists(logPath))
            {
                File.WriteAllText(logPath, string.Empty);
            }
        }
        catch
        {
            // Yoksay.
        }
    }

    private static void TrimLogIfOversized(string logPath)
    {
        if (!File.Exists(logPath))
        {
            return;
        }

        var info = new FileInfo(logPath);
        if (info.Length <= MaxLogBytes)
        {
            return;
        }

        var keepBytes = (int)Math.Min(info.Length, RetainedLogTailBytes);
        var buffer = new byte[keepBytes];
        using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            fs.Seek(-keepBytes, SeekOrigin.End);
            _ = fs.Read(buffer, 0, keepBytes);
        }

        File.WriteAllBytes(logPath, buffer);
    }
}
