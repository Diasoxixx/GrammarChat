using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrammarChat;

/// <summary>The Today page: who is waiting for your answer, who you are waiting for, and what to ask about. It never sends anything.</summary>
public sealed partial class Plugin
{
    private const string TodayPage = "Today";
    private volatile TodayList today = TodayList.Empty;
    private volatile bool todayLoading;
    private volatile bool todayDirty = true;
    private long todayReadAt;
    private string todayNote = "";

    /// <summary>Reads the ends of the logs again, in the background, when a message came in or a while has passed. Called while the window is open.</summary>
    private void StepToday()
    {
        StepHello();
        var age = Environment.TickCount64 - todayReadAt;
        if (todayLoading || (todayReadAt != 0 && age < (todayDirty ? 2000 : 60_000))) return;
        todayLoading = true;
        todayDirty = false;
        todayReadAt = Environment.TickCount64;
        var done = new Dictionary<string, string>(config.TodayDone, StringComparer.OrdinalIgnoreCase);
        _ = Task.Run(() =>
        {
            try
            {
                var ends = history.Ends(DateTime.Now.AddDays(-Today.DaysForYou), 40);
                today = Today.Build(ends, done, DateTime.Now);
                plans = PlanTime.Upcoming(ends, DateTime.Now, LocalOffset);
            }
            catch (Exception e)
            {
                Log.Warning(e, "Could not read the chat logs for the Today page");
            }
            finally
            {
                todayLoading = false;
            }
        });
    }

    /// <summary>Ticks a chat off, until that person or you write again.</summary>
    private void TickOff(OpenChat chat)
    {
        config.TodayDone[chat.Player] = chat.Last.Time;
        // Ones too old to be listed anyway don't need remembering.
        var old = ChatHistory.Stamp(DateTime.Now.AddDays(-Today.DaysForYou));
        foreach (var key in config.TodayDone.Where(d => string.CompareOrdinal(d.Value, old) < 0).Select(d => d.Key).ToList()) config.TodayDone.Remove(key);
        PluginInterface.SavePluginConfig(config);
        today = today with { ForYou = today.ForYou.Where(c => c != chat).ToList(), ForThem = today.ForThem.Where(c => c != chat).ToList() };
        todayDirty = true;
    }

    private void AnswerFromToday(string player)
    {
        todayNote = "";
        if (config.Messenger.Enabled)
        {
            OpenConversation(player);
            return;
        }

        _ = Framework.RunOnFrameworkThread(() =>
        {
            // Never over something you are typing.
            if (chatBar.Read() == "") WriteToChatBar(ReplyCommand(player));
            else todayNote = "Your chat bar has text in it. Send or clear it first.";
        });
    }

    private bool DrawTodayPage()
    {
        var list = today;
        var width = (ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X * 2) / 3f;
        Theme.StatCard("To answer", list.ForYou.Count.ToString(), list.ForYou.Count > 0 ? Theme.Magenta : Theme.Cyan, width);
        ImGui.SameLine();
        Theme.StatCard("No answer yet", list.ForThem.Count.ToString(), Theme.Violet, width);
        ImGui.SameLine();
        Theme.StatCard("Talked today", list.TalkedToday.Count.ToString(), Theme.Cyan, width);
        if (todayNote.Length > 0) Theme.Hint(todayNote);
        if (!config.SaveTellLogs && !(config.Messenger.Enabled && config.Messenger.KeepLogs))
            Theme.Hint("Your chat logs are off, so new tells don't show here. Turn on \"Save tell and party logs\" in Chat logs.");

        Heading("Waiting for your answer");
        if (list.ForYou.Count == 0) Theme.Hint(!ReferenceEquals(list, TodayList.Empty) ? "Nobody. You're all caught up." : "Reading your logs...");
        foreach (var chat in list.ForYou) DrawOpenChat(chat, "Answer");

        if (list.ForThem.Count > 0)
        {
            Heading("They haven't answered you");
            foreach (var chat in list.ForThem) DrawOpenChat(chat, "Open");
        }

        DrawPlans();
        DrawTodayReminders();
        DrawSayHello();

        if (list.TalkedToday.Count > 0)
        {
            Heading("Talked to today");
            var used = 0f;
            foreach (var player in list.TalkedToday)
            {
                var label = ShortName(player);
                var chip = ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2;
                if (used > 0f && used + chip <= ImGui.GetContentRegionAvail().X) ImGui.SameLine();
                else used = 0f;
                if (Theme.Chip($"{label}##today{player}")) OpenHistory(player);
                if (ImGui.IsItemHovered()) Theme.Tip("Read the conversation");
                used += chip + ImGui.GetStyle().ItemSpacing.X;
            }
        }

        ImGui.Spacing();
        Theme.Hint($"From your own chat logs of the last {Today.DaysForYou} days, without the AI. Messages like \"ty\" or \"see you\" don't count as waiting. Also /gim today.");
        return DrawReminderSettings() | DrawSayHelloSettings();
    }

    /// <summary>Things friends told you that are due to ask about (Friend memory).</summary>
    private void DrawTodayReminders()
    {
        if (!config.FriendMemory) return;
        List<string> names;
        lock (friendGate) names = friends.Keys.ToList();
        var due = names.SelectMany(n => FriendNudges(n).Select(f => (Player: n, Fact: f))).Take(8).ToList();
        if (due.Count == 0) return;

        Heading("To ask about");
        foreach (var (player, fact) in due)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Cyan);
            ImGui.TextUnformatted(ShortName(player));
            ImGui.PopStyleColor();
            ImGui.TextWrapped(fact.Fact);
            var id = FactId(player, fact);
            if (config.Messenger.Enabled)
            {
                if (Theme.Quiet($"Ask##t{id}"))
                {
                    var convo = GetConversation(player);
                    OpenConversation(player);
                    if (SetMessengerText(convo, convo.Input.Length == 0 ? fact.Ask : convo.Input.TrimEnd() + " " + fact.Ask)) MarkFriendDone(player, fact);
                }

                if (ImGui.IsItemHovered()) Theme.Tip($"Put \"{fact.Ask}\" in the message box (not sent)");
                ImGui.SameLine();
            }

            if (Theme.Quiet($"Done##t{id}")) MarkFriendDone(player, fact);
            ImGui.SameLine();
            if (Theme.Quiet($"Not now##t{id}")) friendSnoozed.Add(id);
            ImGui.Spacing();
        }
    }

    /// <summary>One person: name and when, up to three of the messages, then the buttons.</summary>
    private void DrawOpenChat(OpenChat chat, string open)
    {
        const int most = 3;
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Cyan);
        ImGui.TextUnformatted(ShortName(chat.Player));
        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered()) Theme.Tip($"{chat.Player}\n{(NoteFor(chat.Player) is { Length: > 0 } note ? note + "\n" : "")}Click for their card");
        if (ImGui.IsItemClicked()) OpenCard(chat.Player);
        ImGui.SameLine();
        Colored(Theme.Dim, Today.When(chat.Last.Time) is { } when ? Ago(when) : chat.Last.Time);
        if (ImGui.IsItemHovered()) Theme.Tip(Moment(chat.Last.Time, config.Messenger));
        if (chat.Asked && !chat.Last.Mine)
        {
            ImGui.SameLine();
            Colored(Theme.Magenta, "asked you something");
        }

        var shown = chat.Messages.TakeLast(most).ToList();
        // What they asked matters most, so it shows even when they wrote more after it.
        if (chat.Asked && !shown.Any(m => Today.IsQuestion(m.Text))) shown[0] = chat.Messages.Last(m => Today.IsQuestion(m.Text));
        if (chat.Messages.Count > shown.Count) Theme.Hint($"{shown.Count} of {chat.Messages.Count} messages");
        foreach (var message in shown) ImGui.TextWrapped(message.Text);

        if (Theme.PrimaryButton($"{open}##today{chat.Player}")) AnswerFromToday(chat.Player);
        ImGui.SameLine();
        if (Theme.Quiet($"Read##today{chat.Player}")) OpenHistory(chat.Player);
        if (ImGui.IsItemHovered()) Theme.Tip("Open the whole conversation in the history browser");
        ImGui.SameLine();
        if (Theme.Quiet($"Done##today{chat.Player}")) TickOff(chat);
        if (ImGui.IsItemHovered()) Theme.Tip("Take this off the list until there is a new message");
        ImGui.Dummy(new Vector2(0f, 6f));
    }
}
