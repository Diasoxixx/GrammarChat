using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;

namespace GrammarChat;

/// <summary>
/// Notices when you are typing in a chat of another plugin, and shows a Reply button beside its window. AetherLove's chats are
/// recognised; boxes in other plugins are ones you marked. Noticing a chat sends nothing: that only happens when you ask for a draft.
/// </summary>
public sealed partial class Plugin
{
    private const long PeekEvery = 300;
    /// <summary>After an AetherLove update broke the reading, there is no point in trying it all the time.</summary>
    private const long PeekAfterBroken = 30_000;
    /// <summary>Clicking the button takes you out of the box, so it stays a moment longer.</summary>
    private const int ButtonFrames = 30;

    /// <summary>The last box you typed in, in another plugin. Null for a password box.</summary>
    private OtherAsk? lastOtherBox;
    private int lastOtherFrame = -1000;
    private bool replyButtonHot;
    private Vector2 replyButtonSize;

    private uint peekedBox;
    private long peekAgainAt;
    private bool peekFound;
    private bool peekBroken;
    private string peekName = "";

    /// <summary>The box you are typing in, or null when there is none or it hides a password.</summary>
    private static unsafe OtherAsk? TypingBox(string window, Vector2 pos, Vector2 size)
    {
        var (inputId, inputWindowId) = ActiveBox();
        if (inputId == 0) return null;
        var state = ImGuiP.GetInputTextState(inputId);
        if (state.IsNull || state.ID != inputId || (state.Flags & (ImGuiInputTextFlags.Password | ImGuiInputTextFlags.ReadOnly)) != 0) return null;
        return new OtherAsk
        {
            WindowKey = window, Pos = pos, Size = size, InputId = inputId, InputWindowId = inputWindowId, BoxText = ActiveBoxText(),
            Box = new ChatBox
            {
                Window = ChatBoxes.WindowKey(window), Id = inputId, Room = state.BufCapacityA, Lines = ((int)state.Flags & (int)ImGuiInputTextFlagsPrivate.Multiline) != 0,
            },
        };
    }

    /// <summary>Called every frame, with whether you are typing in another plugin's box that Grammar Chat may help with.</summary>
    private void StepReplyButton(bool typing, string window, Vector2 pos, Vector2 size)
    {
        var frame = ImGui.GetFrameCount();
        if (typing)
        {
            lastOtherBox = TypingBox(window, pos, size);
            lastOtherFrame = frame;
        }

        if (!config.ShowReplyButton || otherAsk != null || externalPopup != null || externalBusy || boxJob != null
            || lastOtherBox is not { } box || (frame - lastOtherFrame > ButtonFrames && !replyButtonHot)
            || !config.UseAi || !Ai.Ready(config) || !IsChat(box, typing, out var name))
        {
            replyButtonHot = false;
            return;
        }

        DrawReplyButton(box, name);
    }

    /// <summary>Whether this box is a chat's message box, and who it is with when that is known.</summary>
    private bool IsChat(OtherAsk ask, bool typing, out string name)
    {
        name = "";
        if (!AetherLoveReader.IsWindow(ask.WindowKey)) return ChatBoxes.Find(config.ChatBoxes, ask.Box) != null;
        // Without leave to look inside, any box there that takes several lines may be a chat.
        if (!config.ReadAetherLove) return ask.Box.Lines;

        var now = Environment.TickCount64;
        if (typing && (now >= peekAgainAt || (ask.InputId != peekedBox && !peekBroken)))
        {
            var chat = AetherLoveReader.Peek(PluginInterface.GetType().Assembly, ask.BoxText, out var problem, out var broken);
            if (broken && !peekBroken) Log.Information("Could not look for an AetherLove chat: {Problem}", problem);
            (peekedBox, peekFound, peekName, peekBroken) = (ask.InputId, chat != null, chat?.With ?? "", broken);
            peekAgainAt = now + (broken ? PeekAfterBroken : PeekEvery);
        }

        if (peekBroken) return ask.Box.Lines;
        name = peekName;
        return peekFound;
    }

    private void DrawReplyButton(OtherAsk box, string name)
    {
        var (pos, pivot) = PopupPlace(BoxKind.Plugin, box.Pos, box.Size);
        // Its size is known from the frame before; until then it is close enough.
        pos.Y = Math.Max(pos.Y, replyButtonSize.Y + 4f);
        ImGui.SetNextWindowPos(pos, ImGuiCond.Always, pivot);
        using var theme = Theme.Push();
        ImGui.PushStyleColor(ImGuiCol.Border, Theme.A(Theme.Cyan, 0.75f));
        var clicked = false;
        if (ImGui.Begin("##GrammarChatReplyButton", PopupFlags))
        {
            replyButtonHot = ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
            clicked = Theme.Chip(name.Length > 0 ? $"Reply to {Short(name)}###otherReply" : "Reply###otherReply");
            if (ImGui.IsItemHovered()) Theme.Tip($"Draft a reply ({KeyLabel(HotkeyAction.Reply)}). Nothing is sent to the AI before you ask for the draft.");
            replyButtonSize = ImGui.GetWindowSize();
        }

        ImGui.End();
        ImGui.PopStyleColor();
        if (!clicked) return;
        replyButtonHot = false;
        StartOtherReply(box);
    }

    /// <summary>The switch, the box you typed in last and the boxes you marked, in the Replies tab.</summary>
    private bool DrawChatBoxSettings()
    {
        var changed = false;
        var button = config.ShowReplyButton;
        if (ImGui.Checkbox("Show a Reply button when I'm typing in a chat", ref button)) { config.ShowReplyButton = button; changed = true; }
        Theme.Hint("It shows beside the window. In AetherLove it knows the match chat and Messenger if reading is on below; if not, it shows for any box there that takes several lines. For another plugin, such as Aetherphone, click in its chat box once, then come back here and mark it.");

        if (lastOtherBox is { } last && !AetherLoveReader.IsWindow(last.WindowKey))
        {
            var marked = ChatBoxes.Find(config.ChatBoxes, last.Box) != null;
            if (ImGui.Checkbox($"The box I last typed in, in {Short(VisibleName(last.WindowKey))}, is a chat###markLast", ref marked))
            {
                ChatBoxes.Mark(config.ChatBoxes, last.Box, marked);
                changed = true;
            }
        }

        ChatBox? forget = null;
        for (var i = 0; i < config.ChatBoxes.Count; i++)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted($"Chat box in {Short(config.ChatBoxes[i].Window.TrimStart('#'))}");
            ImGui.SameLine();
            if (Theme.Quiet($"Forget##chatBox{i}")) forget = config.ChatBoxes[i];
        }

        if (forget != null) changed |= config.ChatBoxes.Remove(forget);
        return changed;
    }
}
