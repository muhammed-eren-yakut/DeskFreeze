using System.Windows.Forms;
using DeskFreeze.Services;
using Xunit;

namespace DeskFreeze.Tests;

public sealed class HotkeyParserTests
{
    [Theory]
    [InlineData("Ctrl+Alt+Shift+D", "Ctrl+Alt+Shift+D", Keys.D)]
    [InlineData("ctrl + alt + 1", "Ctrl+Alt+1", Keys.D1)]
    [InlineData("ALT+SHIFT+F9", "Alt+Shift+F9", Keys.F9)]
    [InlineData("Shift+F5", "Shift+F5", Keys.F5)]
    public void TryParse_ValidHotkeys_ReturnsCanonicalFormat(string input, string expectedCanonical, Keys expectedKey)
    {
        var ok = HotkeyParser.TryParse(input, out var parsed, out var error);

        Assert.True(ok, error);
        Assert.NotNull(parsed);
        Assert.Equal(expectedCanonical, parsed.CanonicalText);
        Assert.Equal(expectedKey, parsed.Key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("A")]
    [InlineData("1")]
    [InlineData("Shift+A")]
    [InlineData("Shift+1")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Escape")]
    [InlineData("Ctrl+Space")]
    [InlineData("Ctrl+Enter")]
    [InlineData("Ctrl+A+B")]
    public void TryParse_InvalidOrUnsafeHotkeys_AreRejected(string input)
    {
        var ok = HotkeyParser.TryParse(input, out var parsed, out var error);

        Assert.False(ok);
        Assert.Null(parsed);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void SettingsStorage_RoundTripsCustomHotkey_AndFallsBackOnCorruptJson()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"DeskFreezeSettings_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var path = Path.Combine(tempDir, "settings.json");
            var storage = new SettingsStorage(path, errorLogger: (_, _) => { });

            Assert.Equal("Ctrl+Alt+Shift+D", storage.Load().QuickFreezeHotkey);

            storage.Save(new Models.AppSettings { QuickFreezeHotkey = "Ctrl+Alt+F9" });
            Assert.Equal("Ctrl+Alt+F9", storage.Load().QuickFreezeHotkey);

            File.WriteAllText(path, "{ broken json");
            Assert.Equal("Ctrl+Alt+Shift+D", storage.Load().QuickFreezeHotkey);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void SettingsStorage_LoadsLegacyJson_WithDefaultNewSettings_AndPersistsAllFields()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"DeskFreezeSettingsLegacy_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var path = Path.Combine(tempDir, "settings.json");
            File.WriteAllText(path, """{ "QuickFreezeHotkey": "Ctrl+Alt+F8" }""");

            var storage = new SettingsStorage(path, errorLogger: (_, _) => { });
            var legacy = storage.Load();

            Assert.Equal("Ctrl+Alt+F8", legacy.QuickFreezeHotkey);
            Assert.False(legacy.StartWithWindows);
            Assert.False(legacy.StartMinimizedToTray);
            Assert.True(legacy.ShowNotifications);
            Assert.True(legacy.MinimizeToTrayOnClose);

            legacy.StartWithWindows = true;
            legacy.StartMinimizedToTray = true;
            legacy.ShowNotifications = false;
            legacy.MinimizeToTrayOnClose = false;
            storage.Save(legacy);

            var reloaded = storage.Load();
            Assert.True(reloaded.StartWithWindows);
            Assert.True(reloaded.StartMinimizedToTray);
            Assert.False(reloaded.ShowNotifications);
            Assert.False(reloaded.MinimizeToTrayOnClose);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("Ctrl+Alt+Shift+1")]
    [InlineData("Ctrl+Shift+2")]
    [InlineData("Alt+Shift+F1")]
    [InlineData("Shift+F5")]
    public void TryParse_SnapshotHotkey_RejectsShift_WithClearMessage(string input)
    {
        var ok = HotkeyParser.TryParse(input, out var parsed, out var error, allowShift: false);

        Assert.False(ok);
        Assert.Null(parsed);
        Assert.Equal(HotkeyParser.ShiftReservedMessage, error);
    }

    [Theory]
    [InlineData("Ctrl+Alt+1", "Ctrl+Alt+1", "Ctrl+Alt+Shift+1")]
    [InlineData("Ctrl+2", "Ctrl+2", "Ctrl+Shift+2")]
    [InlineData("Alt+F1", "Alt+F1", "Alt+Shift+F1")]
    public void TryGetSwitchVariant_AddsShiftToBaseHotkey(string input, string expectedBase, string expectedSwitch)
    {
        var ok = HotkeyParser.TryParse(input, out var parsed, out var error, allowShift: false);

        Assert.True(ok, error);
        Assert.NotNull(parsed);
        Assert.Equal(expectedBase, parsed!.CanonicalText);

        var hasSwitch = HotkeyParser.TryGetSwitchVariant(parsed, out var switchParsed);
        Assert.True(hasSwitch);
        Assert.NotNull(switchParsed);
        Assert.Equal(expectedSwitch, switchParsed!.CanonicalText);
    }

    [Fact]
    public void TryGetSwitchVariant_LegacyShiftHotkey_ReturnsFalseAndStillParsesWithAllowShift()
    {
        var ok = HotkeyParser.TryParse("Ctrl+Alt+Shift+1", out var parsed, out var error, allowShift: true);
        Assert.True(ok, error);
        Assert.NotNull(parsed);

        var hasSwitch = HotkeyParser.TryGetSwitchVariant(parsed!, out var switchParsed);
        Assert.False(hasSwitch);
        Assert.Null(switchParsed);
    }

    [Fact]
    public void CheckConflict_DetectsBothBaseAndShiftSwitchCollisions()
    {
        var existing = new (string Id, string Name, string? Hotkey)[]
        {
            ("s1", "Kodlama", "Ctrl+Alt+1"),
            ("s2", "EskiDüzen", "Ctrl+Alt+Shift+5")
        };

        // Snapshot'ın Shift+ karşılığı Hızlı Dondur (Ctrl+Alt+Shift+D) ile çakışmalı
        var quickFreezeShiftCollision = HotkeyParser.CheckConflict(
            "Ctrl+Alt+D",
            isSnapshotHotkey: true,
            quickFreezeHotkey: "Ctrl+Alt+Shift+D",
            existingSnapshots: existing);
        Assert.NotNull(quickFreezeShiftCollision);
        Assert.Contains("Ctrl+Alt+Shift+D", quickFreezeShiftCollision);

        // Yeni snapshot kısayolunun Shift+ karşılığı eski Shift'li snapshot ile çakışmalı
        var legacyCollision = HotkeyParser.CheckConflict(
            "Ctrl+Alt+5",
            isSnapshotHotkey: true,
            quickFreezeHotkey: "Ctrl+Alt+Shift+D",
            existingSnapshots: existing);
        Assert.NotNull(legacyCollision);
        Assert.Contains("EskiDüzen", legacyCollision);

        // Hızlı Dondur kısayolu mevcut snapshot'ın ayrılmış Shift+ geçiş kısayolu ile çakışmalı
        var quickVsSnapshotSwitch = HotkeyParser.CheckConflict(
            "Ctrl+Alt+Shift+1",
            isSnapshotHotkey: false,
            quickFreezeHotkey: "Ctrl+Alt+Shift+D",
            existingSnapshots: existing,
            ignoreQuickFreeze: true);
        Assert.NotNull(quickVsSnapshotSwitch);
        Assert.Contains("Kodlama", quickVsSnapshotSwitch);

        // Çakışmayan yeni kısayol temiz geçmeli
        var clean = HotkeyParser.CheckConflict(
            "Ctrl+Alt+2",
            isSnapshotHotkey: true,
            quickFreezeHotkey: "Ctrl+Alt+Shift+D",
            existingSnapshots: existing);
        Assert.Null(clean);

        // Kendi snapshot'ını düzenlerken kendi kısayolu çakışma sayılmamalı
        var selfEdit = HotkeyParser.CheckConflict(
            "Ctrl+Alt+1",
            isSnapshotHotkey: true,
            quickFreezeHotkey: "Ctrl+Alt+Shift+D",
            existingSnapshots: existing,
            ignoreSnapshotId: "s1");
        Assert.Null(selfEdit);
    }

    [Fact]
    public void SnapshotStorage_LoadsLegacyShiftHotkey_WithoutCrashing()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"DeskFreezeLegacyHotkey_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var legacyPath = Path.Combine(tempDir, "legacy_shift.json");
            File.WriteAllText(legacyPath, """{"Id":"legacy_shift","Name":"Eski Shift","Hotkey":"Ctrl+Alt+Shift+3"}""");

            var storage = new SnapshotStorage(tempDir, errorLogger: (_, _) => { });
            var loaded = storage.Load("legacy_shift");

            Assert.NotNull(loaded);
            Assert.Equal("Ctrl+Alt+Shift+3", loaded!.Hotkey);
            Assert.True(HotkeyParser.TryParse(loaded.Hotkey, out var parsed, out _, allowShift: true));
            Assert.Equal("Ctrl+Alt+Shift+3", parsed!.CanonicalText);
            Assert.False(HotkeyParser.TryGetSwitchVariant(parsed, out _));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
