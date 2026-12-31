namespace DeskFreeze.Models;

public sealed class AppSettings
{
    public const string DefaultQuickFreezeHotkey = "Ctrl+Alt+Shift+D";
    public const string ThemeDark = "Dark";
    public const string ThemeLight = "Light";

    public string QuickFreezeHotkey { get; set; } = DefaultQuickFreezeHotkey;
    public bool StartWithWindows { get; set; } = false;
    public bool StartMinimizedToTray { get; set; } = false;
    public bool ShowNotifications { get; set; } = true;
    public bool ShowRestoreSummary { get; set; } = true;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool CaptureBrowserTabs { get; set; } = true;
    public string Theme { get; set; } = ThemeDark;
}
