using System.Globalization;

namespace RbiDictate.Core.Settings;

/// <summary>
/// A push-to-talk key combination parsed from text like "Ctrl+Win" or "Ctrl+Alt+Space".
/// Each part is a set of Windows virtual-key codes, any one of which satisfies it
/// (so "Ctrl" accepts left or right Ctrl).
/// </summary>
public sealed class HotkeyChord
{
    public const int VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1, VK_LCONTROL = 0xA2, VK_RCONTROL = 0xA3;
    public const int VK_LMENU = 0xA4, VK_RMENU = 0xA5, VK_LWIN = 0x5B, VK_RWIN = 0x5C;

    public sealed record Part(string Name, IReadOnlySet<int> Keys, bool IsModifier);

    public IReadOnlyList<Part> Parts { get; }

    public string Text { get; }

    public bool UsesWinKey => Parts.Any(p => p.Keys.Contains(VK_LWIN) || p.Keys.Contains(VK_RWIN));

    private HotkeyChord(IReadOnlyList<Part> parts, string text)
    {
        Parts = parts;
        Text = text;
    }

    /// <summary>True if <paramref name="vk"/> belongs to any part of the chord.</summary>
    public bool Contains(int vk) => Parts.Any(p => p.Keys.Contains(vk));

    /// <summary>True if <paramref name="vk"/> is the chord's non-modifier key (which should be swallowed so it isn't typed).</summary>
    public bool IsTriggerKey(int vk) => Parts.Any(p => !p.IsModifier && p.Keys.Contains(vk));

    /// <summary>True when every part has at least one of its keys down.</summary>
    public bool IsSatisfiedBy(IReadOnlySet<int> keysDown) => Parts.All(p => p.Keys.Any(keysDown.Contains));

    public static HotkeyChord Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new FormatException("Hotkey is empty.");
        }

        var parts = new List<Part>();
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            parts.Add(ParsePart(raw));
        }

        if (parts.Count(p => !p.IsModifier) > 1)
        {
            throw new FormatException($"Hotkey '{text}' has more than one non-modifier key. Use modifiers plus at most one key, e.g. Ctrl+Alt+Space.");
        }

        if (parts.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != parts.Count)
        {
            throw new FormatException($"Hotkey '{text}' repeats a key.");
        }

        return new HotkeyChord(parts, string.Join("+", parts.Select(p => p.Name)));
    }

    private static Part ParsePart(string token)
    {
        var t = token.ToLowerInvariant();
        static Part Mod(string name, params int[] keys) => new(name, keys.ToHashSet(), true);
        static Part Key(string name, int key) => new(name, new HashSet<int> { key }, false);

        switch (t)
        {
            case "ctrl" or "control": return Mod("Ctrl", VK_LCONTROL, VK_RCONTROL);
            case "lctrl" or "leftctrl": return Mod("LCtrl", VK_LCONTROL);
            case "rctrl" or "rightctrl": return Mod("RCtrl", VK_RCONTROL);
            case "alt": return Mod("Alt", VK_LMENU, VK_RMENU);
            case "lalt" or "leftalt": return Mod("LAlt", VK_LMENU);
            case "ralt" or "rightalt" or "altgr": return Mod("RAlt", VK_RMENU);
            case "shift": return Mod("Shift", VK_LSHIFT, VK_RSHIFT);
            case "lshift" or "leftshift": return Mod("LShift", VK_LSHIFT);
            case "rshift" or "rightshift": return Mod("RShift", VK_RSHIFT);
            case "win" or "windows": return Mod("Win", VK_LWIN, VK_RWIN);
            case "lwin": return Mod("LWin", VK_LWIN);
            case "rwin": return Mod("RWin", VK_RWIN);
            case "space": return Key("Space", 0x20);
            case "capslock": return Key("CapsLock", 0x14);
            case "scrolllock": return Key("ScrollLock", 0x91);
            case "pause": return Key("Pause", 0x13);
            case "insert" or "ins": return Key("Insert", 0x2D);
            case "home": return Key("Home", 0x24);
            case "end": return Key("End", 0x23);
            case "pageup": return Key("PageUp", 0x21);
            case "pagedown": return Key("PageDown", 0x22);
            case "menu" or "apps": return Key("Menu", 0x5D);
            case "`" or "backtick" or "grave": return Key("Backtick", 0xC0);
        }

        if (t.Length >= 2 && t[0] == 'f' && int.TryParse(t[1..], out var f) && f is >= 1 and <= 24)
        {
            return Key($"F{f}", 0x70 + f - 1);
        }

        if (t.Length == 1 && char.IsAsciiLetterOrDigit(t[0]))
        {
            return Key(t.ToUpperInvariant(), char.ToUpperInvariant(t[0]));
        }

        if (t.StartsWith("vk", StringComparison.Ordinal) &&
            int.TryParse(t[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var vk) && vk is > 0 and < 0xFF)
        {
            return Key($"VK{vk:X2}", vk);
        }

        throw new FormatException($"Unknown key '{token}' in hotkey.");
    }

    public override string ToString() => Text;
}
