using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.IoC;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace GrammarChat;

/// <summary>
/// Three smart extras, all off until you turn them on: replies in your own voice, replies that know what you are doing in
/// the game, and questions answered from your chat logs. Nothing here sends anything to chat.
/// </summary>
public sealed partial class Plugin
{
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPartyList PartyList { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IDutyState DutyState { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;

    // What the model is told is read on the game thread (or a background thread) ahead of time, so asking never waits for it.
    private volatile string gameInfo = "";
    private long gameInfoAt;
    private volatile List<string> voiceMine = [];
    private volatile string voiceProfile = "";
    private volatile bool voiceLoading;
    private bool voiceEverLoaded;
    private long voiceAt;

    private void StartSmart()
    {
        Ai.ReplyExtra = ReplyExtra;
        Ai.GrammarExtra = GrammarExtra;
    }

    private void StopSmart()
    {
        Ai.ReplyExtra = null;
        Ai.GrammarExtra = null;
        askCancel?.Cancel();
        StopVoice();
    }

    /// <summary>Called every frame on the game thread. Does work only for what is turned on.</summary>
    private void SmartStep()
    {
        var now = Environment.TickCount64;
        if (config.GameAware && now - gameInfoAt > 2000)
        {
            gameInfoAt = now;
            gameInfo = BuildGameContext();
        }

        if ((config.VoiceReplies || config.VoiceGrammar) && !voiceLoading && (!voiceEverLoaded || now - voiceAt > 300_000)) RefreshVoice();
    }

    private string ReplyExtra()
    {
        var parts = new List<string>();
        if (config.VoiceReplies && VoiceText(false) is { Length: > 0 } voice) parts.Add(voice);
        if (config.GameAware && gameInfo.Length > 0) parts.Add(gameInfo);
        return string.Join("\n\n", parts);
    }

    private string GrammarExtra() => config.VoiceGrammar ? VoiceText(true) : "";

    private string VoiceText(bool grammar)
    {
        var mine = voiceMine;
        var examples = Voice.Pick(mine, Math.Clamp(config.VoiceExamples, 4, 30));
        return grammar ? Voice.ForGrammar(examples, voiceProfile) : Voice.ForReplies(examples, voiceProfile);
    }

    /// <summary>Reads your own messages from the logs, in the background.</summary>
    private void RefreshVoice()
    {
        if (voiceLoading) return;
        voiceLoading = true;
        _ = Task.Run(() =>
        {
            try
            {
                var mine = history.MyLines(300, 800);
                voiceMine = mine;
                voiceProfile = Voice.Profile(mine.TakeLast(400).ToList());
            }
            catch (Exception e)
            {
                Log.Warning(e, "Could not learn your writing style from the logs");
            }
            finally
            {
                voiceEverLoaded = true;
                voiceAt = Environment.TickCount64;
                voiceLoading = false;
            }
        });
    }

    // ---- Game-aware context ----------------------------------------------------------------------------------

    /// <summary>What is going on in the game, as text for the model. Must run on the game thread. Empty when logged out.</summary>
    private string BuildGameContext()
    {
        var facts = new List<string>();
        try
        {
            if (!ClientState.IsLoggedIn || !PlayerState.IsLoaded) return "";

            if (PlayerState.ClassJob.ValueNullable is { } job)
            {
                var level = PlayerState.Level;
                var synced = PlayerState.IsLevelSynced && PlayerState.EffectiveLevel != level ? $", level-synced to {PlayerState.EffectiveLevel}" : "";
                facts.Add($"My job: {job.Name} ({job.Abbreviation}), level {level}{synced}.");
            }

            if (PlayerState.CurrentWorld.ValueNullable is { } world) facts.Add($"My world: {world.Name}.");

            var territory = DataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(ClientState.TerritoryType);
            if (territory is { } t && t.PlaceName.ValueNullable is { } place && place.Name.ToString() is { Length: > 0 } zone)
                facts.Add($"Where I am: {zone}.");

            var doing = new List<string>();
            if (Condition[ConditionFlag.BoundByDuty])
            {
                var duty = DutyState.ContentFinderCondition.ValueNullable is { } d ? d.Name.ToString() : "";
                doing.Add(duty.Length > 0 ? $"inside the duty \"{duty}\"" + (DutyState.IsDutyStarted ? " (it has started)" : " (it has not started yet)") : "inside a duty");
            }

            if (Condition[ConditionFlag.InCombat]) doing.Add("in combat");
            if (Condition[ConditionFlag.InDutyQueue] || Condition[ConditionFlag.WaitingForDutyFinder]) doing.Add("waiting in the duty queue");
            if (Condition[ConditionFlag.Crafting]) doing.Add("crafting");
            if (Condition[ConditionFlag.Gathering]) doing.Add("gathering");
            if (Condition[ConditionFlag.Fishing]) doing.Add("fishing");
            if (Condition[ConditionFlag.Performing]) doing.Add("performing music");
            if (Condition[ConditionFlag.WatchingCutscene] || Condition[ConditionFlag.OccupiedInCutSceneEvent]) doing.Add("watching a cutscene");
            if (Condition[ConditionFlag.InDeepDungeon]) doing.Add("in a deep dungeon");
            if (Condition[ConditionFlag.RolePlaying]) doing.Add("roleplaying");
            if (Condition[ConditionFlag.Mounted]) doing.Add("mounted");
            if (PlayerState.IsAwayFromKeyboard) doing.Add("marked as away");
            facts.Add(doing.Count > 0 ? "Right now I am " + string.Join(", ", doing) + "." : "Right now I am not busy with anything special.");

            if (config.GameParty && PartyList.Length > 1)
            {
                var jobs = new List<string>();
                for (var i = 0; i < PartyList.Length; i++)
                {
                    if (PartyList[i] is { } member && member.ClassJob.ValueNullable is { } memberJob) jobs.Add(memberJob.Abbreviation.ToString());
                }

                facts.Add($"My party has {PartyList.Length} people{(PartyList.IsAlliance ? " (an alliance raid)" : "")}" + (jobs.Count > 0 ? $": {string.Join(", ", jobs)}." : "."));
            }
        }
        catch (Exception e)
        {
            // The game can be in the middle of loading. Whatever was read so far is still used.
            Log.Debug(e, "Could not read everything about the game state");
        }

        if (facts.Count == 0) return "";
        facts.Add($"My local time: {DateTime.Now:dddd HH:mm}.");
        return "What is going on in my game right now, read from my game client. Use it only when it helps the reply, " +
               "never add details that are not listed here, and do not recite it:\n" + string.Join('\n', facts.Select(f => "- " + f));
    }

    // ---- Settings tab ----------------------------------------------------------------------------------------

    private bool DrawSmartTab()
    {
        var changed = false;

        Heading("Sounds like me");
        Theme.Hint("Uses a few of your own past messages from the chat logs, and habits worked out from them, so replies read like you wrote them. " +
                   "Those messages are sent to the model with each request, so this is off until you turn it on.");
        var voiceReplies = config.VoiceReplies;
        if (ImGui.Checkbox("Replies sound like me", ref voiceReplies)) { config.VoiceReplies = voiceReplies; changed = true; }
        var voiceGrammar = config.VoiceGrammar;
        if (ImGui.Checkbox("Grammar checks keep my own voice", ref voiceGrammar)) { config.VoiceGrammar = voiceGrammar; changed = true; }
        var examples = config.VoiceExamples;
        if (ImGui.SliderInt("Example messages", ref examples, 4, 30)) { config.VoiceExamples = Math.Clamp(examples, 4, 30); changed = true; }
        Theme.Hint(voiceLoading ? "Reading your logs..." : voiceEverLoaded
            ? $"Learned from {voiceMine.Count:N0} of your messages. Needs the chat logs to be on."
            : "Turn it on to learn from your logs.");
        if (ImGui.SmallButton("Learn again now##voice")) RefreshVoice();
        if (ImGui.CollapsingHeader("See what is sent for replies##voice"))
        {
            var shown = VoiceText(false);
            if (shown.Length == 0) shown = "Nothing yet: it needs some of your messages in the chat logs.";
            ImGui.InputTextMultiline("##voiceshown", ref shown, MaxPromptBytes, new Vector2(-1, 170), ImGuiInputTextFlags.ReadOnly);
        }

        Heading("Game-aware replies");
        Theme.Hint("Tells the reply your job and level, where you are, what you are doing (in a duty, in combat, crafting...) and your party's jobs, " +
                   "so a reply can say true things like \"in a duty, back in 10\". It is read from your game and sent to the model with each reply request, so this is off until you turn it on.");
        var gameAware = config.GameAware;
        if (ImGui.Checkbox("Replies know what I am doing in the game", ref gameAware))
        {
            config.GameAware = gameAware;
            gameInfoAt = 0;
            changed = true;
        }

        var party = config.GameParty;
        ImGui.BeginDisabled(!config.GameAware);
        if (ImGui.Checkbox("Include my party's jobs", ref party)) { config.GameParty = party; gameInfoAt = 0; changed = true; }
        ImGui.EndDisabled();
        if (ImGui.CollapsingHeader("See what is sent##game"))
        {
            var shown = config.GameAware ? gameInfo : "Turn it on to see it.";
            if (shown.Length == 0) shown = "Nothing to send yet (not logged in).";
            ImGui.InputTextMultiline("##gameshown", ref shown, MaxPromptBytes, new Vector2(-1, 150), ImGuiInputTextFlags.ReadOnly);
        }

        changed |= DrawVoiceSettings();
        changed |= DrawFriendSettings();

        Heading("Ask your logs");
        Theme.Hint("In the history browser, \"Ask the AI\" answers a question from one person's log or from every log, and shows the lines it used. " +
                   "It sends the matching messages with your question, only when you press Ask.");
        var maxChars = config.AskMaxChars;
        if (ImGui.SliderInt("Most text sent with a question", ref maxChars, 5000, 120000)) { config.AskMaxChars = Math.Clamp(maxChars, 5000, 120000); changed = true; }
        Theme.Hint($"About {config.AskMaxChars / 4:N0} tokens at most. Longer logs are cut down to the lines that match your question, plus the newest ones.");
        if (Theme.Chip("Open the history browser##smart")) OpenHistory();
        return changed;
    }

    // ---- Ask your logs (history browser) ---------------------------------------------------------------------

    private bool askOpen;
    private string askQuestion = "";
    private bool askEveryone;
    private volatile bool askRunning;
    private string askStatus = "";
    private string askAnswer = "";
    private List<AskLine> askCited = [];
    private CancellationTokenSource? askCancel;

    private void RunAsk()
    {
        var question = askQuestion.Trim();
        if (question.Length == 0) { askStatus = "Type a question first."; return; }
        if (!Ai.Ready(config)) { askStatus = "Set up the AI in the Connection tab first."; return; }

        var key = historyKey;
        var everyone = askEveryone || key == null;
        var showChannels = config.Messenger.HistoryShowChannels;
        var maxChars = config.AskMaxChars;
        askCancel?.Cancel();
        var cancel = askCancel = CancellationTokenSource.CreateLinkedTokenSource(unload.Token);
        askRunning = true;
        askAnswer = "";
        askCited = [];
        askStatus = "Reading the logs...";
        _ = Task.Run(async () =>
        {
            try
            {
                var all = everyone
                    ? history.AllEntries(p => showChannels || ChatChannel.ByKey(p) == null, cancel.Token)
                    : history.AllEntries(p => string.Equals(p, key, StringComparison.OrdinalIgnoreCase), cancel.Token);
                if (all.Count == 0) { askStatus = "There is nothing in the log to ask about."; return; }

                var lines = LogAsk.Select(all, LogAsk.Keywords(question), maxChars, everyone);
                var log = string.Join('\n', lines.Select(l => LogAsk.Format(l, everyone)));
                askStatus = $"Asking with {lines.Count:N0} of {all.Count:N0} messages...";
                var answer = await Ai.AskAsync(http, config, question, log, everyone, cancel.Token).ConfigureAwait(false);
                if (cancel.IsCancellationRequested) return;
                askAnswer = answer;
                askCited = LogAsk.Citations(answer, lines);
                askStatus = $"Answered from {lines.Count:N0} of {all.Count:N0} messages.";
            }
            catch (OperationCanceledException)
            {
                // A newer question replaced this one, or the plugin is unloading.
            }
            catch (Exception e) when (!cancel.IsCancellationRequested)
            {
                Log.Warning(e, "Could not answer the question about the logs");
                askStatus = $"Could not answer: {e.Message}";
            }
            finally
            {
                if (askCancel == cancel) askRunning = false;
            }
        });
    }

    private void DrawAskPanel()
    {
        var settings = config.Messenger;
        if (historyKey == null) askEveryone = true;

        var submit = false;
        ImGui.SetNextItemWidth(Math.Max(200f, ImGui.GetContentRegionAvail().X - 330f));
        submit |= ImGui.InputTextWithHint("##askQuestion", "Ask a question, e.g. what time did Aya say raid was?", ref askQuestion, 300, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        ImGui.BeginDisabled(historyKey == null);
        var everyone = askEveryone;
        if (ImGui.Checkbox("Every conversation##askAll", ref everyone)) askEveryone = everyone;
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Off: only the conversation open below. On: all your logs.");
        ImGui.SameLine();
        if (ImGui.SmallButton(askRunning ? "Asking...##askGo" : "Ask##askGo")) submit = true;
        if (submit && !askRunning) RunAsk();

        if (askStatus.Length > 0) Theme.Hint(askStatus);
        if (askAnswer.Length == 0) return;

        var height = Math.Clamp(askCited.Count * (ImGui.GetTextLineHeight() + 6f) + 90f, 110f, Math.Max(150f, ImGui.GetContentRegionAvail().Y * 0.45f));
        if (!ImGui.BeginChild("##askAnswer", new Vector2(0, height), true))
        {
            ImGui.EndChild();
            return;
        }

        ImGui.TextWrapped(askAnswer);
        if (askCited.Count > 0)
        {
            ImGui.Spacing();
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
            ImGui.TextUnformatted("Lines it used (click to open that day)");
            ImGui.PopStyleColor();
            for (var i = 0; i < askCited.Count; i++)
            {
                var cited = askCited[i];
                var who = cited.Entry.Mine ? MyDisplayName(settings) : cited.Entry.Speaker;
                var text = cited.Entry.Text.Length <= 100 ? cited.Entry.Text : cited.Entry.Text[..97] + "...";
                var line = $"#{cited.Number}  {DateOf(cited.Entry.Time)} {Clock(cited.Entry.Time, settings)}   {ContactLabel(cited.Player)}   {who}: {text}";
                if (ImGui.Selectable($"{line}##cite{i}")) OpenCited(cited);
            }
        }

        ImGui.EndChild();
    }

    private void OpenCited(AskLine cited)
    {
        SelectContact(cited.Player);
        var day = DateOf(cited.Entry.Time);
        if (viewerDays.Any(d => d.Date == day)) viewerDay = day;
        ApplyViewerFilter();
    }
}
