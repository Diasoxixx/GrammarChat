using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Chat;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Shell;
using Lumina.Excel.Sheets;

namespace GrammarChat;

/// <summary>
/// The wrong chat warning. In a messenger window it holds the message once, so a second Enter sends it anyway. The game's own chat
/// bar can't be held, so there it only shows a note above the bar while you type. It is worked out on your PC, and sends nothing.
/// </summary>
public sealed partial class Plugin
{
    private readonly WrongChat wrongChat = new();

    // The chat bar's warning, and what it was worked out for.
    private WrongChatWarning? barWarning;
    private string barWarningText = "";
    private string? barWarningChat;
    private long barWarningCheckedAt;
    private long barTypedAt;
    private Vector2 barWarningAt;
    /// <summary>Warnings you said are fine. Forgotten once the chat bar is empty again.</summary>
    private readonly HashSet<string> barWarningsFine = [];

    private static readonly Regex TellPrefix = new(@"^/(?:tell|t)\s+(\S+\s+\S+@\S+)\s", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Notes who spoke where. Called for every tell and channel message, with or without a messenger window.</summary>
    private void HearForWrongChat(IHandleableChatMessage message, ChatChannel? channel, bool tell)
    {
        if (!config.WrongChatWarning || (channel == null && !tell) || WhoSaid(message, channel) is not { } said) return;
        wrongChat.Heard(said.Target, said.Speaker, said.Mine, Environment.TickCount64);
    }

    // ---- The chat bar --------------------------------------------------------------------------------------------

    /// <summary>On the game thread, every frame: looks at the chat bar again when its text or its channel changed.</summary>
    private void WrongChatStep()
    {
        if (!config.WrongChatWarning && !config.ToneCheck) { barWarning = null; return; }
        var text = chatBar.Read();
        if (string.IsNullOrEmpty(text))
        {
            barWarning = null;
            barWarningText = "";
            barWarningsFine.Clear();
            return;
        }

        var now = Environment.TickCount64;
        if (chatBar.Position() is { } position) barWarningAt = position;
        if (text == barWarningText && now - barWarningCheckedAt < 500) return;
        if (text != barWarningText) barTypedAt = now;
        barWarningText = text;
        barWarningCheckedAt = now;
        barWarning = null;

        if (Grammar.Split(text) is not { } parts) return;
        barWarningChat = ChatBarTarget(parts.Prefix);
        var found = config.WrongChatWarning && barWarningChat is { } chat ? wrongChat.Check(chat, ContactLabel(chat).Split('@')[0], parts.Body, now) : null;
        // Tone only once you pause: "you never" may still become "you never let me down".
        if (found == null && now - barTypedAt >= 900) found = ToneWarning(parts.Body);
        if (found != null && !barWarningsFine.Contains(found.Id)) barWarning = found;
    }

    /// <summary>Where the chat bar's text goes: the command in front of it, or else the channel the bar is set to. Null when that is unknown.</summary>
    private static string? ChatBarTarget(string prefix)
    {
        if (prefix.Length == 0) return CurrentChat();
        if (TellPrefix.Match(prefix) is { Success: true } tell) return tell.Groups[1].Value;
        var command = prefix.Trim().ToLowerInvariant().Replace("cwlinkshell", "cwl");
        return ChatChannel.Find(command)?.Key;
    }

    /// <summary>The conversation the game's chat bar is set to.</summary>
    private static unsafe string? CurrentChat()
    {
        var shell = RaptureShellModule.Instance();
        if (shell == null) return null;
        if (shell->ChatType != 0) return ChatChannel.ByBarNumber(shell->ChatType)?.Key;

        var agent = AgentChatLog.Instance();
        if (agent == null) return null;
        var name = agent->TellPlayerName.ToString();
        var world = DataManager.GetExcelSheet<World>().GetRowOrDefault(agent->TellWorldId)?.Name.ToString();
        return string.IsNullOrEmpty(name) || string.IsNullOrEmpty(world) ? null : $"{name}@{world}";
    }

    private void DrawBarWarning()
    {
        if (barWarning is not { } warning) return;
        var viewport = ImGui.GetMainViewport();
        // Above the suggestions, when those are showing too.
        var above = popupFor != null || draft != null ? popupSize.Y + 6f : 0f;
        ImGui.SetNextWindowPos(viewport.Pos + new Vector2(Math.Max(0f, barWarningAt.X), Math.Max(80f, barWarningAt.Y - 4f - above)), ImGuiCond.Always, new Vector2(0, 1));
        using var theme = Theme.Push();
        ImGui.PushStyleColor(ImGuiCol.Border, Theme.A(Theme.Magenta, 0.85f));
        if (ImGui.Begin("##GrammarChatWrongChat", PopupFlags))
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Magenta);
            ImGui.TextUnformatted(warning.Title.ToUpperInvariant());
            ImGui.PopStyleColor();
            ImGui.PushTextWrapPos(420f);
            ImGui.TextUnformatted(warning.Reason);
            ImGui.PopTextWrapPos();
            if (warning.MoveTo is { } to)
            {
                if (Theme.PrimaryButton(MoveLabel(to) + "##barMove")) _ = Framework.RunOnFrameworkThread(() => MoveBarText(to));
                if (ImGui.IsItemHovered()) Theme.Tip("Changes who the text in the chat bar is for. You still press Enter yourself.");
                ImGui.SameLine();
            }

            if (warning.Fix is { } calm)
            {
                if (Theme.PrimaryButton(FixLabel + "##barFix")) _ = Framework.RunOnFrameworkThread(() => FixBarText(calm));
                if (ImGui.IsItemHovered()) Theme.Tip("Changes the text in the chat bar. You still press Enter yourself.");
                ImGui.SameLine();
            }

            if (Theme.Quiet("It's fine##barFine"))
            {
                barWarningsFine.Add(warning.Id);
                barWarning = null;
            }

            Theme.InnerGlow(true, 8f);
        }

        ImGui.End();
        ImGui.PopStyleColor();
    }

    private static string MoveLabel(string chat) => $"Move to {ContactLabel(chat).Split('@')[0]}";

    /// <summary>Puts the other conversation's command in front of what is in the chat bar. Nothing is sent.</summary>
    private void MoveBarText(string to)
    {
        if (chatBar.Read() is not { } text || text != barWarningText || Grammar.Split(text) is not { } parts) return;
        var full = ReplyCommand(to) + parts.Body.Trim();
        barWarning = null;
        if (Encoding.UTF8.GetByteCount(full) > MaxChatBytes)
        {
            popupFor = text;
            fromChatBar = true;
            result = null;
            status = "It's too long to move there.";
            return;
        }

        WriteToChatBar(full);
    }

    private void FixBarText(string fix)
    {
        if (chatBar.Read() is not { } text || text != barWarningText || Grammar.Split(text) is not { } parts) return;
        barWarning = null;
        WriteToChatBar(parts.Prefix + fix);
    }

    private const string FixLabel = "Use small letters";

    private WrongChatWarning? ToneWarning(string text) =>
        config.ToneCheck && Tone.Check(text) is { } note ? new WrongChatWarning($"tone|{note.Id}", note.Reason, null, true, note.Fix) : null;

    // ---- Messenger windows ---------------------------------------------------------------------------------------

    /// <summary>True when the message should wait for a second Enter, because it looks meant for someone else.</summary>
    private bool HoldForWarning(Conversation convo, string text)
    {
        if (!config.WrongChatWarning && !config.ToneCheck) return false;
        var now = Environment.TickCount64;
        if (convo.Warning != null && convo.WarnedFor == text)
        {
            // The Enter that brought up the warning may still be held down, and must not send it by repeating.
            if (now - convo.WarnedAt < 700) return true;
            convo.Warning = null;
            return false;
        }

        convo.Warning = (config.WrongChatWarning ? wrongChat.Check(convo.Key, ShortName(convo.Title), text, now) : null) ?? ToneWarning(text);
        convo.WarnedFor = text;
        convo.WarnedAt = now;
        return convo.Warning != null;
    }

    /// <summary>Drops the warning once the text it was about has changed.</summary>
    private static void StepWarning(Conversation convo)
    {
        if (convo.Warning != null && CleanMessage(convo.Input) != convo.WarnedFor) convo.Warning = null;
    }

    private const string SendAnyway = "Send anyway";

    /// <summary>Whether both buttons fit next to each other in this window.</summary>
    private static bool WarningOnOneRow(string move)
    {
        var style = ImGui.GetStyle();
        return ImGui.CalcTextSize(move).X + ImGui.CalcTextSize(SendAnyway).X + style.FramePadding.X * 4 + style.ItemSpacing.X + 8f <= ImGui.GetContentRegionAvail().X;
    }

    /// <summary>What the first button offers: another window, small letters, or the AI's help. Null when there is nothing to offer.</summary>
    private string? WarningAction(WrongChatWarning warning) =>
        warning.MoveTo is { } to ? MoveLabel(to) : warning.Fix != null ? FixLabel
        : warning.Tone && config.UseAi && Ai.Ready(config) ? "Make it friendlier" : null;

    private float WarningHeight(Conversation convo)
    {
        if (convo.Warning is not { } warning) return 0f;
        var rows = WarningAction(warning) is { } action && !WarningOnOneRow(action) ? 2 : 1;
        return StatusHeight(WarningText(warning)) + rows * (ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.Y);
    }

    private static string WarningText(WrongChatWarning warning) => $"{warning.Title} {warning.Reason} Press Enter again to send it anyway.";

    private void DrawWarning(Conversation convo)
    {
        if (convo.Warning is not { } warning) return;
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Magenta);
        ImGui.TextWrapped(WarningText(warning));
        ImGui.PopStyleColor();
        if (WarningAction(warning) is { } action)
        {
            var oneRow = WarningOnOneRow(action);
            if (Theme.Quiet(action + "##wrongMove"))
            {
                if (warning.MoveTo is { } to) MoveToConversation(convo, to);
                else if (warning.Fix is { } fix) SetMessengerText(convo, fix);
                else
                {
                    convo.Warning = null;
                    StartMessengerRewrite(convo, "Keep what it says, but make it kinder, so that it can't hurt or annoy anyone.");
                }
            }

            if (ImGui.IsItemHovered())
                Theme.Tip(warning.MoveTo != null ? "Puts the text in that window's message box. Nothing is sent."
                    : warning.Fix != null ? "Changes the text in the message box. Nothing is sent."
                    : "Asks your AI model for kinder versions to pick from, for a little credit. Nothing is sent to chat.");
            if (oneRow) ImGui.SameLine();
        }

        if (Theme.Quiet(SendAnyway + "##wrongSend")) SendFromMessenger(convo, true);
    }

    /// <summary>Takes the text out of this window's box and puts it in another's, ready for you to send.</summary>
    private void MoveToConversation(Conversation convo, string key)
    {
        var text = convo.WarnedFor;
        var other = GetConversation(key);
        if (other.Input.Length > 0) { convo.Status = $"{ShortName(other.Title)}'s message box already has text in it."; return; }
        if (Encoding.UTF8.GetByteCount(text) > MessageLimit(other)) { convo.Status = "It's too long to move there."; return; }

        OpenConversation(key);
        SetMessengerText(other, text);
        convo.Input = "";
        convo.PendingText = null;
        convo.FocusInput = false;
        convo.Warning = null;
        convo.Status = "";
    }

    // ---- Settings (Smart tab) ------------------------------------------------------------------------------------

    private bool DrawWrongChatSettings()
    {
        Heading("Wrong chat warning");
        var on = config.WrongChatWarning;
        var changed = ImGui.Checkbox("Warn me when a message looks meant for someone else", ref on);
        if (changed) config.WrongChatWarning = on;
        Theme.Hint("For example: a tell just came in and you type the answer in Free Company chat, a tell to one friend starts with another's name, " +
                   "private words in a public channel, or a command without its slash. A messenger window waits for a second Enter. " +
                   "The chat bar only shows a note above it. Works without the AI, and nothing leaves your PC.");

        var tone = config.ToneCheck;
        if (ImGui.Checkbox("Warn me when a message may sound harsh", ref tone)) { config.ToneCheck = tone; changed = true; }
        Theme.Hint("For example: all capitals, insults, blaming (\"you never listen\"), or a lone \"whatever\". It waits the same way, for a second Enter. " +
                   "Simple rules for English on your PC, so it misses things and is sometimes wrong. \"Make it friendlier\" uses the AI, only when you press it.");
        return changed;
    }
}
