using System.Text.Json.Serialization;

namespace DeskFreeze.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SavedWindowState
{
    Normal,
    Maximized,
    Minimized
}

public sealed class AppWindowState
{
    public string ProcessName { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string WindowTitle { get; set; } = string.Empty;
    public string? IconPath { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public SavedWindowState WindowState { get; set; } = SavedWindowState.Normal;
    public int? ZOrder { get; set; }
}

public sealed class FolderWindowState
{
    public string Path { get; set; } = string.Empty;
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public SavedWindowState WindowState { get; set; } = SavedWindowState.Normal;
    public int? ZOrder { get; set; }
}

public sealed class BrowserWindowState
{
    public string ProcessName { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public SavedWindowState WindowState { get; set; } = SavedWindowState.Normal;
    public int? ZOrder { get; set; }
}

public sealed class WorkspaceSnapshot
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<string> Folders { get; set; } = [];
    public List<string> Files { get; set; } = [];
    public List<string> Urls { get; set; } = [];
    public List<AppWindowState> Apps { get; set; } = [];
    public List<FolderWindowState> FolderWindows { get; set; } = [];
    public List<BrowserWindowState> BrowserWindows { get; set; } = [];
    public string? Hotkey { get; set; }
}
