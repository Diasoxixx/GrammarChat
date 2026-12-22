using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrammarChat;

/// <summary>The "Keys" settings tab: change any shortcut by clicking it and pressing the new keys.</summary>
public sealed partial class Plugin
{
    /// <summary>Shortcut presses seen by the drawing code (messenger windows, other plugins' boxes) and by the game update.</summary>
    private readonly HotkeyEdges drawKeys = new();
    private readonly HotkeyEdges updateKeys = new();

    /// <summary>True for one frame when Check was pressed, or asked for (after voice typing).</summary>
    private bool checkNow;
    private int checkAtFrame;
    private volatile int checkForUpdate;
    /// <summary>Set from the game thread to ask for a check a few frames from now.</summary>
    private volatile bool checkSoon;

    private HotkeyAction? capturing;
    private bool[] captureHeld = new bool[256];
    private int captureSeenFrame;
    /// <summary>After a new key is chosen, shortcuts stay quiet until it is let go, so choosing it doesn't also use it.</summary>
    private int quietUntilReleased;
    private string keysMessage = "";
    private bool keysMessageBad;

    /// <summary>Shortcuts work only while you aren't choosing a new one, and the game is the window in front.</summary>
    private bool HotkeysEnabled => capturing == null && quietUntilReleased == 0 && GameFocused();

    private string KeyLabel(HotkeyAction action) => config.Hotkeys.Get(action).Describe();

    /// <summary>"Ctrl+3  " in front of a suggestion, or nothing when that shortcut is off.</summary>
    private string PickPrefix(int index) => config.Hotkeys.Pick(index) is { } key && !key.IsOff() ? $"{key.Describe()}  " : "";

    /// <summary>"Click one, or press Ctrl+1 to 5." with your own keys.</summary>
    private string PickHint()
    {
        var summary = Hotkeys.PickSummary(config.Hotkeys);
        return summary.Length > 0 ? $"Click one, or press {summary}." : "Click one to use it.";
    }

    /// <summary>Runs every frame before anything is drawn: finishes choosing a key, and updates which shortcuts were pressed.</summary>
    private void StepHotkeys()
    {
        if (capturing is { } action)
        {
            // Stop choosing if the Keys tab is no longer on screen.
            if (ImGui.GetFrameCount() - captureSeenFrame > 2) capturing = null;
            else StepCapture(action);
        }

        if (quietUntilReleased != 0 && !KeyDown(quietUntilReleased) && !KeyDown(Hotkeys.ControlKey) && !KeyDown(Hotkeys.ShiftKey) && !KeyDown(Hotkeys.AltKey))
            quietUntilReleased = 0;

        drawKeys.Update(config.Hotkeys, KeyDown, HotkeysEnabled);
        checkNow = drawKeys.Pressed(HotkeyAction.Check);
        if (checkSoon)
        {
            checkSoon = false;
            checkAtFrame = ImGui.GetFrameCount() + 8;
        }

        if (checkAtFrame != 0 && ImGui.GetFrameCount() >= checkAtFrame)
        {
            checkAtFrame = 0;
            checkNow = true;
            checkForUpdate = 1;
        }
    }

    private void StartCapture(HotkeyAction action)
    {
        capturing = action;
        captureSeenFrame = ImGui.GetFrameCount();
        keysMessage = "";
        // Keys already held (the mouse button that clicked, say) only count once let go and pressed again.
        for (var key = 0; key < 256; key++) captureHeld[key] = KeyDown(key);
    }

    private void StepCapture(HotkeyAction action)
    {
        // Typing goes to this window while choosing, not to the game.
        ImGui.SetNextFrameWantCaptureKeyboard(true);
        if (!GameFocused()) return;

        for (var key = 0x08; key <= 0xFE; key++)
        {
            var down = KeyDown(key);
            var fresh = down && !captureHeld[key];
            captureHeld[key] = down;
            if (!fresh || !Hotkeys.CanCapture(key)) continue;

            capturing = null;
            if (key == Hotkeys.EscapeKey)
            {
                keysMessage = "";
                return;
            }

            var chosen = new Hotkey(key, KeyDown(Hotkeys.ControlKey), KeyDown(Hotkeys.ShiftKey), KeyDown(Hotkeys.AltKey));
            quietUntilReleased = key;
            if (Hotkeys.Problem(config.Hotkeys, action, chosen) is { } problem)
            {
                keysMessage = problem;
                keysMessageBad = true;
                return;
            }

            config.Hotkeys.Set(action, chosen);
            PluginInterface.SavePluginConfig(config);
            keysMessage = $"{Hotkeys.Name(action)} is now {chosen.Describe()}.";
            keysMessageBad = false;
            return;
        }
    }

    private bool DrawKeysTab()
    {
        var changed = false;
        Heading("Shortcuts");
        Theme.Hint("Click a shortcut, then press the new keys (Esc cancels). They work in the chat bar, messenger windows, " +
                   "other plugins' text boxes and the game's own boxes.");

        if (capturing != null) captureSeenFrame = ImGui.GetFrameCount();
        var labelWidth = ImGui.CalcTextSize("Use suggestion 5").X + 24f;
        var buttonWidth = Math.Max(180f, ImGui.CalcTextSize("Press the new keys...").X + 24f);
        foreach (var action in Hotkeys.All)
        {
            if (action is HotkeyAction.Pick1 or HotkeyAction.Voice) ImGui.Spacing();
            var key = config.Hotkeys.Get(action);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(Hotkeys.Name(action));
            ImGui.SameLine(labelWidth);

            var choosing = capturing == action;
            if (choosing) ImGui.PushStyleColor(ImGuiCol.Button, Theme.A(Theme.Magenta, 0.45f));
            if (ImGui.Button($"{(choosing ? "Press the new keys..." : key.Describe())}##bind{action}", new Vector2(buttonWidth, 0)))
            {
                if (choosing) capturing = null;
                else StartCapture(action);
            }

            if (choosing) ImGui.PopStyleColor();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(choosing ? "Press a key combination, or Esc to cancel" : "Click, then press the new keys");

            ImGui.SameLine();
            var isDefault = key.SameAs(Hotkeys.Default(action));
            ImGui.BeginDisabled(isDefault);
            if (ImGui.SmallButton($"Default##def{action}"))
            {
                var fallback = Hotkeys.Default(action);
                if (Hotkeys.Problem(config.Hotkeys, action, fallback) is { } problem)
                {
                    keysMessage = problem + " Change that one first.";
                    keysMessageBad = true;
                }
                else
                {
                    config.Hotkeys.Set(action, fallback);
                    keysMessage = "";
                    changed = true;
                }
            }

            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(key.IsOff());
            if (ImGui.SmallButton($"Off##off{action}"))
            {
                config.Hotkeys.Set(action, new Hotkey());
                keysMessage = "";
                changed = true;
            }

            ImGui.EndDisabled();
        }

        if (keysMessage.Length > 0)
        {
            ImGui.Spacing();
            Theme.Notice(keysMessageBad ? Theme.Magenta : Theme.Cyan, keysMessage);
        }

        ImGui.Spacing();
        if (ImGui.Button("Put all shortcuts back to default"))
        {
            config.Hotkeys = new HotkeySettings();
            capturing = null;
            keysMessage = "All shortcuts are back to default.";
            keysMessageBad = false;
            changed = true;
        }

        Theme.Hint("A letter, number or symbol needs Ctrl or Alt with it, so a shortcut never types into your message. " +
                   "Ctrl+Alt with those is not allowed: on many keyboards that is AltGr, which types characters like @. " +
                   "F-keys and the like work on their own. The game may still react to a key it uses itself. " +
                   "With a shortcut off, its button (or a click on a suggestion) still works.");
        return changed;
    }
}
