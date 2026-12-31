using System.Reflection;
using System.Runtime.InteropServices;

namespace DeskFreeze.Services;

public sealed class SystemIntegrationService
{
    private const string ShortcutFileName = "DeskFreeze.lnk";
    internal const string MinimizedArgument = "--minimized";

    private readonly string _startupDirectory;
    private readonly string _desktopDirectory;
    private readonly string _executablePath;
    private readonly string? _iconPath;
    private readonly Action<string, Exception> _errorLogger;

    public SystemIntegrationService(
        string? startupDirectory = null,
        string? desktopDirectory = null,
        string? executablePath = null,
        string? iconPath = null,
        Action<string, Exception>? errorLogger = null)
    {
        _startupDirectory = string.IsNullOrWhiteSpace(startupDirectory)
            ? Environment.GetFolderPath(Environment.SpecialFolder.Startup)
            : startupDirectory;
        _desktopDirectory = string.IsNullOrWhiteSpace(desktopDirectory)
            ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            : desktopDirectory;
        _executablePath = string.IsNullOrWhiteSpace(executablePath)
            ? ResolveCurrentExecutablePath()
            : executablePath;
        _iconPath = string.IsNullOrWhiteSpace(iconPath)
            ? ResolveIconPath(_executablePath)
            : iconPath;
        _errorLogger = errorLogger ?? Program.LogError;
    }

    public string StartupShortcutPath => Path.Combine(_startupDirectory, ShortcutFileName);
    public string DesktopShortcutPath => Path.Combine(_desktopDirectory, ShortcutFileName);
    public string ExecutablePath => _executablePath;

    public static string GetLogFilePath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DeskFreeze",
        "deskfreeze.log");

    public static string GetAppVersion()
    {
        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        return ver is null ? "1.0.0" : $"{ver.Major}.{ver.Minor}.{ver.Build}";
    }

    public bool IsStartWithWindowsEnabled() => File.Exists(StartupShortcutPath);

    public bool IsDesktopShortcutPresent() => File.Exists(DesktopShortcutPath);

    public bool SetStartWithWindows(bool enabled)
    {
        try
        {
            if (enabled)
            {
                CreateShortcut(StartupShortcutPath, _executablePath, MinimizedArgument, _iconPath);
            }
            else if (File.Exists(StartupShortcutPath))
            {
                File.Delete(StartupShortcutPath);
            }

            return true;
        }
        catch (Exception ex)
        {
            _errorLogger($"SystemIntegrationService.SetStartWithWindows({enabled})", ex);
            return false;
        }
    }

    public bool SetDesktopShortcut(bool enabled)
    {
        try
        {
            if (enabled)
            {
                CreateShortcut(DesktopShortcutPath, _executablePath, arguments: string.Empty, _iconPath);
            }
            else if (File.Exists(DesktopShortcutPath))
            {
                File.Delete(DesktopShortcutPath);
            }

            return true;
        }
        catch (Exception ex)
        {
            _errorLogger($"SystemIntegrationService.SetDesktopShortcut({enabled})", ex);
            return false;
        }
    }

    internal static (string TargetPath, string Arguments, string IconLocation)? ReadShortcutInfo(string shortcutPath)
    {
        if (!File.Exists(shortcutPath))
        {
            return null;
        }

        object? shell = null;
        object? shortcut = null;
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
            {
                return null;
            }

            shell = Activator.CreateInstance(shellType);
            if (shell is null)
            {
                return null;
            }

            shortcut = shellType.InvokeMember(
                "CreateShortcut",
                BindingFlags.InvokeMethod,
                binder: null,
                target: shell,
                args: [shortcutPath]);
            if (shortcut is null)
            {
                return null;
            }

            var st = shortcut.GetType();
            var target = st.InvokeMember("TargetPath", BindingFlags.GetProperty, null, shortcut, null) as string ?? string.Empty;
            var args = st.InvokeMember("Arguments", BindingFlags.GetProperty, null, shortcut, null) as string ?? string.Empty;
            var icon = st.InvokeMember("IconLocation", BindingFlags.GetProperty, null, shortcut, null) as string ?? string.Empty;
            return (target, args, icon);
        }
        finally
        {
            ReleaseCom(shortcut);
            ReleaseCom(shell);
        }
    }

    private static void CreateShortcut(string shortcutPath, string targetPath, string arguments, string? iconPath)
    {
        var parentDir = Path.GetDirectoryName(shortcutPath);
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        object? shell = null;
        object? shortcut = null;
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell")
                ?? throw new InvalidOperationException("WScript.Shell COM nesnesi bulunamadı.");
            shell = Activator.CreateInstance(shellType)
                ?? throw new InvalidOperationException("WScript.Shell başlatılamadı.");

            shortcut = shellType.InvokeMember(
                "CreateShortcut",
                BindingFlags.InvokeMethod,
                binder: null,
                target: shell,
                args: [shortcutPath])
                ?? throw new InvalidOperationException("Kısayol oluşturulamadı.");

            var st = shortcut.GetType();
            st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, [targetPath]);
            st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, [Path.GetDirectoryName(targetPath) ?? string.Empty]);
            st.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, [arguments]);
            st.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, ["DeskFreeze — Çalışma Bağlamı Dondurucu"]);

            var effectiveIcon = !string.IsNullOrWhiteSpace(iconPath) && File.Exists(iconPath)
                ? $"{iconPath},0"
                : $"{targetPath},0";
            st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, [effectiveIcon]);

            st.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        }
        finally
        {
            ReleaseCom(shortcut);
            ReleaseCom(shell);
        }
    }

    private static string ResolveCurrentExecutablePath()
    {
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath))
        {
            return processPath;
        }

        return Path.Combine(AppContext.BaseDirectory, "DeskFreeze.exe");
    }

    private static string? ResolveIconPath(string exePath)
    {
        var exeDir = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory;
        var directIcon = Path.Combine(exeDir, "Assets", "deskfreeze.ico");
        if (File.Exists(directIcon))
        {
            return directIcon;
        }

        var parentIcon = Path.GetFullPath(Path.Combine(exeDir, "..", "Assets", "deskfreeze.ico"));
        return File.Exists(parentIcon) ? parentIcon : null;
    }

    private static void ReleaseCom(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            try
            {
                Marshal.ReleaseComObject(comObject);
            }
            catch
            {
                // Yoksay.
            }
        }
    }
}
