using NotchIsland.Core.Models;

namespace NotchIsland.Core.Services;

/// <summary>
/// Parses and formats Win32 global hotkey strings (e.g. "Ctrl+Alt+N").
/// </summary>
public static class HotkeyParser
{
    private static readonly Dictionary<string, uint> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SPACE"] = 0x20,
        ["ENTER"] = 0x0D,
        ["RETURN"] = 0x0D,
        ["TAB"] = 0x09,
        ["ESC"] = 0x1B,
        ["ESCAPE"] = 0x1B,
        ["BACK"] = 0x08,
        ["BACKSPACE"] = 0x08,
        ["DELETE"] = 0x2E,
        ["DEL"] = 0x2E,
        ["INSERT"] = 0x2D,
        ["INS"] = 0x2D,
        ["HOME"] = 0x24,
        ["END"] = 0x23,
        ["PAGEUP"] = 0x21,
        ["PGUP"] = 0x21,
        ["PAGEDOWN"] = 0x22,
        ["PGDN"] = 0x22,
        ["UP"] = 0x26,
        ["DOWN"] = 0x28,
        ["LEFT"] = 0x25,
        ["RIGHT"] = 0x27,
        ["PRINTSCREEN"] = 0x2C,
        ["PRTSC"] = 0x2C,
        ["PAUSE"] = 0x13,
        ["PLUS"] = 0xBB,
        ["MINUS"] = 0xBD,
        ["COMMA"] = 0xBC,
        ["PERIOD"] = 0xBE,
        ["SLASH"] = 0xBF,
        ["BACKSLASH"] = 0xDC,
        ["TILDE"] = 0xC0,
        ["GRAVE"] = 0xC0
    };

    private static readonly Dictionary<uint, string> KeyDisplayNames = new()
    {
        [0x20] = "Space",
        [0x0D] = "Enter",
        [0x09] = "Tab",
        [0x1B] = "Esc",
        [0x08] = "Backspace",
        [0x2E] = "Delete",
        [0x2D] = "Insert",
        [0x24] = "Home",
        [0x23] = "End",
        [0x21] = "PageUp",
        [0x22] = "PageDown",
        [0x26] = "Up",
        [0x28] = "Down",
        [0x25] = "Left",
        [0x27] = "Right",
        [0x2C] = "PrintScreen",
        [0x13] = "Pause",
        [0xBB] = "Plus",
        [0xBD] = "Minus",
        [0xBC] = "Comma",
        [0xBE] = "Period",
        [0xBF] = "Slash",
        [0xDC] = "Backslash",
        [0xC0] = "Grave"
    };

    public static bool TryParse(
        HotkeyAction action,
        string? shortcutText,
        out HotkeyBinding? binding,
        out string error)
    {
        binding = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(shortcutText))
        {
            error = "Shortcut cannot be empty.";
            return false;
        }

        var parts = shortcutText.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            error = "Shortcut cannot be empty.";
            return false;
        }

        var modifiers = HotkeyModifiers.None;
        uint? keyCode = null;

        foreach (var rawPart in parts)
        {
            var token = rawPart.Trim();
            if (TryParseModifier(token, out var mod))
            {
                modifiers |= mod;
                continue;
            }

            if (keyCode.HasValue)
            {
                error = "Shortcut can contain only one primary key.";
                return false;
            }

            if (!TryParseVirtualKey(token, out var parsedVk))
            {
                error = $"Unrecognized key '{token}'.";
                return false;
            }

            keyCode = parsedVk;
        }

        if (!keyCode.HasValue)
        {
            error = "Shortcut must include a non-modifier key.";
            return false;
        }

        if (modifiers == HotkeyModifiers.None)
        {
            error = "Global shortcuts require at least one modifier (Ctrl, Alt, Shift, or Win).";
            return false;
        }

        var normalized = Format(modifiers, keyCode.Value);
        binding = new HotkeyBinding(action, modifiers | HotkeyModifiers.NoRepeat, keyCode.Value, normalized);
        return true;
    }

    public static string Format(HotkeyModifiers modifiers, uint virtualKey)
    {
        var tokens = new List<string>(5);
        if (modifiers.HasFlag(HotkeyModifiers.Control)) tokens.Add("Ctrl");
        if (modifiers.HasFlag(HotkeyModifiers.Alt)) tokens.Add("Alt");
        if (modifiers.HasFlag(HotkeyModifiers.Shift)) tokens.Add("Shift");
        if (modifiers.HasFlag(HotkeyModifiers.Win)) tokens.Add("Win");
        tokens.Add(FormatVirtualKey(virtualKey));
        return string.Join('+', tokens);
    }

    public static bool IsModifierVirtualKey(uint vk) => vk is
        0x10 or 0xA0 or 0xA1 or // Shift
        0x11 or 0xA2 or 0xA3 or // Ctrl
        0x12 or 0xA4 or 0xA5 or // Alt
        0x5B or 0x5C;           // Win

    private static bool TryParseModifier(string token, out HotkeyModifiers modifier)
    {
        modifier = token.ToUpperInvariant() switch
        {
            "CTRL" or "CONTROL" => HotkeyModifiers.Control,
            "ALT" or "MENU" => HotkeyModifiers.Alt,
            "SHIFT" => HotkeyModifiers.Shift,
            "WIN" or "WINDOWS" or "SUPER" => HotkeyModifiers.Win,
            _ => HotkeyModifiers.None
        };
        return modifier != HotkeyModifiers.None;
    }

    private static bool TryParseVirtualKey(string token, out uint vk)
    {
        if (token.Length == 1)
        {
            var ch = char.ToUpperInvariant(token[0]);
            if (ch is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                vk = ch;
                return true;
            }
        }

        if (token.StartsWith('F') || token.StartsWith('f'))
        {
            if (int.TryParse(token.AsSpan(1), out var fn) && fn is >= 1 and <= 24)
            {
                vk = (uint)(0x70 + fn - 1);
                return true;
            }
        }

        if (NamedKeys.TryGetValue(token, out vk))
        {
            return true;
        }

        vk = 0;
        return false;
    }

    private static string FormatVirtualKey(uint vk)
    {
        if (vk is >= 'A' and <= 'Z' or >= '0' and <= '9')
        {
            return ((char)vk).ToString();
        }

        if (vk is >= 0x70 and <= 0x87)
        {
            return $"F{vk - 0x70 + 1}";
        }

        if (KeyDisplayNames.TryGetValue(vk, out var name))
        {
            return name;
        }

        return $"0x{vk:X2}";
    }
}
