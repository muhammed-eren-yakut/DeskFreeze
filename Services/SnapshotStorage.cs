using System.Text;
using System.Text.Json;
using DeskFreeze.Models;

namespace DeskFreeze.Services;

public sealed class SnapshotStorage : ISnapshotStorage
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private readonly Action<string, Exception> _errorLogger;

    public string SnapshotsDirectory { get; }

    public SnapshotStorage(
        string? snapshotsDirectory = null,
        Action<string, Exception>? errorLogger = null)
    {
        _errorLogger = errorLogger ?? Program.LogError;
        SnapshotsDirectory = string.IsNullOrWhiteSpace(snapshotsDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "DeskFreeze",
                "snapshots")
            : snapshotsDirectory;
    }

    public IReadOnlyList<WorkspaceSnapshot> LoadAll()
    {
        if (!Directory.Exists(SnapshotsDirectory))
        {
            return [];
        }

        var snapshots = new List<WorkspaceSnapshot>();
        foreach (var file in Directory.EnumerateFiles(SnapshotsDirectory, "*.json"))
        {
            var snapshot = TryReadFile(file);
            if (snapshot is not null)
            {
                snapshots.Add(snapshot);
            }
        }

        snapshots.Sort((a, b) => b.CreatedAt.CompareTo(a.CreatedAt));
        return snapshots;
    }

    public WorkspaceSnapshot? Load(string id)
    {
        var path = GetSafeSnapshotPath(id);
        if (path is null || !File.Exists(path))
        {
            return null;
        }

        return TryReadFile(path);
    }

    public void Save(WorkspaceSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        Directory.CreateDirectory(SnapshotsDirectory);

        if (string.IsNullOrWhiteSpace(snapshot.Id) || !IsSafeId(snapshot.Id))
        {
            snapshot.Id = Guid.NewGuid().ToString("N");
        }

        var normalized = Normalize(snapshot);
        var targetPath = Path.Combine(SnapshotsDirectory, $"{normalized.Id}.json");
        var tempPath = Path.Combine(SnapshotsDirectory, $"{normalized.Id}.{Guid.NewGuid():N}.tmp");

        try
        {
            var json = JsonSerializer.Serialize(normalized, JsonOptions);
            File.WriteAllText(tempPath, json, Utf8NoBom);

            if (File.Exists(targetPath))
            {
                File.Replace(tempPath, targetPath, destinationBackupFileName: null);
            }
            else
            {
                File.Move(tempPath, targetPath);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Geçici dosya silinemezse yoksay.
                }
            }
        }
    }

    public bool Delete(string id)
    {
        var path = GetSafeSnapshotPath(id);
        if (path is null || !File.Exists(path))
        {
            return false;
        }

        File.Delete(path);
        return true;
    }

    private WorkspaceSnapshot? TryReadFile(string filePath)
    {
        try
        {
            var fileId = Path.GetFileNameWithoutExtension(filePath);
            if (!IsSafeId(fileId))
            {
                return null;
            }

            var json = File.ReadAllText(filePath, Utf8NoBom);
            var snapshot = JsonSerializer.Deserialize<WorkspaceSnapshot>(json, JsonOptions);
            if (snapshot is null || string.IsNullOrWhiteSpace(snapshot.Id) || !IsSafeId(snapshot.Id))
            {
                return null;
            }

            if (!string.Equals(snapshot.Id.Trim(), fileId, StringComparison.OrdinalIgnoreCase))
            {
                snapshot.Id = fileId;
            }

            return Normalize(snapshot);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _errorLogger($"SnapshotStorage.TryReadFile({Path.GetFileName(filePath)})", ex);
            return null;
        }
    }

    private string? GetSafeSnapshotPath(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || !IsSafeId(id))
        {
            return null;
        }

        return Path.Combine(SnapshotsDirectory, $"{id}.json");
    }

    private static bool IsSafeId(string id)
    {
        if (string.IsNullOrWhiteSpace(id) ||
            id.Contains("..", StringComparison.Ordinal) ||
            id.EndsWith('.') ||
            char.IsWhiteSpace(id[^1]))
        {
            return false;
        }

        var invalidChars = Path.GetInvalidFileNameChars();
        if (id.IndexOfAny(invalidChars) >= 0 ||
            id.Contains(Path.DirectorySeparatorChar) ||
            id.Contains(Path.AltDirectorySeparatorChar))
        {
            return false;
        }

        var dotIndex = id.IndexOf('.');
        var baseName = dotIndex >= 0 ? id[..dotIndex] : id;
        return !ReservedDeviceNames.Contains(baseName.Trim());
    }

    private static WorkspaceSnapshot Normalize(WorkspaceSnapshot source)
    {
        return new WorkspaceSnapshot
        {
            Id = source.Id.Trim(),
            Name = source.Name?.Trim() ?? string.Empty,
            Note = source.Note?.Trim() ?? string.Empty,
            CreatedAt = source.CreatedAt == default ? DateTimeOffset.UtcNow : source.CreatedAt,
            Folders = NormalizePaths(source.Folders, trimTrailingSeparator: true),
            Files = NormalizePaths(source.Files, trimTrailingSeparator: false),
            Urls = NormalizeUrls(source.Urls),
            Apps = NormalizeApps(source.Apps),
            FolderWindows = NormalizeFolderWindows(source.FolderWindows),
            BrowserWindows = NormalizeBrowserWindows(source.BrowserWindows),
            Hotkey = NormalizeHotkey(source.Hotkey)
        };
    }

    private static string? NormalizeHotkey(string? hotkey)
    {
        if (string.IsNullOrWhiteSpace(hotkey))
        {
            return null;
        }

        return HotkeyParser.TryParse(hotkey, out var parsed, out _)
            ? parsed!.CanonicalText
            : null;
    }

    private static List<string> NormalizePaths(IEnumerable<string>? items, bool trimTrailingSeparator)
    {
        if (items is null)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();

        foreach (var raw in items)
        {
            var trimmed = raw?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                continue;
            }

            string normalized;
            try
            {
                normalized = Path.GetFullPath(trimmed);
                if (trimTrailingSeparator)
                {
                    var root = Path.GetPathRoot(normalized);
                    if (!string.Equals(normalized, root, StringComparison.OrdinalIgnoreCase))
                    {
                        normalized = normalized.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    }
                }
            }
            catch
            {
                normalized = trimmed;
            }

            if (seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        return result;
    }

    private static List<string> NormalizeUrls(IEnumerable<string>? items)
    {
        if (items is null)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();

        foreach (var raw in items)
        {
            var trimmed = raw?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                continue;
            }

            if (seen.Add(trimmed))
            {
                result.Add(trimmed);
            }
        }

        return result;
    }

    private static List<AppWindowState> NormalizeApps(IEnumerable<AppWindowState>? items)
    {
        if (items is null)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<AppWindowState>();

        foreach (var item in items)
        {
            if (item is null)
            {
                continue;
            }

            var exe = item.ExecutablePath?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(exe))
            {
                continue;
            }

            try
            {
                exe = Path.GetFullPath(exe);
            }
            catch
            {
                // Geçersiz karakterli yolu olduğu gibi bırak; RestoreService doğrulayacak.
            }

            var processName = string.IsNullOrWhiteSpace(item.ProcessName)
                ? Path.GetFileNameWithoutExtension(exe)
                : item.ProcessName.Trim();
            var title = item.WindowTitle?.Trim() ?? string.Empty;
            var args = item.Arguments?.Trim() ?? string.Empty;
            var key = $"{exe}|{args}|{title}|{item.X}|{item.Y}|{item.Width}|{item.Height}";

            if (seen.Add(key))
            {
                result.Add(new AppWindowState
                {
                    ProcessName = processName,
                    ExecutablePath = exe,
                    Arguments = args,
                    WindowTitle = title,
                    IconPath = string.IsNullOrWhiteSpace(item.IconPath) ? null : item.IconPath.Trim(),
                    X = item.X,
                    Y = item.Y,
                    Width = item.Width,
                    Height = item.Height,
                    WindowState = item.WindowState,
                    ZOrder = item.ZOrder
                });
            }
        }

        return result;
    }

    private static List<FolderWindowState> NormalizeFolderWindows(IEnumerable<FolderWindowState>? items)
    {
        if (items is null)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<FolderWindowState>();

        foreach (var item in items)
        {
            if (item is null)
            {
                continue;
            }

            var rawPath = item.Path?.Trim();
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                continue;
            }

            string normalizedPath;
            try
            {
                normalizedPath = Path.GetFullPath(rawPath);
                var root = Path.GetPathRoot(normalizedPath);
                if (!string.Equals(normalizedPath, root, StringComparison.OrdinalIgnoreCase))
                {
                    normalizedPath = normalizedPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                }
            }
            catch
            {
                normalizedPath = rawPath;
            }

            if (seen.Add(normalizedPath))
            {
                result.Add(new FolderWindowState
                {
                    Path = normalizedPath,
                    X = item.X,
                    Y = item.Y,
                    Width = item.Width,
                    Height = item.Height,
                    WindowState = item.WindowState,
                    ZOrder = item.ZOrder
                });
            }
        }

        return result;
    }

    private static List<BrowserWindowState> NormalizeBrowserWindows(IEnumerable<BrowserWindowState>? items)
    {
        if (items is null)
        {
            return [];
        }

        var result = new List<BrowserWindowState>();
        foreach (var item in items)
        {
            if (item is null)
            {
                continue;
            }

            var exe = item.ExecutablePath?.Trim() ?? string.Empty;
            var proc = item.ProcessName?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(exe) && string.IsNullOrWhiteSpace(proc))
            {
                continue;
            }

            result.Add(new BrowserWindowState
            {
                ProcessName = proc,
                ExecutablePath = exe,
                X = item.X,
                Y = item.Y,
                Width = item.Width,
                Height = item.Height,
                WindowState = item.WindowState,
                ZOrder = item.ZOrder
            });
        }

        return result;
    }
}
