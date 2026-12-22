using System.Runtime.InteropServices;
using System.Text;

namespace GrammarChat;

/// <summary>What a shortcut does.</summary>
public enum HotkeyAction { Check, Reply, Pick1, Pick2, Pick3, Pick4, Pick5, Voice }

/// <summary>
/// One keyboard shortcut: a key (its Windows key code; 0 means off) and the Ctrl, Shift and Alt that go with it.
/// The modifiers must match exactly, so Ctrl+G and Ctrl+Shift+G can do different things.
/// </summary>
public sealed class Hotkey
{
    public int Key { get; set; }
    public bool Ctrl { get; set; }
    public bool Shift { get; set; }
    public bool Alt { get; set; }

    public Hotkey()
    {
    }

    public Hotkey(int key, bool ctrl = false, bool shift = false, bool alt = false)
    {
        Key = key;
        Ctrl = ctrl;
        Shift = shift;
        Alt = alt;
    }

    public bool IsOff() => Key == 0;

    public Hotkey Copy() => new(Key, Ctrl, Shift, Alt);

    public bool SameAs(Hotkey other) =>
        !IsOff() && Key == other.Key && Ctrl == other.Ctrl && Shift == other.Shift && Alt == other.Alt;

    /// <summary>True while exactly this combination is held.</summary>
    public bool Matches(Func<int, bool> keyDown) =>
        !IsOff() && keyDown(Key) && keyDown(Hotkeys.ControlKey) == Ctrl && keyDown(Hotkeys.ShiftKey) == Shift && keyDown(Hotkeys.AltKey) == Alt;

    /// <summary>"Ctrl+Shift+G", or "Off".</summary>
    public string Describe() =>
        IsOff() ? "Off" : $"{(Ctrl ? "Ctrl+" : "")}{(Shift ? "Shift+" : "")}{(Alt ? "Alt+" : "")}{Hotkeys.KeyName(Key)}";
}

/// <summary>Every shortcut you can change. Each is its own setting, so saved settings load cleanly.</summary>
public sealed class HotkeySettings
{
    public Hotkey Check { get; set; } = Hotkeys.Default(HotkeyAction.Check);
    public Hotkey Reply { get; set; } = Hotkeys.Default(HotkeyAction.Reply);
    public Hotkey Pick1 { get; set; } = Hotkeys.Default(HotkeyAction.Pick1);
    public Hotkey Pick2 { get; set; } = Hotkeys.Default(HotkeyAction.Pick2);
    public Hotkey Pick3 { get; set; } = Hotkeys.Default(HotkeyAction.Pick3);
    public Hotkey Pick4 { get; set; } = Hotkeys.Default(HotkeyAction.Pick4);
    public Hotkey Pick5 { get; set; } = Hotkeys.Default(HotkeyAction.Pick5);
    public Hotkey Voice { get; set; } = Hotkeys.Default(HotkeyAction.Voice);

    public Hotkey Get(HotkeyAction action) => action switch
    {
        HotkeyAction.Check => Check ?? new Hotkey(),
        HotkeyAction.Reply => Reply ?? new Hotkey(),
        HotkeyAction.Pick1 => Pick1 ?? new Hotkey(),
        HotkeyAction.Pick2 => Pick2 ?? new Hotkey(),
        HotkeyAction.Pick3 => Pick3 ?? new Hotkey(),
        HotkeyAction.Pick4 => Pick4 ?? new Hotkey(),
        HotkeyAction.Pick5 => Pick5 ?? new Hotkey(),
        _ => Voice ?? new Hotkey(),
    };

    public void Set(HotkeyAction action, Hotkey key)
    {
        key = key.Copy();
        switch (action)
        {
            case HotkeyAction.Check: Check = key; break;
            case HotkeyAction.Reply: Reply = key; break;
            case HotkeyAction.Pick1: Pick1 = key; break;
            case HotkeyAction.Pick2: Pick2 = key; break;
            case HotkeyAction.Pick3: Pick3 = key; break;
            case HotkeyAction.Pick4: Pick4 = key; break;
            case HotkeyAction.Pick5: Pick5 = key; break;
            default: Voice = key; break;
        }
    }

    /// <summary>The shortcut for suggestion number index + 1.</summary>
    public Hotkey Pick(int index) => Get(HotkeyAction.Pick1 + Math.Clamp(index, 0, 4));
}

/// <summary>Defaults, names, and the rules for which shortcuts are allowed. Pure logic apart from reading key names.</summary>
public static class Hotkeys
{
    public const int ShiftKey = 0x10;
    public const int ControlKey = 0x11;
    public const int AltKey = 0x12;
    public const int EscapeKey = 0x1B;

    public static readonly HotkeyAction[] All = Enum.GetValues<HotkeyAction>();

    public static Hotkey Default(HotkeyAction action) => action switch
    {
        HotkeyAction.Check => new Hotkey(0x47, ctrl: true), // Ctrl+G
        HotkeyAction.Reply => new Hotkey(0x52, ctrl: true), // Ctrl+R
        HotkeyAction.Voice => new Hotkey(0x56, alt: true), // Alt+V, held while you speak
        _ => new Hotkey(0x31 + (action - HotkeyAction.Pick1), ctrl: true), // Ctrl+1 to Ctrl+5
    };

    public static string Name(HotkeyAction action) => action switch
    {
        HotkeyAction.Check => "Check grammar",
        HotkeyAction.Reply => "Draft a reply",
        HotkeyAction.Voice => "Voice typing (hold)",
        _ => $"Use suggestion {action - HotkeyAction.Pick1 + 1}",
    };

    /// <summary>Keys that type text: letters, numbers, symbols, Space and the number pad.</summary>
    public static bool IsTypingKey(int key) =>
        key is 0x20 or (>= 0x30 and <= 0x39) or (>= 0x41 and <= 0x5A) or (>= 0x60 and <= 0x6F)
            or (>= 0xBA and <= 0xC0) or (>= 0xDB and <= 0xDF) or 0xE2;

    /// <summary>Keys for moving around and editing text. Never allowed, so typing always works as normal.</summary>
    public static bool IsEditingKey(int key) => key is 0x08 or 0x09 or 0x0D or (>= 0x21 and <= 0x28) or 0x2D or 0x2E;

    /// <summary>Keys a shortcut can be made of: not mouse buttons, modifiers, lock keys, Windows keys or typing-language keys.</summary>
    public static bool CanCapture(int key) =>
        key is >= 0x08 and <= 0xFE
        && key is not (ShiftKey or ControlKey or AltKey) and not (>= 0xA0 and <= 0xA5)
        && key is not (0x14 or 0x90 or 0x91) // Caps, Num and Scroll Lock
        && key is not (0x5B or 0x5C) // Windows keys
        && key is not ((>= 0x15 and <= 0x1A) or (>= 0x1C and <= 0x1F) or 0xE5 or 0xE7); // Typing-language (IME) keys and typed characters

    /// <summary>Why this shortcut can't be used for this action, or null when it is fine.</summary>
    public static string? Problem(HotkeySettings settings, HotkeyAction action, Hotkey key)
    {
        if (key.IsOff()) return null;
        if (!CanCapture(key.Key) || key.Key == EscapeKey) return "That key can't be used for a shortcut.";
        if (IsEditingKey(key.Key)) return $"{KeyName(key.Key)} is used for typing and editing, so it can't be a shortcut.";
        if (key.Alt && key.Key == 0x73) return "Alt+F4 closes the game.";
        if (IsTypingKey(key.Key))
        {
            if (!key.Ctrl && !key.Alt) return $"{KeyName(key.Key)} types text. Add Ctrl or Alt to it.";
            if (key.Ctrl && key.Alt) return "Ctrl+Alt with that key types a character on many keyboards (AltGr). Use Ctrl or Alt, not both.";
            if (key is { Ctrl: true, Alt: false } && key.Key is 0x41 or 0x43 or 0x56 or 0x58 or 0x59 or 0x5A)
                return $"Ctrl+{KeyName(key.Key)} is used for editing text (select all, copy, paste, cut, undo, redo).";
        }

        foreach (var other in All)
        {
            if (other != action && settings.Get(other).SameAs(key)) return $"{key.Describe()} is already used for \"{Name(other)}\".";
        }

        return null;
    }

    /// <summary>
    /// How to say the five "use suggestion" shortcuts in one go: "Ctrl+1 to 5" for the usual kind, a list otherwise,
    /// or empty when they are all off.
    /// </summary>
    public static string PickSummary(HotkeySettings settings)
    {
        var picks = Enumerable.Range(0, 5).Select(settings.Pick).ToList();
        var first = picks[0];
        var usual = !first.IsOff() && picks.Select((p, i) => p.Key == 0x31 + i && p.Ctrl == first.Ctrl && p.Shift == first.Shift && p.Alt == first.Alt).All(x => x);
        if (usual) return first.Describe()[..^1] + "1 to 5";
        return string.Join(", ", picks.Where(p => !p.IsOff()).Select(p => p.Describe()));
    }

    // ---- Key names -----------------------------------------------------------------------------------------------

    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetKeyNameText(int lParam, StringBuilder text, int size);

    private static readonly Dictionary<int, string> Names = new()
    {
        [0x03] = "Break", [0x08] = "Backspace", [0x09] = "Tab", [0x0C] = "Clear", [0x0D] = "Enter", [0x13] = "Pause",
        [0x1B] = "Esc", [0x20] = "Space", [0x21] = "Page Up", [0x22] = "Page Down", [0x23] = "End", [0x24] = "Home",
        [0x25] = "Left", [0x26] = "Up", [0x27] = "Right", [0x28] = "Down", [0x2C] = "Print Screen", [0x2D] = "Insert",
        [0x2E] = "Delete", [0x5D] = "Menu", [0x6A] = "Num *", [0x6B] = "Num +", [0x6C] = "Num Enter", [0x6D] = "Num -",
        [0x6E] = "Num .", [0x6F] = "Num /", [0xBA] = ";", [0xBB] = "=", [0xBC] = ",", [0xBD] = "-", [0xBE] = ".",
        [0xBF] = "/", [0xC0] = "`", [0xDB] = "[", [0xDC] = "\\", [0xDD] = "]", [0xDE] = "'", [0xDF] = "OEM 8", [0xE2] = "<",
        [0xA6] = "Browser Back", [0xA7] = "Browser Forward", [0xAD] = "Mute", [0xAE] = "Volume Down", [0xAF] = "Volume Up",
        [0xB0] = "Next Track", [0xB1] = "Previous Track", [0xB2] = "Stop", [0xB3] = "Play/Pause",
    };

    private static readonly Dictionary<int, string> LayoutNames = new();

    /// <summary>A key's name. Symbol keys are named as your keyboard layout shows them (";" or "ù" on AZERTY, say).</summary>
    public static string KeyName(int key)
    {
        if (key is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A) return ((char)key).ToString();
        if (key is >= 0x60 and <= 0x69) return $"Num {key - 0x60}";
        if (key is >= 0x70 and <= 0x87) return $"F{key - 0x6F}";
        if (key is >= 0xBA and <= 0xC0 or >= 0xDB and <= 0xDF or 0xE2) return LayoutName(key);
        return Names.TryGetValue(key, out var name) ? name : $"Key {key}";
    }

    private static string LayoutName(int key)
    {
        if (LayoutNames.TryGetValue(key, out var cached)) return cached;
        var name = Names.GetValueOrDefault(key, $"Key {key}");
        try
        {
            var scan = MapVirtualKey((uint)key, 0);
            var text = new StringBuilder(32);
            if (scan != 0 && GetKeyNameText((int)(scan << 16), text, text.Capacity) > 0) name = text.ToString().ToUpperInvariant();
        }
        catch (Exception)
        {
            // Not on Windows (tests): keep the usual US name.
        }

        LayoutNames[key] = name;
        return name;
    }
}

/// <summary>
/// Turns "held down" into "pressed just now" for every shortcut, once per frame, so each press does its job once.
/// While shortcuts are switched off (choosing a new key), presses are tracked but not reported.
/// </summary>
public sealed class HotkeyEdges
{
    private readonly bool[] was = new bool[Hotkeys.All.Length];
    private readonly bool[] pressed = new bool[Hotkeys.All.Length];

    public void Update(HotkeySettings settings, Func<int, bool> keyDown, bool enabled)
    {
        foreach (var action in Hotkeys.All)
        {
            var i = (int)action;
            var down = settings.Get(action).Matches(keyDown);
            pressed[i] = enabled && down && !was[i];
            was[i] = down;
        }
    }

    public bool Pressed(HotkeyAction action) => pressed[(int)action];

    /// <summary>True while the shortcut is held.</summary>
    public bool Down(HotkeyAction action) => was[(int)action];

    /// <summary>The suggestion number (0 to 4) whose shortcut was pressed just now, or -1.</summary>
    public int PickPressed()
    {
        for (var i = 0; i < 5; i++)
        {
            if (pressed[(int)HotkeyAction.Pick1 + i]) return i;
        }

        return -1;
    }
}
