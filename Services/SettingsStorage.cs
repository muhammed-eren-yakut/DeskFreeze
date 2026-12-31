using System.Text;
using System.Text.Json;
using DeskFreeze.Models;

namespace DeskFreeze.Services;

public sealed class SettingsStorage
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly Action<string, Exception> _errorLogger;

    public string SettingsPath { get; }

    public SettingsStorage(
        string? settingsPath = null,
        Action<string, Exception>? errorLogger = null)
    {
        _errorLogger = errorLogger ?? Program.LogError;
        SettingsPath = string.IsNullOrWhiteSpace(settingsPath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "DeskFreeze",
                "settings.json")
            : settingsPath;
    }

    public AppSettings Load()
    {
        if (!File.Exists(SettingsPath))
        {
            return new AppSettings();
        }

        try
        {
            var json = File.ReadAllText(SettingsPath, Utf8NoBom);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (settings is null)
            {
                return new AppSettings();
            }

            if (string.IsNullOrWhiteSpace(settings.QuickFreezeHotkey) ||
                !HotkeyParser.TryParse(settings.QuickFreezeHotkey, out var parsed, out _))
            {
                settings.QuickFreezeHotkey = AppSettings.DefaultQuickFreezeHotkey;
            }
            else
            {
                settings.QuickFreezeHotkey = parsed!.CanonicalText;
            }

            settings.Theme = string.Equals(settings.Theme, AppSettings.ThemeLight, StringComparison.OrdinalIgnoreCase)
                ? AppSettings.ThemeLight
                : AppSettings.ThemeDark;

            return settings;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _errorLogger("SettingsStorage.Load", ex);
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var dir = Path.GetDirectoryName(SettingsPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tempPath = $"{SettingsPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(tempPath, json, Utf8NoBom);

            if (File.Exists(SettingsPath))
            {
                File.Replace(tempPath, SettingsPath, destinationBackupFileName: null);
            }
            else
            {
                File.Move(tempPath, SettingsPath);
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
                    // Yoksay.
                }
            }
        }
    }
}
