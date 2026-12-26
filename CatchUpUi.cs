using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrammarChat;

/// <summary>
/// "Catch me up" in messenger windows: a short summary of the messages you missed, written by your Reply model.
/// Off until you turn it on, and only asked for when you press it. Nothing is sent to chat.
/// </summary>
public sealed partial class Plugin
{
    private bool CatchUpReady => config.CatchUp && config.UseAi && Ai.Ready(config);

    private void StartCatchUp(Conversation convo)
    {
        if (convo.CatchUp is { Busy: true } || convo.Messages.Count == 0) return;
        var now = DateTime.Now;
        var lines = CatchUp.Pick(convo.Messages, convo.CaughtUpTo, now);
        if (lines.Count == 0) return;
        var place = convo.Channel != null ? $"{convo.Channel.Label} chat" : $"my private chat with {ShortName(convo.Key)}";
        var system = CatchUp.System(place, PlayerState.CharacterName, now);
        var waiting = convo.CatchUp = new CatchUpNote("Reading what you missed...", lines.Count, lines[^1], true);
        _ = Task.Run(async () =>
        {
            CatchUpNote done;
            try
            {
                var text = await Ai.RememberAsync(http, config, system, CatchUp.Input(lines), unload.Token).ConfigureAwait(false);
                done = waiting with { Text = text, Busy = false };
            }
            catch (Exception) when (unload.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                Log.Warning(e, "Could not summarize the chat");
                done = waiting with { Text = $"Couldn't catch you up: {e.Message}", Busy = false, Failed = true };
            }

            // Hidden, closed or deleted while it was reading: leave it that way.
            if (Interlocked.CompareExchange(ref convo.CatchUp, done, waiting) == waiting && !done.Failed) convo.CaughtUpTo = done.UpTo;
        });
    }

    /// <summary>Above the messages: the summary, or an offer to make one when there is enough to catch up on.</summary>
    private void DrawCatchUp(Conversation convo)
    {
        if (convo.CatchUp is { } note)
        {
            ImGui.AlignTextToFramePadding();
            Colored(Theme.Cyan, "What you missed");
            ImGui.SameLine();
            Colored(Theme.Dim, $"{note.Count} message{(note.Count == 1 ? "" : "s")}");
            ImGui.SameLine();
            if (Theme.Quiet($"Hide##catchHide{convo.Key}")) convo.CatchUp = null;
            if (note.Failed)
            {
                ImGui.SameLine();
                if (Theme.Quiet($"Try again##catchAgain{convo.Key}")) { convo.CatchUp = null; StartCatchUp(convo); }
            }

            // As tall as the text, but the messages keep most of the window.
            var room = ImGui.GetContentRegionAvail();
            var scrollbar = ImGui.GetStyle().ScrollbarSize;
            var height = ImGui.CalcTextSize(note.Text, false, Math.Max(30f, room.X - scrollbar)).Y + 4f;
            if (ImGui.BeginChild($"##catch{convo.Key}", new Vector2(0, MathF.Min(height, MathF.Max(ImGui.GetTextLineHeight() * 2f, room.Y * 0.3f))), false))
            {
                ImGui.PushTextWrapPos(MathF.Max(30f, room.X - scrollbar));
                ImGui.TextUnformatted(note.Text);
                ImGui.PopTextWrapPos();
            }

            ImGui.EndChild();
            ImGui.Separator();
            return;
        }

        if (!CatchUpReady) return;
        var missed = CatchUp.Missed(convo.Messages, convo.CaughtUpTo, DateTime.Now);
        if (missed < CatchUp.WorthIt) return;
        ImGui.AlignTextToFramePadding();
        Colored(Theme.Dim, missed >= CatchUp.Most ? $"{CatchUp.Most}+ new since you wrote" : $"{missed} new since you wrote");
        ImGui.SameLine();
        if (Theme.Quiet($"Catch me up##catch{convo.Key}")) StartCatchUp(convo);
        if (ImGui.IsItemHovered()) Theme.Tip("A short summary of what you missed. Sends those messages to your Reply model, for a little credit.");
        ImGui.SameLine();
        if (Theme.Quiet($"Not now##catchSkip{convo.Key}")) convo.CaughtUpTo = convo.Messages[^1];
    }

    private bool DrawCatchUpSettings()
    {
        Heading("Catch me up");
        var on = config.CatchUp;
        var changed = ImGui.Checkbox("Offer a short summary when I missed a lot in a messenger window", ref on);
        if (changed) config.CatchUp = on;
        Theme.Hint($"After {CatchUp.WorthIt} or more messages since you last wrote, the window gets a \"Catch me up\" button. It is also in the window's right-click menu. " +
                   "Those messages, other people's included, go to your Reply model only when you press it, for a little credit. Nothing is sent to chat.");
        return changed;
    }
}
