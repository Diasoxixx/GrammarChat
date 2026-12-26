using System.Text;
using Dalamud.Bindings.ImGui;

namespace GrammarChat;

/// <summary>
/// "Say hello again" on the Today page: friends you haven't talked to for a while, with a line you can change before it goes
/// in your message box. You send it yourself.
/// </summary>
public sealed partial class Plugin
{
    private volatile List<QuietFriend> quietFriends = [];
    private volatile bool quietLoading;
    private long quietReadAt;
    /// <summary>Whose line is open for editing.</summary>
    private string? helloFor;
    private string helloText = "";
    private int helloNumber;
    /// <summary>A text box in use keeps its own copy, so new text from outside gets a new box.</summary>
    private int helloBox;
    private volatile bool helloWriting;
    private string helloNote = "";

    /// <summary>Reads the logs of the last months in the background, now and then while the window is open.</summary>
    private void StepHello()
    {
        if (!config.SayHello || quietLoading || (quietReadAt != 0 && Environment.TickCount64 - quietReadAt < 15 * 60_000)) return;
        quietLoading = true;
        quietReadAt = Environment.TickCount64;
        var skipped = new Dictionary<string, string>(config.SayHelloSkip, StringComparer.OrdinalIgnoreCase);
        var days = config.SayHelloDays;
        _ = Task.Run(() =>
        {
            try
            {
                quietFriends = SayHello.Find(history.Ends(DateTime.Now.AddDays(-SayHello.MostDays), 2000), skipped, days, DateTime.Now);
            }
            catch (Exception e)
            {
                Log.Warning(e, "Could not read the chat logs for friends to say hello to");
            }
            finally
            {
                quietLoading = false;
            }
        });
    }

    private void SkipHello(string player, string until)
    {
        config.SayHelloSkip[player] = until;
        var day = FriendMemory.Day(DateTime.Now);
        foreach (var key in config.SayHelloSkip.Where(s => string.CompareOrdinal(s.Value, day) < 0).Select(s => s.Key).ToList()) config.SayHelloSkip.Remove(key);
        PluginInterface.SavePluginConfig(config);
        quietFriends = quietFriends.Where(f => f.Player != player).ToList();
        if (helloFor == player) helloFor = null;
        quietReadAt = 0; // Someone else may take the free place.
    }

    private void SetHello(string text)
    {
        helloText = text;
        helloBox++;
    }

    private void DrawSayHello()
    {
        if (!config.SayHello) return;
        // Someone who has written, or whom you have written to, since the logs were read is not quiet any more.
        var talked = today.TalkedToday;
        var quiet = quietFriends.Where(f => !talked.Contains(f.Player, StringComparer.OrdinalIgnoreCase)).ToList();
        if (quiet.Count == 0) return;

        Heading("Say hello again");
        foreach (var friend in quiet)
        {
            var player = friend.Player;
            Colored(Theme.Cyan, ShortName(ContactLabel(player)));
            if (ImGui.IsItemHovered()) Theme.Tip($"{player}\nClick for their card");
            if (ImGui.IsItemClicked()) OpenCard(player);
            ImGui.SameLine();
            Colored(Theme.Dim, $"last talked {friend.Days} days ago");
            ImGui.TextWrapped($"{(friend.Last.Mine ? "You" : ShortName(friend.Last.Speaker))}: {friend.Last.Text}");
            if (helloFor == player)
            {
                DrawHelloEditor(player);
            }
            else
            {
                if (Theme.PrimaryButton($"Write##hello{player}"))
                {
                    helloFor = player;
                    helloNote = "";
                    SetHello(SayHello.Draft(player, helloNumber));
                }

                if (ImGui.IsItemHovered()) Theme.Tip("Start from a short line you can change. Nothing is sent.");
                ImGui.SameLine();
                if (Theme.Quiet($"Not now##hello{player}")) SkipHello(player, FriendMemory.Day(DateTime.Now.AddDays(30)));
                if (ImGui.IsItemHovered()) Theme.Tip("Ask again in a month");
                ImGui.SameLine();
                if (Theme.Quiet($"Never##hello{player}")) SkipHello(player, SayHello.Never);
                if (ImGui.IsItemHovered()) Theme.Tip("Don't show this person here again");
            }

            ImGui.Dummy(new System.Numerics.Vector2(0f, 6f));
        }
    }

    private void DrawHelloEditor(string player)
    {
        ImGui.SetNextItemWidth(-1);
        ImGui.InputText($"##helloText{helloBox}", ref helloText, 500);
        var text = CleanMessage(helloText);
        var tooLong = Encoding.UTF8.GetByteCount(ReplyCommand(player) + text) > MaxChatBytes;
        ImGui.BeginDisabled(text.Length == 0 || tooLong);
        if (Theme.PrimaryButton((config.Messenger.Enabled ? "Put in message box" : "Put in chat bar") + "##hello")) PutHello(player, text);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered()) Theme.Tip("It is not sent. You press Enter there yourself.");
        ImGui.SameLine();
        if (Theme.Quiet("Another line##hello")) SetHello(SayHello.Draft(player, ++helloNumber));
        if (config.SayHelloAi && config.UseAi && Ai.Ready(config))
        {
            ImGui.SameLine();
            ImGui.BeginDisabled(helloWriting);
            if (Theme.Quiet(helloWriting ? "Writing...##helloAi" : "Write with AI##helloAi")) WriteHello(player);
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered()) Theme.Tip("Sends the end of your last chat to your Reply model, for a little credit");
        }

        ImGui.SameLine();
        if (Theme.Quiet("Cancel##hello")) helloFor = null;
        if (tooLong) Theme.Hint("It's too long for one chat message.");
        else if (helloNote.Length > 0) Theme.Hint(helloNote);
    }

    private void PutHello(string player, string text)
    {
        helloNote = "";
        if (config.Messenger.Enabled)
        {
            var convo = GetConversation(player);
            OpenConversation(player);
            // Never over something you are typing.
            if (convo.Input.Trim().Length > 0) helloNote = "Their message box already has text in it.";
            else if (SetMessengerText(convo, text)) helloFor = null;
            return;
        }

        _ = Framework.RunOnFrameworkThread(() =>
        {
            if (chatBar.Read() != "") { helloNote = "Your chat bar has text in it. Send or clear it first."; return; }
            WriteToChatBar(ReplyCommand(player) + text);
            helloFor = null;
        });
    }

    private void WriteHello(string player)
    {
        if (helloWriting) return;
        helloWriting = true;
        helloNote = "";
        var before = helloText;
        var room = MaxChatBytes - Encoding.UTF8.GetByteCount(ReplyCommand(player));
        _ = Task.Run(async () =>
        {
            try
            {
                var request = $"My last chat with this player, oldest first. It is context only.\n{history.Transcript(player, 15)}\n\n" +
                              "We haven't talked for a while since then. Write one short, friendly message from me to start talking again. " +
                              "Bring up something from that chat only if it still makes sense now." + FriendContext(player);
                var written = await Ai.ReplyAsync(http, config, request, room, unload.Token).ConfigureAwait(false);
                await Framework.RunOnFrameworkThread(() =>
                {
                    // Closed, or changed by you, while it was writing: yours stays.
                    if (helloFor != player) return;
                    if (helloText != before) helloNote = $"The AI wrote: {written}";
                    else SetHello(written);
                }).ConfigureAwait(false);
            }
            catch (Exception e) when (!unload.IsCancellationRequested)
            {
                Log.Warning(e, "Could not write a hello");
                helloNote = $"Couldn't write it: {e.Message}";
            }
            catch (Exception)
            {
                // The plugin is closing.
            }
            finally
            {
                helloWriting = false;
            }
        });
    }

    private bool DrawSayHelloSettings()
    {
        var changed = false;
        if (!ImGui.CollapsingHeader("Say hello again settings")) return false;
        var on = config.SayHello;
        if (ImGui.Checkbox("Show friends I haven't talked to for a while", ref on)) { config.SayHello = on; quietReadAt = 0; changed = true; }
        Theme.Hint("People you talked to on several days, found in the chat logs on your PC, without the AI. You change the line and send it yourself.");
        var days = config.SayHelloDays;
        if (ImGui.SliderInt("Days without talking", ref days, 7, 90)) { config.SayHelloDays = Math.Clamp(days, 7, 90); quietReadAt = 0; changed = true; }
        var ai = config.SayHelloAi;
        if (ImGui.Checkbox("Add a \"Write with AI\" button", ref ai)) { config.SayHelloAi = ai; changed = true; }
        Theme.Hint("Only when you press it, the last 15 messages with that person go to your Reply model, for a little credit.");
        if (config.SayHelloSkip.Count > 0 && Theme.Quiet($"Show the {config.SayHelloSkip.Count} hidden again##hello")) { config.SayHelloSkip.Clear(); quietReadAt = 0; changed = true; }
        return changed;
    }
}
