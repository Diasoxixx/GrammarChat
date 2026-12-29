using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Chat;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace GrammarChat;

public sealed partial class Plugin : IDalamudPlugin
{
    private const int MaxChatBytes = 500;
    private const int MaxPromptBytes = 16000;

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager Commands { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IContextMenu ContextMenu { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private readonly Configuration config;
    private readonly ChatBar chatBar;
    // The timeout is set in Connection and applied per request in Net.
    private readonly HttpClient http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly CancellationTokenSource unload = new();

    private bool open;
    private bool busy;
    private string status = "";
    private Result? result;
    private string prefix = "";
    private bool fromChatBar;
    private string? popupFor;
    private Vector2 popupAt;

    private const string PartyKey = "Party";
    private (string Target, string Text)? lastMessage;
    private readonly Dictionary<string, int> myMessages = new();
    private readonly Dictionary<string, string> partyLines = new(); // Latest party message per speaker.
    private readonly ChatHistory history;
    private string logPlayer = "";
    private int logCount;
    private bool confirmDelete;
    private readonly UsageTracker usage;
    private string newPreset = "";
    private string newReplyPreset = "";
    private string? draft;
    private Autocorrect? autocorrect;
    private string autocorrectState = "Type in the chat bar to see it work.";
    private string shortcutText = "";
    private Dictionary<string, string> shortcuts = new();
    private (string Target, string Said)? asking;
    private string instruction = "";
    private bool focusAsk;

    private string lastSeen = "";
    private string lastChecked = "";
    private long changedAt;

    // The check that is running for the chat bar or the window. Null while a reply is drafted instead.
    private CancellationTokenSource? checkCancel;
    private bool checkQuiet;

    public Plugin()
    {
        var saved = PluginInterface.GetPluginConfig() as Configuration;
        config = saved ?? new Configuration();
        StartNews(saved == null);
        chatBar = new ChatBar(GameGui);
        if (config.Migrate()) PluginInterface.SavePluginConfig(config);
        Theme.Configure(config.Look);
        Presets.Ensure(config);
        ReplyStyles.Ensure(config);
        usage = new UsageTracker(Path.Combine(PluginInterface.GetPluginConfigDirectory(), "usage.json"));
        Ai.Responded = usage.Record;
        StartSmart();
        history = new ChatHistory(Path.Combine(PluginInterface.GetPluginConfigDirectory(), "logs"))
        {
            WriteFailed = e => Log.Warning(e, "Could not write the chat log"),
        };
        LoadFriends();

        Commands.AddHandler("/grammar", new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Grammar Chat. /grammar <text> checks it. /grammar style <name> switches style.",
        });
        Commands.AddHandler("/gim", new CommandInfo(OnMessengerCommand)
        {
            HelpMessage = "Open a Grammar Chat messenger window. /gim Name Surname@World, or /gim party, say, fc, ls1...",
        });
        RestoreOpenConversations();
        PluginInterface.UiBuilder.Draw += Draw;
        PluginInterface.UiBuilder.OpenMainUi += Open;
        PluginInterface.UiBuilder.OpenConfigUi += Open;
        Framework.Update += OnUpdate;
        ChatGui.ChatMessage += OnChatMessage;
        ContextMenu.OnMenuOpened += OnMenuOpened;
    }

    public void Dispose()
    {
        Framework.Update -= OnUpdate;
        ChatGui.ChatMessage -= OnChatMessage;
        ContextMenu.OnMenuOpened -= OnMenuOpened;
        PluginInterface.UiBuilder.Draw -= Draw;
        PluginInterface.UiBuilder.OpenMainUi -= Open;
        PluginInterface.UiBuilder.OpenConfigUi -= Open;
        Commands.RemoveHandler("/grammar");
        Commands.RemoveHandler("/gim");
        Ai.Responded = null;
        StopSmart();
        // A note typed in the last moment is still saved.
        FlushNote(true);
        SaveCardNote();
        searchCancel?.Cancel();
        unload.Cancel();
        http.Dispose();
        history.Dispose();
    }

    private void Open() => open = true;

    private void OnCommand(string command, string args)
    {
        if (args.StartsWith("style ", StringComparison.OrdinalIgnoreCase) && Presets.Select(config, args[6..].Trim()))
        {
            PluginInterface.SavePluginConfig(config);
            ChatGui.Print($"Grammar Chat style: {config.ActivePreset}");
            return;
        }

        if (args.StartsWith("replystyle ", StringComparison.OrdinalIgnoreCase) && ReplyStyles.SelectByName(config, args[11..]))
        {
            PluginInterface.SavePluginConfig(config);
            ChatGui.Print($"Grammar Chat reply style: {ReplyStyles.Label(config)}");
            return;
        }

        open = true;
        if (string.IsNullOrWhiteSpace(args)) return;
        showGrammarTab = true;
        StartCheck(args, false);
    }

    private (string Name, Action Step)[]? updateSteps;

    private void OnUpdate(IFramework framework)
    {
        foreach (var (name, step) in updateSteps ??=
                 [
                     ("Smart extras", SmartStep), ("Game text boxes", NativeStep), ("Game words", GuardStep), ("Friend memory", FriendStep),
                     ("Wrong chat warning", WrongChatStep), ("Reminders", StepReminders), ("Self-test", SelfTestStep), ("Game window", WindowStep),
                 ]) Safely(name, step);
        updateKeys.Update(config.Hotkeys, KeyDown, HotkeysEnabled);
        // Typing in another plugin's text box or a messenger window is handled while drawing those instead.
        var check = updateKeys.Pressed(HotkeyAction.Check) | Interlocked.Exchange(ref checkForUpdate, 0) == 1;
        if (check && !externalActive && !messengerInputActive && !CheckNativeBox()) CheckChatBar();
        if (updateKeys.Pressed(HotkeyAction.Reply) && !messengerInputActive && !externalActive) RequestReply();

        // The suggestion shortcuts for the chat bar's popup, while you are typing in the chat bar.
        var pick = updateKeys.PickPressed();
        if (pick >= 0 && fromChatBar && popupFor != null && result is { } shown && pick < shown.Options.Count
            && !externalActive && !messengerInputActive && chatBar.ReadTyping() != null)
            Apply(shown, shown.Options[pick]);

        // Keep the popup above the chat bar, and drop it once the message changes or is sent.
        if (popupFor != null && (chatBar.Read() ?? "") != popupFor) popupFor = null;
        if ((popupFor != null || draft != null) && chatBar.Position() is { } position) popupAt = position;

        if (config.AutocorrectTyping || config.CapitalizeFirstLetter) AutocorrectStep();

        // Live checks are opt-in. The public LanguageTool API forbids them; AI ones cost credit.
        var live = config.UseAi
            ? config.AutoCheckAi && Ai.Ready(config)
            : config.AutoCheck && !config.IsPublicServer;
        if (!live) return;
        var text = chatBar.Read() ?? "";
        if (text != lastSeen)
        {
            lastSeen = text;
            changedAt = Environment.TickCount64;
            // You kept typing, so the answer for the old text is no use any more.
            if (busy && checkQuiet && text != lastChecked) checkCancel?.Cancel();
        }
        else if (busy) return;
        else if (text.Length > 3 && text != lastChecked && Environment.TickCount64 - changedAt > (config.UseAi ? 1500 : 1200))
        {
            StartCheck(text, true, true);
        }
    }

    private void OnChatMessage(IHandleableChatMessage message)
    {
        var kind = message.LogKind;
        var party = kind is XivChatType.Party or XivChatType.CrossParty;
        var tell = kind is XivChatType.TellIncoming or XivChatType.TellOutgoing;
        var heardIn = ChatChannel.ByType(kind);
        if (tell || heardIn != null) chatHeard++;
        Safely("Hearing who speaks", () => HearForWrongChat(message, heardIn, tell));
        // Other channels only matter once you have opened a messenger window for them.
        var channel = party || tell || !config.Messenger.Enabled ? null : ChatChannel.ByType(kind);
        if (channel != null && !conversations.ContainsKey(channel.Key)) return;
        if (!party && !tell && channel == null) return;

        if (WhoSaid(message, party ? ChatChannel.ByKey(PartyKey) : channel) is not { } said) return;
        var (target, speaker, mine) = said;
        var text = message.Message.TextValue;
        if (party && !mine) partyLines[speaker] = text;

        // Find the window first, so its history is read before this message is written to the log.
        var convo = MessengerFor(target, tell, mine);

        // The messenger keeps its own history, so a window is never empty after a restart.
        var log = config.SaveTellLogs || (config.Messenger.Enabled && config.Messenger.KeepLogs && (tell || convo != null));
        if (log)
        {
            historyDirty = todayDirty = true;
            try { history.Add(target, mine ? ChatHistory.Me : speaker, text); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warning(e, "Could not write the chat log"); }
        }

        if (convo != null) AddToMessenger(convo, tell, mine, speaker, text, message);
        if (tell) NoteFriendMessage(target, mine, speaker);
        // Channel chat is for its window only. Replies and drafts are for tells and the party.
        if (channel != null) return;

        if (mine)
        {
            // You answered, so drafts for this conversation are out of date.
            myMessages[target] = myMessages.GetValueOrDefault(target) + 1;
            if (draft?.StartsWith(ReplyCommand(target), StringComparison.OrdinalIgnoreCase) == true) draft = null;
            return;
        }

        lastMessage = (target, party ? $"{speaker}: {text}" : text);
        draft = null;
        if (party ? config.DraftPartyReplies : config.DraftReplies) DraftReply(target);
    }

    /// <summary>The conversation a chat message belongs to and who said it. A null channel means a tell. Null when that can't be read.</summary>
    private static (string Target, string Speaker, bool Mine)? WhoSaid(IHandleableChatMessage message, ChatChannel? channel)
    {
        var player = message.Sender.Payloads.OfType<PlayerPayload>().FirstOrDefault();
        if (channel != null)
        {
            var speaker = player?.PlayerName ?? message.Sender.TextValue;
            var mine = PlayerState.CharacterName.Length > 0 && speaker.EndsWith(PlayerState.CharacterName, StringComparison.Ordinal);
            return (channel.Key, speaker, mine);
        }

        // On outgoing tells, "Sender" holds the player you are writing to.
        var world = player?.World.ValueNullable?.Name.ToString();
        if (player == null || string.IsNullOrEmpty(world)) return null;
        return ($"{player.PlayerName}@{world}", player.PlayerName, message.LogKind == XivChatType.TellOutgoing);
    }

    private void OnMenuOpened(IMenuOpenedArgs args)
    {
        // Only real players have a home world that players can be on, so NPCs and objects are skipped.
        if (args.Target is not MenuTargetDefault person || string.IsNullOrEmpty(person.TargetName)) return;
        if (person.TargetHomeWorld.ValueNullable is not { IsPublic: true } world) return;
        if (person.TargetName == PlayerState.CharacterName) return;

        var name = person.TargetName;
        var target = $"{name}@{world.Name}";
        args.AddMenuItem(new MenuItem
        {
            Name = "Reply to this person",
            PrefixChar = 'G',
            OnClicked = _ => ReplyTo(name, target),
        });
        if (config.Messenger.Enabled)
        {
            args.AddMenuItem(new MenuItem
            {
                Name = "Open in messenger",
                PrefixChar = 'G',
                OnClicked = _ => OpenConversation(target),
            });
        }

        // Only for people there is something to show about.
        if (NoteFor(target).Length > 0 || history.RecentPlayers().Contains(target, StringComparer.OrdinalIgnoreCase))
        {
            args.AddMenuItem(new MenuItem
            {
                Name = "Person card",
                PrefixChar = 'G',
                OnClicked = _ => OpenCard(target),
            });
        }
    }

    private void ReplyTo(string name, string target)
    {
        var said = partyLines.GetValueOrDefault(name, "");
        if (config.AskBeforeReply) Ask(target, said);
        else StartReply(target, said, "");
    }

    /// <summary>Replies to the latest tell or party message, asking how first if that is turned on.</summary>
    private void RequestReply(string? target = null)
    {
        var who = target ?? lastMessage?.Target;
        if (who != null && config.AskBeforeReply) Ask(who, "");
        else DraftReply(who);
    }

    private void StartReply(string target, string said, string instruction)
    {
        var hasHistory = (LogsUsable(target) && config.HistoryMessages > 0 && history.Count(target) > 0)
                         || (lastMessage is { } last && last.Target == target)
                         || said.Length > 0;
        if (hasHistory || instruction.Length > 0)
        {
            DraftReply(target, said, instruction);
            return;
        }

        // Nothing to answer yet: start the tell and let you type it.
        var command = ReplyCommand(target);
        popupFor = chatBar.Read() ?? "";
        popupAt = chatBar.Position() ?? popupAt;
        fromChatBar = true;
        result = null;
        if (popupFor == "") WriteToChatBar(command);
        else
        {
            draft = command;
            status = "Your chat bar has text. Click to replace it:";
        }
    }

    /// <summary>True when this conversation is being logged: by the chat logs setting, or by the messenger for tells.</summary>
    private bool LogsUsable(string target) =>
        config.SaveTellLogs || (config.Messenger.Enabled && config.Messenger.KeepLogs && target.Contains('@'));

    private static string ReplyCommand(string target) => ChatChannel.ByKey(target) is { } channel ? channel.Command + " " : $"/tell {target} ";

    private void DraftReply(string? target = null, string said = "", string instruction = "")
    {
        if (busy) return;
        popupFor = chatBar.Read() ?? "";
        popupAt = chatBar.Position() ?? popupAt;
        fromChatBar = true;
        result = null;
        var who = target ?? lastMessage?.Target;
        if (who == null)
        {
            status = "No tell or party message received yet.";
            return;
        }

        var transcript = LogsUsable(who) && config.HistoryMessages > 0
            ? history.Transcript(who, config.HistoryMessages)
            : "";
        var latest = lastMessage is { } last && last.Target == who ? last.Text : "";
        // With no tells from this person, answer what they last said in party chat.
        if (transcript.Length == 0 && latest.Length == 0 && said.Length > 0) latest = $"(said in party chat) {said}";
        if (transcript.Length == 0 && latest.Length == 0 && instruction.Length == 0)
        {
            status = "Nothing to reply to yet.";
            return;
        }

        var place = who == PartyKey ? "This is party chat. Each message from others starts with the speaker's name.\n" : "";
        var request = place + (transcript.Length == 0
            ? latest
            : $"Conversation so far (oldest first). It is context only.\n{transcript}\n\nWrite my next message.");
        if (transcript.Length == 0 && latest.Length == 0) request = "Write a new message from me to this player.";
        if (who != PartyKey) request += FriendContext(who);
        if (instruction.Length > 0) request += $"\n\nMy instruction for this reply, which you must follow: {instruction}";
        var answeredBefore = myMessages.GetValueOrDefault(who);
        var label = who == PartyKey ? "the party" : who;

        busy = true;
        draft = null;
        status = $"Drafting a reply to {label}...";
        _ = Task.Run(async () =>
        {
            try
            {
                var reply = await Ai.ReplyAsync(http, config, request, MaxChatBytes - Encoding.UTF8.GetByteCount(ReplyCommand(who)), unload.Token);
                await Framework.RunOnFrameworkThread(() =>
                {
                    // You answered while the model was working.
                    if (myMessages.GetValueOrDefault(who) != answeredBefore) { status = ""; popupFor = null; return; }
                    var full = ReplyCommand(who) + reply;
                    status = "";
                    if (Encoding.UTF8.GetByteCount(full) > MaxChatBytes) status = "The drafted reply was too long.";
                    else if (chatBar.Read() == "") WriteToChatBar(full);
                    else
                    {
                        // Never overwrite what you are typing: offer it instead.
                        draft = full;
                        status = "Your chat bar has text. Click to replace it:";
                    }
                });
            }
            catch (Exception e) when (!unload.IsCancellationRequested)
            {
                Log.Warning(e, "Reply draft failed");
                status = $"Reply failed: {e.Message}";
                _ = Framework.RunOnFrameworkThread(() => { popupFor = chatBar.Read() ?? ""; });
            }
            finally
            {
                busy = false;
            }
        });
    }

    private void WriteToChatBar(string full)
    {
        lastSeen = lastChecked = full;
        result = null;
        popupFor = null;
        draft = null;
        chatBar.Unfocus();
        // Write a couple of frames later, after the game has let go of its old copy.
        _ = Framework.RunOnTick(() => { chatBar.Write(full); }, delayTicks: 2);
    }

    private void AutocorrectStep()
    {
        // Never send keys unless you are typing in the chat bar of the focused game.
        autocorrect ??= LoadAutocorrect();
        if (!GameFocused()) { autocorrectState = "The game window is not focused."; return; }
        if (KeyDown(0x11) || KeyDown(0x12)) return;
        if (chatBar.ReadTyping() is not { } text) { autocorrectState = "You are not typing in the chat bar."; return; }
        autocorrectState = "Ready. Typing in the chat bar is detected.";
        if (shortcutText != config.Shortcuts)
        {
            shortcutText = config.Shortcuts;
            shortcuts = AutocorrectOptions.ParseShortcuts(shortcutText);
        }

        var options = new AutocorrectOptions(config.IgnoredWords, shortcuts, config.AutocorrectCapitals, config.CapitalizeFirstLetter, config.AutocorrectTyping);
        if (autocorrect.Step(text, Environment.TickCount64, options) is { } fix) Keyboard.Send(fix);
    }

    private Autocorrect LoadAutocorrect()
    {
        var created = CreateAutocorrect();
        // Undoing a fix teaches it: the word joins your ignored words.
        created.Learned += LearnWord;
        return created;
    }

    /// <summary>Adds a word to your ignored words, so it is never fixed again.</summary>
    private void LearnWord(string word)
    {
        autocorrect?.Ignore(word);
        if (config.IgnoredWords.Split(',', StringSplitOptions.TrimEntries).Contains(word, StringComparer.OrdinalIgnoreCase)) return;
        var known = config.IgnoredWords.TrimEnd().TrimEnd(',');
        config.IgnoredWords = (known.Length > 0 ? known + ", " : "") + word.ToLowerInvariant();
        PluginInterface.SavePluginConfig(config);
    }

    private static Autocorrect CreateAutocorrect()
    {
        using var stream = typeof(Plugin).Assembly.GetManifestResourceStream("words.txt")!;
        using var reader = new StreamReader(stream);
        return new Autocorrect(reader.ReadToEnd().Split('\n', StringSplitOptions.TrimEntries));
    }

    private void CheckChatBar()
    {
        if (busy && checkCancel == null) return; // A reply is being drafted.
        var text = chatBar.Read();
        if (string.IsNullOrWhiteSpace(text))
        {
            result = null;
            fromChatBar = true;
            popupFor = text ?? "";
            popupAt = chatBar.Position() ?? popupAt;
            status = text == null ? "Can't read this text (auto-translate or item link?)." : "The chat bar is empty.";
            return;
        }

        if (text == lastChecked && checkQuiet)
        {
            // The live check already has this text: show what it found (or is finding) instead of paying for it twice.
            if (busy || (popupFor == null && result is { } known && prefix + known.Original == text))
            {
                checkQuiet = false;
                fromChatBar = true;
                popupFor = text;
                popupAt = chatBar.Position() ?? popupAt;
                if (busy) status = "Checking...";
                return;
            }
        }

        StartCheck(text, true);
    }

    private void StartCheck(string input, bool isChatBar, bool quiet = false)
    {
        if (busy)
        {
            // The same text is already on its way. For new text, the old check is dropped.
            if (checkCancel == null || (input == lastChecked && !checkCancel.IsCancellationRequested)) return;
            checkCancel.Cancel();
        }

        lastChecked = input;
        result = null;
        fromChatBar = isChatBar;
        popupFor = isChatBar && !quiet ? input : null;
        popupAt = chatBar.Position() ?? popupAt;
        if (Grammar.Split(input) is not { } parts || string.IsNullOrWhiteSpace(parts.Body))
        {
            status = "Nothing to check in that command.";
            if (checkCancel == null) busy = false;
            return;
        }

        busy = true;
        checkQuiet = quiet;
        status = "Checking...";
        var cancel = checkCancel = CancellationTokenSource.CreateLinkedTokenSource(unload.Token);
        _ = Task.Run(async () =>
        {
            try
            {
                var checkedText = config.UseAi
                    ? await Ai.CheckAsync(http, config, parts.Body, cancel.Token)
                    : await Grammar.CheckAsync(http, config, parts.Body, cancel.Token);
                await Framework.RunOnFrameworkThread(() =>
                {
                    if (cancel.IsCancellationRequested) return;
                    prefix = parts.Prefix;
                    result = checkedText;
                    status = checkedText.Options.Count == 0 ? (checkedText.Note.Length > 0 ? checkedText.Note : "No problems found.") : checkedText.Note;
                    // Live checks stay silent unless there is something to fix.
                    if (checkQuiet && checkedText is { Correct: false, Options.Count: > 0 } && chatBar.Read() == input) popupFor = input;
                });
            }
            catch (Exception e) when (!cancel.IsCancellationRequested)
            {
                Log.Warning(e, "Grammar check failed");
                await Framework.RunOnFrameworkThread(() =>
                {
                    if (cancel.IsCancellationRequested) return;
                    status = $"Check failed: {e.Message}";
                    // Show live-check errors too, so they don't fail silently.
                    if (checkQuiet && chatBar.Read() == input) popupFor = input;
                });
            }
            catch (Exception) when (cancel.IsCancellationRequested)
            {
                // Replaced by a newer check, or the plugin is closing.
            }
            finally
            {
                if (!unload.IsCancellationRequested)
                {
                    await Framework.RunOnFrameworkThread(() =>
                    {
                        if (checkCancel != cancel) return;
                        checkCancel = null;
                        busy = false;
                    });
                }
            }
        });
    }

    private void Apply(Result r, string option)
    {
        var full = prefix + option;
        if (Encoding.UTF8.GetByteCount(full) > MaxChatBytes) status = "That one is too long for the chat bar.";
        else if (chatBar.Read() != prefix + r.Original) status = "The chat bar changed. Check again.";
        else if (!config.ApplyToChatBar)
        {
            CopyText(full);
            popupFor = null;
            if (!r.Correct) NoteMistakes(r.Original, option);
        }
        else
        {
            WriteToChatBar(full);
            if (!r.Correct) NoteMistakes(r.Original, option);
        }
    }

    private void Draw()
    {
        Safely("Shortcuts in windows", StepHotkeys);
        Safely("Voice typing", StepVoice);
        DrawExternal();
        DrawPopup();
        DrawBarWarning();
        DrawAsk();
        DrawWindow();
        DrawMessenger();
        DrawHistoryWindow();
        DrawPersonCard();
        DrawReminderPopup();
    }

    private const float PopupTextWidth = 500f;
    private Vector2 popupSize;
    private bool popupReviewOpen;
    private int popupReviewIndex;
    private DiffReview? popupReview;

    private void DrawPopup()
    {
        if (popupFor == null && draft == null) return;
        var origin = ImGui.GetMainViewport().Pos;
        // Above the chat bar, but never past the edges of the screen.
        var screen = ImGui.GetMainViewport().Size;
        var place = new Vector2(
            Math.Clamp(popupAt.X, 0f, Math.Max(0f, screen.X - popupSize.X)),
            Math.Min(screen.Y, Math.Max(popupAt.Y - 4f, popupSize.Y + 4f)));
        ImGui.SetNextWindowPos(origin + place, ImGuiCond.Always, new Vector2(0, 1));
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize |
                                       ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
                                       ImGuiWindowFlags.NoFocusOnAppearing;
        using var theme = Theme.Push();
        ImGui.PushStyleColor(ImGuiCol.Border, Theme.A(Theme.Cyan, 0.75f));
        if (ImGui.Begin("##GrammarChatPopup", flags))
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Cyan);
            ImGui.TextUnformatted("GRAMMAR CHAT");
            ImGui.PopStyleColor();
            if (status.Length > 0)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
                ImGui.PushTextWrapPos(PopupTextWidth);
                ImGui.TextUnformatted(status);
                ImGui.PopTextWrapPos();
                ImGui.PopStyleColor();
            }

            if (fromChatBar && result is { } r)
            {
                for (var i = 0; i < r.Options.Count; i++)
                {
                    var option = r.Options[i];
                    if (WrappedChip($"##option{i}", PickPrefix(i) + option, PopupTextWidth)) _ = Framework.RunOnFrameworkThread(() => Apply(r, option));
                }

                if (r.Options.Count > 0 && config.ReviewChanges)
                {
                    if (popupReviewOpen)
                    {
                        popupReviewIndex = DrawReviewPicker(popupReviewIndex, r.Options.Count, "popup");
                        var review = ReviewFor(ref popupReview, r.Original, r.Options[Math.Clamp(popupReviewIndex, 0, r.Options.Count - 1)]);
                        if (DrawDiff(review, "popup", PopupTextWidth) is { } merged)
                        {
                            popupReviewOpen = false;
                            popupReview = null;
                            _ = Framework.RunOnFrameworkThread(() => Apply(r, merged));
                        }
                    }
                }
            }

            if (draft is { } text)
            {
                if (WrappedChip("##draft", text, PopupTextWidth)) _ = Framework.RunOnFrameworkThread(() => WriteToChatBar(text));
            }

            if (fromChatBar && result is { Options.Count: > 0 } && config.ReviewChanges)
            {
                if (Theme.Quiet(popupReviewOpen ? "Hide changes##popupHide" : "Review changes##popupShow", popupReviewOpen))
                {
                    popupReviewOpen = !popupReviewOpen;
                    popupReview = null;
                }

                ImGui.SameLine();
            }

            if (Theme.Quiet("Close")) { popupFor = null; draft = null; }
            popupSize = ImGui.GetWindowSize();
            Theme.InnerGlow(true, 8f);
        }

        ImGui.End();
        ImGui.PopStyleColor();
    }

    private void Ask(string target, string said)
    {
        asking = (target, said);
        instruction = "";
        focusAsk = true;
        popupAt = chatBar.Position() ?? popupAt;
        chatBar.Unfocus(); // So your typing goes to the popup, not the chat bar.
    }

    private void DrawAsk()
    {
        if (asking is not { } ask) return;
        var origin = ImGui.GetMainViewport().Pos;
        ImGui.SetNextWindowPos(origin + popupAt - new Vector2(0, 4), ImGuiCond.Appearing, new Vector2(0, 1));
        if (focusAsk) ImGui.SetNextWindowFocus();
        var shown = true;
        var title = ask.Target == PartyKey ? "the party" : ask.Target;
        using var theme = Theme.Push();
        ImGui.PushStyleColor(ImGuiCol.Border, Theme.A(Theme.Cyan, 0.75f));
        if (ImGui.Begin($"Reply to {title}###GrammarChatAsk", ref shown, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings))
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Cyan);
            ImGui.TextUnformatted("HOW SHOULD I ANSWER?");
            ImGui.PopStyleColor();
            if (focusAsk) { ImGui.SetKeyboardFocusHere(); focusAsk = false; }
            ImGui.SetNextItemWidth(360);
            var send = ImGui.InputText("##instruction", ref instruction, 1000, ImGuiInputTextFlags.EnterReturnsTrue);
            ReplyStyleCombo("##askstyle", "Reply style: ", 220);

            string? choice = null;
            foreach (var (label, text) in QuickChoices)
            {
                if (Theme.Chip(label)) choice = text;
                ImGui.SameLine();
            }

            ImGui.NewLine();
            ImGui.Separator();
            if (Theme.PrimaryButton("Draft reply") || send) choice = instruction.Trim();
            ImGui.SameLine();
            if (ImGui.Button("Cancel")) shown = false;

            if (choice != null && !busy)
            {
                // A quick button keeps anything you typed as extra detail.
                var typed = instruction.Trim();
                var full = typed.Length > 0 && choice != typed ? $"{choice} {typed}" : choice;
                asking = null;
                _ = Framework.RunOnFrameworkThread(() => StartReply(ask.Target, ask.Said, full));
            }

            Theme.InnerGlow(true, 10f);
        }

        ImGui.End();
        ImGui.PopStyleColor();
        if (!shown) asking = null;
    }

    private static readonly (string Label, string Instruction)[] QuickChoices =
    [
        ("Agree", "Agree with them."),
        ("Disagree", "Disagree politely."),
        ("Thanks", "Thank them."),
        ("Say no", "Decline politely."),
        ("Ask more", "Ask them for more details."),
    ];

    private static string Short(string text) => text.Length <= 70 ? text : text[..67] + "...";

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    private static bool KeyDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    private static readonly uint OwnProcessId = (uint)Environment.ProcessId;

    private static bool GameFocused()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out var id);
        return id == OwnProcessId;
    }
}
