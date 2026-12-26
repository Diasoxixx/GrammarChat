using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;

namespace GrammarChat;

/// <summary>
/// Friend memory with reminders: after a chat with someone goes quiet, the AI notes what is worth remembering about them
/// (an exam on Friday, a job they're levelling, a house they're decorating). When they message you again, you're reminded
/// to follow up. Kept in friend-memory.json on your PC. Off until you turn it on. Nothing is sent to chat for you.
/// </summary>
public sealed partial class Plugin
{
    private readonly object friendGate = new();
    private Dictionary<string, FriendEntry> friends = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> friendActivity = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Reminders put off with "Not now" and reminders already shown in the game chat, for this session.</summary>
    private readonly HashSet<string> friendSnoozed = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> friendNudged = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool friendLearning;
    /// <summary>Goes up when a whole person, or everyone, is forgotten. Guarded by friendGate.</summary>
    private int friendForgets;
    private volatile string friendStatus = "";
    private long friendCheckedAt;
    private bool friendForgetArmed;

    private string FriendFile => Path.Combine(PluginInterface.GetPluginConfigDirectory(), "friend-memory.json");

    private void LoadFriends()
    {
        try
        {
            if (!File.Exists(FriendFile)) return;
            var loaded = JsonSerializer.Deserialize<Dictionary<string, FriendEntry>>(File.ReadAllText(FriendFile));
            if (loaded != null) friends = new Dictionary<string, FriendEntry>(loaded, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e)
        {
            Log.Warning(e, "Could not read the friend memory");
        }
    }

    private void SaveFriends()
    {
        try
        {
            string json;
            lock (friendGate) json = JsonSerializer.Serialize(friends, new JsonSerializerOptions { WriteIndented = true });
            var temp = FriendFile + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, FriendFile, true);
        }
        catch (Exception e)
        {
            Log.Warning(e, "Could not save the friend memory");
        }
    }

    private FriendEntry? FriendFor(string key)
    {
        lock (friendGate) return friends.GetValueOrDefault(key);
    }

    private static string FactId(string key, FriendFact fact) => key + "|" + fact.Fact;

    /// <summary>The reminders for this friend that are due and not put off this session.</summary>
    private List<FriendFact> FriendNudges(string key) =>
        config.FriendMemory ? FriendMemory.DueNow(FriendFor(key), DateTime.Now).Where(f => !friendSnoozed.Contains(FactId(key, f))).ToList() : [];

    /// <summary>What reply drafts for this person are told about them.</summary>
    private string FriendContext(string key) => config.FriendMemory ? FriendMemory.ForReplies(FriendFor(key)) : "";

    /// <summary>Called for every tell: notes the chat for learning later, and reminds you when they write.</summary>
    private void NoteFriendMessage(string key, bool mine, string name)
    {
        if (!config.FriendMemory) return;
        lock (friendGate) friendActivity[key] = Environment.TickCount64;
        if (mine || !config.FriendNudgeInChat) return;

        foreach (var fact in FriendNudges(key))
        {
            if (!friendNudged.Add(FactId(key, fact))) continue;
            ChatGui.Print($"Remember: {fact.Fact} You could ask: \"{fact.Ask}\"", $"Grammar Chat - {name}");
            break;
        }
    }

    /// <summary>On the game thread, every half minute: learns from one chat that has gone quiet.</summary>
    private void FriendStep()
    {
        if (!config.FriendMemory || friendLearning) return;
        var now = Environment.TickCount64;
        if (now - friendCheckedAt < 30_000) return;
        friendCheckedAt = now;
        if (!Ai.Ready(config)) return;

        string? key;
        var quiet = Math.Clamp(config.FriendQuietMinutes, 1, 120) * 60_000L;
        lock (friendGate)
        {
            key = friendActivity.Where(a => now - a.Value > quiet).Select(a => a.Key).FirstOrDefault();
            if (key != null) friendActivity.Remove(key);
        }

        if (key != null) LearnFriend(key, false);
    }

    /// <summary>Reads the new part of a chat with this friend and has the AI update what is remembered.</summary>
    private void LearnFriend(string key, bool byHand)
    {
        if (friendLearning) return;
        friendLearning = true;
        var name = ContactLabel(key);
        friendStatus = $"Reading your chat with {name}...";
        _ = Task.Run(async () =>
        {
            try
            {
                int forgets;
                lock (friendGate) forgets = friendForgets;
                var entry = FriendFor(key) ?? new FriendEntry();
                var all = history.AllEntries(p => string.Equals(p, key, StringComparison.OrdinalIgnoreCase), unload.Token).Select(e => e.Entry).ToList();
                var fresh = all.Where(e => string.CompareOrdinal(e.Time, entry.LearnedUpTo) > 0).ToList();
                if (byHand && fresh.Count == 0) fresh = all;
                fresh = fresh.TakeLast(FriendMemory.MaxLines).ToList();

                if (fresh.Count(e => !e.Mine) < (byHand ? 1 : 2))
                {
                    friendStatus = byHand ? $"Nothing from {name} in the chat log to learn from." : "";
                    return;
                }

                List<string> known;
                lock (friendGate) known = entry.Facts.Select(f => f.Fact).ToList();
                var reply = await Ai.RememberAsync(http, config, FriendMemory.System(name, DateTime.Now),
                    FriendMemory.Input(name, entry.Facts, fresh), unload.Token).ConfigureAwait(false);
                var facts = FriendMemory.Parse(reply, entry.Facts, DateTime.Now);
                if (facts == null)
                {
                    friendStatus = "The AI's answer couldn't be read, so nothing changed.";
                    return;
                }

                // Something you told it to forget while it was reading stays forgotten.
                lock (friendGate)
                {
                    var left = friends.GetValueOrDefault(key)?.Facts ?? [];
                    var forgotten = known.Where(k => left.All(c => c.Fact != k)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    facts.RemoveAll(f => forgotten.Contains(f.Fact));
                    // The same goes for a whole person.
                    if (forgets != friendForgets) { friendStatus = ""; return; }
                    friends[key] = new FriendEntry { Facts = facts, LearnedUpTo = fresh[^1].Time };
                }

                SaveFriends();
                friendStatus = facts.Count == 0 ? $"Nothing worth remembering about {name} yet." : $"Remembering {facts.Count} thing{(facts.Count == 1 ? "" : "s")} about {name}.";
            }
            catch (Exception e) when (!unload.IsCancellationRequested)
            {
                Log.Warning(e, "Could not update the friend memory");
                friendStatus = $"Couldn't update the memory: {e.Message}";
            }
            finally
            {
                friendLearning = false;
            }
        });
    }

    private void MarkFriendDone(string key, FriendFact fact)
    {
        lock (friendGate) fact.Done = true;
        SaveFriends();
    }

    private void ForgetFriendFact(string key, FriendFact fact)
    {
        lock (friendGate)
        {
            if (friends.TryGetValue(key, out var entry)) entry.Facts.Remove(fact);
        }

        SaveFriends();
    }

    // ---- Drawing -------------------------------------------------------------------------------------------------

    /// <summary>A reminder line at the top of a messenger window, with "Ask", "Done" and "Not now".</summary>
    private void DrawFriendNudge(Conversation convo)
    {
        if (convo.Channel != null) return;
        var nudges = FriendNudges(convo.Key);
        if (nudges.Count == 0) return;
        var fact = nudges[0];

        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Cyan);
        ImGui.TextUnformatted("Remember:");
        ImGui.PopStyleColor();
        ImGui.SameLine();
        ImGui.TextUnformatted(Short(fact.Fact));
        if (ImGui.IsItemHovered())
            Theme.Tip($"{fact.Fact}\nYou could ask: \"{fact.Ask}\"" + (nudges.Count > 1 ? $"\n({nudges.Count - 1} more after this one)" : ""));

        ImGui.SameLine();
        if (Theme.Quiet($"Ask##fask{convo.Key}"))
        {
            // Only followed up on when it went into the box.
            if (SetMessengerText(convo, convo.Input.Length == 0 ? fact.Ask : convo.Input.TrimEnd() + " " + fact.Ask)) MarkFriendDone(convo.Key, fact);
        }

        if (ImGui.IsItemHovered()) Theme.Tip($"Put \"{fact.Ask}\" in the message box (not sent)");
        ImGui.SameLine();
        if (Theme.Quiet($"Done##fdone{convo.Key}")) MarkFriendDone(convo.Key, fact);
        if (ImGui.IsItemHovered()) Theme.Tip("Already followed up: don't remind me again");
        ImGui.SameLine();
        if (Theme.Quiet($"Not now##fsnooze{convo.Key}")) friendSnoozed.Add(FactId(convo.Key, fact));
    }

    /// <summary>"What I remember" in the history browser, for the open contact.</summary>
    private void DrawFriendMemory(string key)
    {
        if (ChatChannel.ByKey(key) != null) return;
        var entry = FriendFor(key);
        if (!config.FriendMemory && entry is not { Facts.Count: > 0 }) return;

        ImGui.Spacing();
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Cyan);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("What I remember");
        ImGui.PopStyleColor();
        ImGui.SameLine();
        ImGui.BeginDisabled(friendLearning || !config.FriendMemory || !Ai.Ready(config));
        if (Theme.Quiet(friendLearning ? "Reading...##flearn" : "Learn from this chat now##flearn")) LearnFriend(key, true);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered()) Theme.Tip("Have the AI read the newest part of this chat and update what is remembered");

        var facts = entry?.Facts.ToList() ?? [];
        if (facts.Count == 0) Theme.Hint("Nothing yet. It learns after a chat goes quiet, or when you press the button.");
        // A long list scrolls in its own space, so the conversation below keeps its room.
        var row = ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.Y;
        if (facts.Count > 0 && ImGui.BeginChild("##facts", new Vector2(0, row * Math.Min(3, facts.Count) - ImGui.GetStyle().ItemSpacing.Y), false))
        foreach (var fact in facts)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.PushStyleColor(ImGuiCol.Text, fact.Done ? Theme.Dim : Theme.Bright);
            var buttons = ImGui.CalcTextSize("DoneForget").X + ImGui.GetStyle().FramePadding.X * 4 + ImGui.GetStyle().ItemSpacing.X * 2;
            ImGui.TextUnformatted(Fitted($"- {fact.Fact}" + (fact.Due.Length > 0 ? $"  ({fact.Due})" : ""), ImGui.GetContentRegionAvail().X - buttons));
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
                Theme.Tip(fact.Fact + (fact.Ask.Length > 0 ? $"\nYou could ask: \"{fact.Ask}\"" : "") + $"\nNoted {fact.Noted}" + (fact.Done ? ", followed up" : ""));
            ImGui.SameLine();
            if (!fact.Done && Theme.Quiet($"Done##fd{fact.GetHashCode()}")) MarkFriendDone(key, fact);
            if (!fact.Done) ImGui.SameLine();
            if (Theme.Quiet($"Forget##ff{fact.GetHashCode()}")) ForgetFriendFact(key, fact);
        }

        if (facts.Count > 0) ImGui.EndChild();
        if (friendStatus.Length > 0) Theme.Hint(friendStatus);
    }

    private bool DrawFriendSettings()
    {
        var changed = false;
        Heading("Friend memory");
        var on = config.FriendMemory;
        if (ImGui.Checkbox("Remember what matters to my friends, and remind me", ref on)) { config.FriendMemory = on; changed = true; }
        Theme.Hint($"After a chat in tells goes quiet, your Reply model reads the new lines and keeps a short list about that friend " +
                   "(an exam on Friday, a job they're levelling...). When they message you again, a reminder shows in their messenger window, " +
                   "and reply drafts can bring it up. The list stays on your PC. Needs the chat logs on; each update costs a little credit.");
        ImGui.BeginDisabled(!config.FriendMemory);
        var chat = config.FriendNudgeInChat;
        if (ImGui.Checkbox("Also remind me in the game chat when they write (only you see it)", ref chat)) { config.FriendNudgeInChat = chat; changed = true; }
        var minutes = config.FriendQuietMinutes;
        if (ImGui.SliderInt("Quiet minutes first", ref minutes, 3, 60)) { config.FriendQuietMinutes = Math.Clamp(minutes, 3, 60); changed = true; }
        int count;
        lock (friendGate) count = friends.Count(f => f.Value.Facts.Count > 0);
        Theme.Hint($"Remembering things about {count} friend{(count == 1 ? "" : "s")}. See and edit them in the history browser." +
                   (friendStatus.Length > 0 ? $" {friendStatus}" : ""));
        ImGui.EndDisabled();

        if (Theme.Quiet(friendForgetArmed ? "Click again to forget everything##fforget" : "Forget everything##fforget"))
        {
            if (friendForgetArmed)
            {
                lock (friendGate) { friends.Clear(); friendForgets++; }
                SaveFriends();
                friendStatus = "Everything was forgotten.";
            }

            friendForgetArmed = !friendForgetArmed;
        }

        return changed;
    }
}
