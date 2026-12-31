namespace DeskFreeze.Services;

public sealed record ParsedHotkey(uint Modifiers, Keys Key, string CanonicalText);

public static class HotkeyParser
{
    private static readonly HashSet<Keys> DisallowedKeys =
    [
        Keys.None,
        Keys.ControlKey, Keys.LControlKey, Keys.RControlKey,
        Keys.ShiftKey, Keys.LShiftKey, Keys.RShiftKey,
        Keys.Menu, Keys.LMenu, Keys.RMenu,
        Keys.LWin, Keys.RWin,
        Keys.Escape, Keys.Enter, Keys.Return, Keys.Tab, Keys.Back, Keys.Space,
        Keys.CapsLock, Keys.NumLock, Keys.Scroll
    ];

    public const string ShiftReservedMessage =
        "Shift tuşu, diğer pencereleri kapatarak temiz geçiş yapmak için ayrılmıştır.";

    public static bool TryParse(string? text, out ParsedHotkey? result, out string error, bool allowShift = true)
    {
        result = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "Kısayol boş olamaz.";
            return false;
        }

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            error = "En az bir değiştirici tuş (Ctrl veya Alt) ve bir ana tuş seçmelisiniz.";
            return false;
        }

        uint modifiers = 0;
        var key = Keys.None;

        foreach (var rawPart in parts)
        {
            var token = rawPart.Trim();
            if (token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= NativeWindowInterop.MOD_CONTROL;
                continue;
            }

            if (token.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= NativeWindowInterop.MOD_ALT;
                continue;
            }

            if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= NativeWindowInterop.MOD_SHIFT;
                continue;
            }

            if (key != Keys.None)
            {
                error = "Yalnızca tek bir ana tuş seçilebilir.";
                return false;
            }

            if (!TryParseMainKey(token, out key))
            {
                error = $"Geçersiz tuş: '{token}'.";
                return false;
            }
        }

        return TryBuild(modifiers, key, out result, out error, allowShift);
    }

    public static bool TryBuild(uint modifiers, Keys key, out ParsedHotkey? result, out string error, bool allowShift = true)
    {
        result = null;
        error = string.Empty;

        // Sadece Ctrl/Alt/Shift bitlerini tut
        var cleanModifiers = modifiers & (NativeWindowInterop.MOD_CONTROL |
                                          NativeWindowInterop.MOD_ALT |
                                          NativeWindowInterop.MOD_SHIFT);

        if (DisallowedKeys.Contains(key))
        {
            error = "Bu tuş kısayol olarak atanamaz. Harf, rakam veya F1-F12 seçin.";
            return false;
        }

        var hasCtrlOrAlt = (cleanModifiers & (NativeWindowInterop.MOD_CONTROL | NativeWindowInterop.MOD_ALT)) != 0;
        var hasShift = (cleanModifiers & NativeWindowInterop.MOD_SHIFT) != 0;
        var isFunctionKey = key is >= Keys.F1 and <= Keys.F24;

        if (!allowShift && hasShift)
        {
            error = ShiftReservedMessage;
            return false;
        }

        if (!hasCtrlOrAlt && !(hasShift && isFunctionKey))
        {
            error = allowShift
                ? "Normal yazımı bozmamak için Ctrl veya Alt (ya da Shift+F1..F12) kullanmalısınız."
                : "Normal yazımı bozmamak için Ctrl veya Alt kullanmalısınız.";
            return false;
        }

        var formatted = Format(cleanModifiers, key);
        result = new ParsedHotkey(cleanModifiers, key, formatted);
        return true;
    }

    public static bool TryGetSwitchVariant(string? baseHotkey, out ParsedHotkey? switchHotkey)
    {
        switchHotkey = null;
        if (!TryParse(baseHotkey, out var parsed, out _, allowShift: true) || parsed is null)
        {
            return false;
        }

        return TryGetSwitchVariant(parsed, out switchHotkey);
    }

    public static bool TryGetSwitchVariant(ParsedHotkey baseHotkey, out ParsedHotkey? switchHotkey)
    {
        ArgumentNullException.ThrowIfNull(baseHotkey);
        switchHotkey = null;

        if ((baseHotkey.Modifiers & NativeWindowInterop.MOD_SHIFT) != 0)
        {
            return false;
        }

        var switchMods = baseHotkey.Modifiers | NativeWindowInterop.MOD_SHIFT;
        switchHotkey = new ParsedHotkey(switchMods, baseHotkey.Key, Format(switchMods, baseHotkey.Key));
        return true;
    }

    public static string? CheckConflict(
        string candidateHotkey,
        bool isSnapshotHotkey,
        string? quickFreezeHotkey,
        IEnumerable<(string Id, string Name, string? Hotkey)> existingSnapshots,
        string? ignoreSnapshotId = null,
        bool ignoreQuickFreeze = false)
    {
        if (!TryParse(candidateHotkey, out var candidateParsed, out var parseError, allowShift: !isSnapshotHotkey) ||
            candidateParsed is null)
        {
            return parseError;
        }

        ParsedHotkey? candidateSwitch = null;
        if (isSnapshotHotkey)
        {
            TryGetSwitchVariant(candidateParsed, out candidateSwitch);
        }

        if (!ignoreQuickFreeze &&
            TryParse(quickFreezeHotkey, out var quickParsed, out _, allowShift: true) &&
            quickParsed is not null)
        {
            if (string.Equals(quickParsed.CanonicalText, candidateParsed.CanonicalText, StringComparison.OrdinalIgnoreCase))
            {
                return $"'{candidateParsed.CanonicalText}' zaten Hızlı Dondur kısayolu olarak atanmış.";
            }

            if (candidateSwitch is not null &&
                string.Equals(quickParsed.CanonicalText, candidateSwitch.CanonicalText, StringComparison.OrdinalIgnoreCase))
            {
                return $"'{candidateParsed.CanonicalText}' için ayrılan temiz geçiş kısayolu ({candidateSwitch.CanonicalText}) Hızlı Dondur kısayolu ile çakışıyor.";
            }
        }

        foreach (var (id, name, hotkey) in existingSnapshots)
        {
            if (!string.IsNullOrEmpty(ignoreSnapshotId) &&
                string.Equals(id, ignoreSnapshotId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(hotkey) ||
                !TryParse(hotkey, out var existingParsed, out _, allowShift: true) ||
                existingParsed is null)
            {
                continue;
            }

            if (string.Equals(existingParsed.CanonicalText, candidateParsed.CanonicalText, StringComparison.OrdinalIgnoreCase))
            {
                return $"'{candidateParsed.CanonicalText}' zaten '{name}' snapshot'ında kullanılıyor.";
            }

            if (candidateSwitch is not null &&
                string.Equals(existingParsed.CanonicalText, candidateSwitch.CanonicalText, StringComparison.OrdinalIgnoreCase))
            {
                return $"'{candidateParsed.CanonicalText}' için ayrılan temiz geçiş kısayolu ({candidateSwitch.CanonicalText}) zaten '{name}' snapshot'ında kullanılıyor.";
            }

            if (TryGetSwitchVariant(existingParsed, out var existingSwitch) && existingSwitch is not null)
            {
                if (string.Equals(existingSwitch.CanonicalText, candidateParsed.CanonicalText, StringComparison.OrdinalIgnoreCase))
                {
                    return $"'{candidateParsed.CanonicalText}' zaten '{name}' snapshot'ının temiz geçiş kısayolu olarak ayrılmış.";
                }

                if (candidateSwitch is not null &&
                    string.Equals(existingSwitch.CanonicalText, candidateSwitch.CanonicalText, StringComparison.OrdinalIgnoreCase))
                {
                    return $"'{candidateSwitch.CanonicalText}' zaten '{name}' snapshot'ının temiz geçiş kısayolu olarak ayrılmış.";
                }
            }
        }

        return null;
    }

    public static string Format(uint modifiers, Keys key)
    {
        var tokens = new List<string>(4);
        if ((modifiers & NativeWindowInterop.MOD_CONTROL) != 0)
        {
            tokens.Add("Ctrl");
        }
        if ((modifiers & NativeWindowInterop.MOD_ALT) != 0)
        {
            tokens.Add("Alt");
        }
        if ((modifiers & NativeWindowInterop.MOD_SHIFT) != 0)
        {
            tokens.Add("Shift");
        }

        tokens.Add(FormatKeyName(key));
        return string.Join("+", tokens);
    }

    private static bool TryParseMainKey(string token, out Keys key)
    {
        if (token.Length == 1 && char.IsDigit(token[0]))
        {
            key = Keys.D0 + (token[0] - '0');
            return true;
        }

        if (token.Length == 1 && char.IsLetter(token[0]))
        {
            return Enum.TryParse(token.ToUpperInvariant(), ignoreCase: true, out key);
        }

        return Enum.TryParse(token, ignoreCase: true, out key) && key != Keys.None;
    }

    private static string FormatKeyName(Keys key)
    {
        if (key is >= Keys.D0 and <= Keys.D9)
        {
            return ((char)('0' + (key - Keys.D0))).ToString();
        }

        return key.ToString();
    }
}
