using System.Text;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using Lumina.Excel.Sheets;

namespace GrammarChat;

/// <summary>A chat channel you can open a window for. The key is also the name of its log file.</summary>
public sealed record ChatChannel(string Key, string Label, string Command, XivChatType[] Types)
{
    public static readonly IReadOnlyList<ChatChannel> All = Build();
    private static readonly Dictionary<XivChatType, ChatChannel> TypeMap = MakeTypeMap();

    private static Dictionary<XivChatType, ChatChannel> MakeTypeMap()
    {
        var map = new Dictionary<XivChatType, ChatChannel>();
        foreach (var channel in All)
            foreach (var type in channel.Types) map.TryAdd(type, channel);
        return map;
    }

    private static List<ChatChannel> Build()
    {
        var list = new List<ChatChannel>
        {
            new("Party", "Party", "/p", [XivChatType.Party, XivChatType.CrossParty]),
            new("Say", "Say", "/s", [XivChatType.Say]),
            new("Yell", "Yell", "/y", [XivChatType.Yell]),
            new("Shout", "Shout", "/sh", [XivChatType.Shout]),
            new("Alliance", "Alliance", "/a", [XivChatType.Alliance]),
            new("FreeCompany", "Free Company", "/fc", [XivChatType.FreeCompany]),
            new("Novice", "Novice Network", "/n", [XivChatType.NoviceNetwork]),
            new("PvPTeam", "PvP Team", "/pt", [XivChatType.PvPTeam]),
        };

        XivChatType[] linkshells =
            [XivChatType.Ls1, XivChatType.Ls2, XivChatType.Ls3, XivChatType.Ls4, XivChatType.Ls5, XivChatType.Ls6, XivChatType.Ls7, XivChatType.Ls8];
        XivChatType[] crossWorld =
        [
            XivChatType.CrossLinkShell1, XivChatType.CrossLinkShell2, XivChatType.CrossLinkShell3, XivChatType.CrossLinkShell4,
            XivChatType.CrossLinkShell5, XivChatType.CrossLinkShell6, XivChatType.CrossLinkShell7, XivChatType.CrossLinkShell8,
        ];
        for (var i = 0; i < 8; i++)
        {
            list.Add(new ChatChannel($"Linkshell{i + 1}", $"Linkshell {i + 1}", $"/l{i + 1}", [linkshells[i]]));
            list.Add(new ChatChannel($"CrossWorldLinkshell{i + 1}", $"Cross-world Linkshell {i + 1}", $"/cwl{i + 1}", [crossWorld[i]]));
        }

        return list;
    }

    /// <summary>The channel the game's chat bar is set to, by the game's own number for it. Null for tells (0) and unknown numbers.</summary>
    public static ChatChannel? ByBarNumber(int number) => number switch
    {
        1 => ByKey("Say"),
        2 => ByKey("Party"),
        3 => ByKey("Alliance"),
        4 => ByKey("Yell"),
        5 => ByKey("Shout"),
        6 => ByKey("FreeCompany"),
        7 => ByKey("PvPTeam"),
        8 => ByKey("Novice"),
        >= 9 and <= 16 => ByKey($"CrossWorldLinkshell{number - 8}"),
        >= 19 and <= 26 => ByKey($"Linkshell{number - 18}"),
        _ => null,
    };

    public static ChatChannel? ByKey(string key) => All.FirstOrDefault(c => c.Key == key);

    /// <summary>Called for every chat message in the game, so it is a lookup, not a search.</summary>
    public static ChatChannel? ByType(XivChatType type) => TypeMap.GetValueOrDefault(type);

    /// <summary>Matches "party", "fc", "Free Company", "ls2", "cwl3" and the like.</summary>
    public static ChatChannel? Find(string text)
    {
        var wanted = text.Trim().TrimStart('/').Replace(" ", "").Replace("-", "");
        return All.FirstOrDefault(c =>
            c.Key.Equals(wanted, StringComparison.OrdinalIgnoreCase)
            || c.Label.Replace(" ", "").Replace("-", "").Equals(wanted, StringComparison.OrdinalIgnoreCase)
            || c.Command.TrimStart('/').Equals(wanted, StringComparison.OrdinalIgnoreCase)
            || c.Key.Replace("CrossWorldLinkshell", "cwls").Equals(wanted, StringComparison.OrdinalIgnoreCase)
            || c.Key.Replace("Linkshell", "ls").Equals(wanted, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>The newest grammar check of a message box. It only counts while the box still holds For.</summary>
/// <param name="Teaches">The options fix mistakes, so taking one counts on the My mistakes page. Not for rewrites, or when nothing was wrong.</param>
public sealed record ImCheck(string For, IReadOnlyList<string> Options, string Status, bool Busy, bool Teaches = false)
{
    public static readonly ImCheck None = new("", [], "", false);
}

/// <summary>
/// An instant-messenger style window for tells and chat channels. Messages are sent only when you press Enter or Send.
/// Everything the plugin does for the chat bar also works in these boxes: grammar checks, AI replies and autocorrect.
/// </summary>
public sealed partial class Plugin
{
    private static readonly Regex PlayerName = new(@"^[\p{L}'\-]{2,15} [\p{L}'\-]{2,15}@\p{L}{3,20}\z", RegexOptions.Compiled);

    private sealed class Conversation(string key, ChatChannel? channel)
    {
        public string Key { get; } = key;
        public ChatChannel? Channel { get; } = channel;
        public string Title => Channel?.Label ?? Key;
        public bool Open;
        public readonly List<LogEntry> Messages = [];
        /// <summary>How tall each message is when drawn, or -1 if not known yet. Lets the window skip what is off screen.</summary>
        public readonly List<float> Heights = [];
        public int LayoutKey;
        public int Unread;
        public long FocusedAt;
        public bool FocusWindow;
        public bool StickToBottom = true;
        /// <summary>You just sent something: go to the end once, even if you had scrolled up to read.</summary>
        public bool GoToEnd;
        public int MyCount;
        public readonly Dictionary<string, int> SpeakerColors = new();

        // The message box.
        /// <summary>What you typed, as one line. The box shows <see cref="Wrapped"/>, which has line breaks where it wraps.</summary>
        public string Input = "";
        public string Wrapped = "";
        /// <summary>What <see cref="Input"/> was the last time the box was drawn, to tell when something else changed it.</summary>
        public string InputMirror = "";
        public float WrapWidth;
        public bool InputActive;
        /// <summary>How tall the message box is: one line, growing as the text wraps.</summary>
        public float InputHeight;
        public bool FocusInput;
        /// <summary>The room the suggestions and draft take this frame, and whether they scroll inside it.</summary>
        public float SuggestHeight;
        public bool SuggestScrolls;
        public string? PendingText;

        // Grammar and replies.
        public ImCheck Check = ImCheck.None;
        public CancellationTokenSource? CheckCancel;
        /// <summary>The running check is a live one, which says nothing when all is well.</summary>
        public bool CheckQuiet;
        public string LastSeen = "";
        public string LastChecked = "";
        public long ChangedAt;
        public string Status = "";
        public bool Working;
        public string? Draft;
        /// <summary>Why the message in the box looks meant for someone else, and the text and time that was said about.</summary>
        public WrongChatWarning? Warning;
        public string WarnedFor = "";
        public long WarnedAt;
        /// <summary>The "Review changes" panel: open or not, which suggestion it compares, and what is taken so far.</summary>
        public bool ReviewOpen;
        public int ReviewIndex;
        public DiffReview? Review;
        public string Instruction = "";
        /// <summary>The summary of what you missed, while it shows, and the newest message you were caught up to.</summary>
        public CatchUpNote? CatchUp;
        public volatile LogEntry? CaughtUpTo;

        // What you sent here, for Up and Down in the message box.
        public readonly List<string> Sent = [];
        public int Recall = -1;
        public string? Recalled;

        public float Alpha = 1f;

        public bool IsFocused => Environment.TickCount64 - FocusedAt < 600;
    }

    private readonly Dictionary<string, Conversation> conversations = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Conversation> conversationOrder = [];
    private string? selectTab;
    private string? activeTab;
    /// <summary>The tell whose window shows party chat right now, after you pressed Party in it. Only while party chat has no window of its own.</summary>
    private string? partyFrom;
    private volatile bool messengerInputActive;
    private bool showMessengerTab;
    /// <summary>You are in another program, so a window that has the focus in the game isn't being read.</summary>
    private volatile bool gameInactive;

    private unsafe void WindowStep()
    {
        var game = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance();
        gameInactive = game != null && game->WindowInactive;
    }

    private Conversation GetConversation(string key)
    {
        if (conversations.TryGetValue(key, out var existing)) return existing;
        var created = new Conversation(key, ChatChannel.ByKey(key));
        try
        {
            LoadHistory(created);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning(e, "Could not read the chat log");
        }

        // Up and Down in the message box also reach what you sent before the game was restarted.
        foreach (var entry in created.Messages.Where(e => e.Mine).TakeLast(30)) created.Sent.Add(entry.Text);

        conversations[key] = created;
        conversationOrder.Add(created);
        return created;
    }

    /// <summary>Reads the saved log into a conversation: all of it, or the latest few if that is turned off.</summary>
    private void LoadHistory(Conversation convo)
    {
        var lines = history.Lines(convo.Key);
        if (!config.Messenger.ShowWholeConversation) lines = lines.TakeLast(config.Messenger.ShownMessages).ToArray();
        var loaded = lines.Select(line => ChatHistory.Parse(line, convo.Key)).OfType<LogEntry>().ToList();
        // Keep what is already in the window if the log has less, which happens when logging is off.
        if (loaded.Count < convo.Messages.Count) return;
        convo.Messages.Clear();
        convo.Messages.AddRange(loaded);
        convo.Heights.Clear();
    }

    /// <summary>Called when the whole-conversation setting changes.</summary>
    private void ReloadConversations()
    {
        foreach (var convo in conversationOrder)
        {
            try { LoadHistory(convo); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warning(e, "Could not read the chat log"); }
        }
    }

    /// <summary>Shows a conversation's window or tab. From you, it also takes focus.</summary>
    private void OpenConversation(string key, bool takeFocus = true)
    {
        var convo = GetConversation(key);
        if (takeFocus && PartyHost is { } host)
        {
            // Party chat is already on screen, in a tell's window.
            if (key == PartyKey)
            {
                host.FocusWindow = true;
                convo.FocusInput = true;
                return;
            }

            // You asked for the tell, so its window goes back to it.
            if (convo == host) partyFrom = null;
        }

        if (key == PartyKey) partyFrom = null;
        if (!convo.Open) { convo.Open = true; SaveOpenConversations(); }
        if (!takeFocus) return;
        convo.FocusWindow = true;
        convo.FocusInput = true;
        selectTab = key;
    }

    /// <summary>The tell whose window shows party chat instead, if there is one. With tabs, party chat simply gets a tab.</summary>
    private Conversation? PartyHost =>
        partyFrom != null && !config.Messenger.Tabbed
        && conversations.TryGetValue(partyFrom, out var host) && host.Open
        && !(conversations.TryGetValue(PartyKey, out var party) && party.Open) ? host : null;

    /// <summary>Turns a tell's window into the party chat window, in the same place. Returns what the window shows now.</summary>
    private Conversation SwapToParty(Conversation tell)
    {
        var party = GetConversation(PartyKey);
        if (config.Messenger.Tabbed || party.Open)
        {
            // It has a tab or a window of its own, so go there.
            OpenConversation(PartyKey);
            return tell;
        }

        partyFrom = tell.Key;
        return ShowSwapped(tell, party);
    }

    private Conversation SwapToTell(Conversation tell)
    {
        partyFrom = null;
        return ShowSwapped(GetConversation(PartyKey), tell);
    }

    private static Conversation ShowSwapped(Conversation from, Conversation to)
    {
        // What you typed stays in the box it was typed in, so it can't end up in the wrong chat.
        from.InputActive = false;
        from.FocusedAt = 0;
        to.FocusInput = true;
        to.GoToEnd = true;
        return to;
    }

    private void CloseConversation(Conversation convo)
    {
        if (convo.Key == PartyKey)
        {
            // Party chat in a tell's window: closing it closes that window.
            var host = PartyHost;
            partyFrom = null;
            if (host != null) host.Open = false;
        }
        else if (convo.Key == partyFrom) partyFrom = null;

        convo.Open = false;
        convo.CatchUp = null;
        if (activeTab == convo.Key) activeTab = null;
        SaveOpenConversations();
    }

    private void SaveOpenConversations()
    {
        if (!config.Messenger.RememberOpen) return;
        config.Messenger.OpenConversations = conversationOrder.Where(c => c.Open).Select(c => c.Key).ToList();
        PluginInterface.SavePluginConfig(config);
    }

    private void RestoreOpenConversations()
    {
        if (!config.Messenger.Enabled || !config.Messenger.RememberOpen) return;
        foreach (var key in config.Messenger.OpenConversations.Distinct())
        {
            // A saved name must still look like a player or be a channel we know, since it ends up in a /tell.
            if (!PlayerName.IsMatch(key) && ChatChannel.ByKey(key) == null) continue;
            GetConversation(key).Open = true;
        }
    }

    /// <summary>The conversation a chat message belongs to, if it has a window. Tells open one when that is turned on.</summary>
    private Conversation? MessengerFor(string target, bool tell, bool mine)
    {
        if (!config.Messenger.Enabled) return null;
        if (conversations.TryGetValue(target, out var existing)) return existing;
        if (!tell) return null;
        return (mine ? config.Messenger.OpenOnOutgoingTell : config.Messenger.OpenOnIncomingTell) ? GetConversation(target) : null;
    }

    private void AddToMessenger(Conversation convo, bool tell, bool mine, string speaker, string text, IHandleableChatMessage message)
    {
        var entry = new LogEntry(ChatHistory.Stamp(DateTime.Now), mine ? ChatHistory.Me : speaker, mine, text);
        convo.Messages.Add(entry);
        if (!config.Messenger.ShowWholeConversation)
        {
            var cut = convo.Messages.Count - (config.Messenger.ShownMessages + 100);
            if (cut > 0)
            {
                convo.Messages.RemoveRange(0, cut);
                if (convo.Heights.Count >= cut) convo.Heights.RemoveRange(0, cut);
                else convo.Heights.Clear();
            }
        }

        // A tell to a closed window brings it back, without taking your focus.
        if (tell && !convo.Open && (mine ? config.Messenger.OpenOnOutgoingTell : config.Messenger.OpenOnIncomingTell))
        {
            convo.Open = true;
            SaveOpenConversations();
        }

        if (mine)
        {
            convo.MyCount++;
            convo.Unread = 0;
            convo.GoToEnd = true;
        }
        else
        {
            if (!convo.IsFocused || gameInactive)
            {
                convo.Unread++;
                // A window you closed stays quiet. Its messages are still kept for when you open it again.
                var shown = convo.Open || (convo.Key == PartyKey && PartyHost != null);
                if (shown && config.Messenger.Sound is >= 1 and <= 16) UIGlobals.PlayChatSoundEffect((uint)config.Messenger.Sound);
            }
        }

        // Only hide what you can still read in a window.
        if (tell && config.Messenger.HideNativeTells && convo.Open) message.PreventOriginal();
    }

    /// <summary>"Name Surname@World" or a channel name.</summary>
    private static string? ParseConversationKey(string text)
    {
        var trimmed = text.Trim();
        // "aya kai@omega" is Aya Kai@Omega: otherwise the window and its log would keep the small letters.
        if (PlayerName.IsMatch(trimmed)) return Regex.Replace(trimmed, @"(?:^|[ @])\p{Ll}", m => m.Value.ToUpperInvariant());
        return ChatChannel.Find(trimmed)?.Key;
    }

    private void OnMessengerCommand(string command, string args)
    {
        // The history browser works from the logs, so it does not need the messenger to be on.
        if (args.Trim().Equals("history", StringComparison.OrdinalIgnoreCase))
        {
            OpenHistory();
            return;
        }

        if (args.Trim().Equals("today", StringComparison.OrdinalIgnoreCase))
        {
            open = true;
            GoToPage(TodayPage);
            return;
        }

        if (!config.Messenger.Enabled)
        {
            ChatGui.Print("The messenger is turned off. Turn it on in Grammar Chat, in the Messenger tab.");
            return;
        }

        if (string.IsNullOrWhiteSpace(args))
        {
            open = true;
            showMessengerTab = true;
            return;
        }

        if (ParseConversationKey(args) is { } key) OpenConversation(key);
        else ChatGui.Print("Use /gim Name Surname@World, a channel such as party, say, fc or ls1, /gim history or /gim today.");
    }

    // ---- Sending -----------------------------------------------------------------------------------------------

    private static string SendCommand(string key) => ReplyCommand(key);

    /// <summary>The longest message that fits after the command, in bytes.</summary>
    private static int MessageLimit(Conversation convo) => Math.Max(1, MaxChatBytes - Encoding.UTF8.GetByteCount(SendCommand(convo.Key)));

    private static string CleanMessage(string text) =>
        string.Join(' ', new string(text.Select(c => char.IsControl(c) ? ' ' : c).ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Sends what is in the box, as a tell or to the channel. Only ever called from your Enter or Send.</summary>
    /// <param name="sure">You already saw the warning.</param>
    private void SendFromMessenger(Conversation convo, bool sure = false)
    {
        var text = CleanMessage(convo.Input);
        convo.FocusInput = true;
        if (text.Length == 0)
        {
            // Only blanks or a line break: clear the box.
            if (convo.Input.Length > 0) { convo.Input = ""; convo.PendingText = ""; }
            return;
        }

        // The command is always added in front, so what you type can never run as a command.
        var full = SendCommand(convo.Key) + text;
        if (Encoding.UTF8.GetByteCount(full) > MaxChatBytes) { convo.Status = "That message is too long for chat."; return; }

        if (!sure && HoldForWarning(convo, text)) return;
        convo.Warning = null;

        // Kept in the box when there is nowhere to send it to, instead of getting lost.
        if (!ClientState.IsLoggedIn || !SendChat(full)) { convo.Status = "Not sent: you aren't in the game yet."; return; }
        if (convo.Sent.Count == 0 || convo.Sent[^1] != text) convo.Sent.Add(text);
        if (convo.Sent.Count > 50) convo.Sent.RemoveAt(0);
        convo.Recall = -1;
        convo.Recalled = null;
        convo.Input = "";
        convo.PendingText = ""; // An active box keeps its own copy, so it is cleared through its callback.
        convo.CheckCancel?.Cancel();
        convo.Check = ImCheck.None;
        convo.Draft = null;
        convo.Status = "";
        convo.GoToEnd = true;
        autocorrect?.Sync("", Environment.TickCount64);
    }

    private static unsafe bool SendChat(string text)
    {
        var module = UIModule.Instance();
        if (module == null) return false;
        var utf8 = Utf8String.FromString(text);
        try { module->ProcessChatBoxEntry(utf8); }
        finally { utf8->Dtor(true); }
        return true;
    }

    // ---- Grammar and replies in the message box -------------------------------------------------------------------

    private bool LiveChecksOn => config.UseAi
        ? config.AutoCheckAi && Ai.Ready(config)
        : config.AutoCheck && !config.IsPublicServer;

    private void StartMessengerCheck(Conversation convo, bool quiet = false)
    {
        if (convo.Check.Busy && convo.Check.For == convo.Input)
        {
            // Already on its way. Pressing the shortcut during a live check makes it say what it found.
            if (!quiet) convo.CheckQuiet = false;
            return;
        }

        convo.CheckCancel?.Cancel(); // The text changed since, so the old answer is no use.
        convo.CheckQuiet = quiet;
        var input = convo.Input;
        convo.LastChecked = input;
        if (Grammar.Split(input) is not { } parts || string.IsNullOrWhiteSpace(parts.Body))
        {
            convo.Check = new ImCheck(input, [], quiet ? "" : "Nothing to check.", false);
            return;
        }

        convo.Check = new ImCheck(input, [], "Checking...", true);
        var cancel = convo.CheckCancel = CancellationTokenSource.CreateLinkedTokenSource(unload.Token);
        _ = Task.Run(async () =>
        {
            try
            {
                var checkedText = config.UseAi
                    ? await Ai.CheckAsync(http, config, parts.Body, cancel.Token)
                    : await Grammar.CheckAsync(http, config, parts.Body, cancel.Token);
                if (cancel.IsCancellationRequested) return;
                // A live check has nothing to say about a message that is fine.
                if (convo.CheckQuiet && checkedText.Correct) checkedText = checkedText with { Options = [], Note = "" };
                var status = checkedText.Options.Count > 0 ? PickHint() + (checkedText.Note.Length > 0 ? " " + checkedText.Note : "")
                    : convo.CheckQuiet ? "" : checkedText.Note.Length > 0 ? checkedText.Note : "No problems found.";
                convo.Check = new ImCheck(input, checkedText.Options, status, false, !checkedText.Correct);
            }
            catch (Exception) when (cancel.IsCancellationRequested)
            {
                // Replaced by a newer check, sent, or the plugin is closing.
            }
            catch (Exception e)
            {
                Log.Warning(e, "Grammar check failed");
                convo.Check = new ImCheck(input, [], $"Check failed: {e.Message}", false);
            }
        });
    }

    private static readonly (string Label, string Instruction)[] Rewrites =
    [
        ("Shorter", "Make it shorter and keep the meaning."),
        ("Friendlier", "Make it warmer and friendlier."),
        ("More polite", "Make it more polite and a little more formal."),
        ("More casual", "Make it more relaxed and casual."),
        ("Clearer", "Make it clearer and easier to understand."),
    ];

    private static readonly string[] Languages =
        ["English", "French", "Arabic", "Spanish", "Portuguese", "German", "Italian", "Japanese", "Korean", "Chinese", "Russian"];

    private static string TranslateInstruction(string language) =>
        $"Translate it into {language}, the way a native speaker would write it in casual game chat.";

    private string quickPhraseText = "";
    private string[] quickPhrases = [];

    /// <summary>Your quick phrases, one per line, parsed again only when the text changes.</summary>
    private string[] QuickPhraseList()
    {
        if (quickPhraseText == config.Messenger.QuickPhrases) return quickPhrases;
        quickPhraseText = config.Messenger.QuickPhrases;
        quickPhrases = quickPhraseText.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return quickPhrases;
    }

    /// <summary>What a part of a quick phrase, such as {name}, stands for right now. Call while drawing.</summary>
    private string? PhrasePart(Conversation convo, string part)
    {
        try
        {
            return part switch
            {
                "name" when convo.Channel == null => Phrases.FirstName(convo.Key),
                "name" => convo.Messages.LastOrDefault(m => !m.Mine) is { } last ? Phrases.FirstName(last.Speaker) : null,
                "time" => DateTime.UtcNow.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) + " ST",
                _ when !ClientState.IsLoggedIn => null,
                "me" => Phrases.FirstName(PlayerState.CharacterName),
                "job" => PlayerState.ClassJob.ValueNullable?.Name.ToString(),
                "place" => DataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(ClientState.TerritoryType)?.PlaceName.ValueNullable?.Name.ToString(),
                "world" => PlayerState.CurrentWorld.ValueNullable?.Name.ToString(),
                _ => null,
            };
        }
        catch (Exception e)
        {
            // The game can be in the middle of loading. The phrase works without it.
            Log.Debug(e, "Could not fill in a phrase");
            return null;
        }
    }

    /// <summary>Adds a phrase after what is already in the box.</summary>
    private void InsertPhrase(Conversation convo, string phrase)
    {
        var current = convo.Input.TrimEnd();
        SetMessengerText(convo, current.Length == 0 ? phrase : $"{current} {phrase}");
        convo.LastChecked = "";
    }

    /// <summary>Asks the AI to rewrite or translate what is in the box. The results come back as options, like a grammar check.</summary>
    private void StartMessengerRewrite(Conversation convo, string instruction)
    {
        // What was still running (often a live check) makes way: you just asked for this.
        var input = convo.Input;
        if (Grammar.Split(input) is not { } parts || string.IsNullOrWhiteSpace(parts.Body))
        {
            convo.Status = "Type a message first, then pick how to rewrite it.";
            return;
        }

        if (!config.UseAi || !Ai.Ready(config))
        {
            convo.Status = "Rewriting needs the AI turned on and set up in the Connection tab.";
            return;
        }

        convo.Status = "";
        convo.LastChecked = input;
        convo.CheckCancel?.Cancel();
        var cancel = convo.CheckCancel = CancellationTokenSource.CreateLinkedTokenSource(unload.Token);
        convo.Check = new ImCheck(input, [], "Rewriting...", true);
        _ = Task.Run(async () =>
        {
            try
            {
                var rewritten = await Ai.RewriteAsync(http, config, instruction, parts.Body, cancel.Token);
                if (cancel.IsCancellationRequested) return;
                var status = rewritten.Options.Count > 0 ? PickHint() : "Nothing to change.";
                convo.Check = new ImCheck(input, rewritten.Options, status, false);
            }
            catch (Exception) when (cancel.IsCancellationRequested)
            {
                // Replaced by a newer check, sent, or the plugin is closing.
            }
            catch (Exception e)
            {
                Log.Warning(e, "Rewrite failed");
                convo.Check = new ImCheck(input, [], $"Rewrite failed: {e.Message}", false);
            }
        });
    }

    /// <summary>Puts text in the message box. It is handled the next time the box is drawn.</summary>
    /// <returns>False when it does not fit in one chat message, and nothing changed.</returns>
    private bool SetMessengerText(Conversation convo, string text)
    {
        if (Encoding.UTF8.GetByteCount(text) > MessageLimit(convo)) { convo.Status = "That one is too long for chat."; return false; }
        convo.PendingText = text;
        convo.LastChecked = text; // A suggestion you picked, a draft or an old message: no live check needed.
        convo.FocusInput = true;
        convo.Status = "";
        return true;
    }

    private void DraftMessengerReply(Conversation convo, string instruction)
    {
        if (convo.Working) return;
        var count = config.HistoryMessages > 0 ? config.HistoryMessages : 1;
        var transcript = string.Join('\n', convo.Messages.TakeLast(count).Select(e => $"{e.Speaker}: {e.Text}"));
        if (transcript.Length == 0 && instruction.Length == 0)
        {
            convo.Status = "Nothing to reply to yet.";
            return;
        }

        var place = convo.Channel != null
            ? $"This is {convo.Channel.Label} chat. Each message from others starts with the speaker's name.\n"
            : "";
        var request = place + (transcript.Length == 0
            ? "Write a new message from me to this player."
            : $"Conversation so far (oldest first). It is context only.\n{transcript}\n\nWrite my next message.");
        if (convo.Channel == null) request += FriendContext(convo.Key);
        if (instruction.Length > 0) request += $"\n\nMy instruction for this reply, which you must follow: {instruction}";

        var answered = convo.MyCount;
        convo.Working = true;
        convo.Status = "Drafting a reply...";
        _ = Task.Run(async () =>
        {
            try
            {
                var reply = await Ai.ReplyAsync(http, config, request, MessageLimit(convo), unload.Token);
                await Framework.RunOnFrameworkThread(() =>
                {
                    // You answered while the model was working.
                    if (convo.MyCount != answered) { convo.Status = ""; return; }
                    if (Encoding.UTF8.GetByteCount(reply) > MessageLimit(convo)) { convo.Status = "The drafted reply was too long."; return; }
                    convo.Status = "";
                    // Never overwrite what you are typing: offer it instead.
                    if (convo.Input.Length == 0) SetMessengerText(convo, reply);
                    else convo.Draft = reply;
                });
            }
            catch (Exception e) when (!unload.IsCancellationRequested)
            {
                Log.Warning(e, "Reply draft failed");
                convo.Status = $"Reply failed: {e.Message}";
            }
            finally
            {
                convo.Working = false;
            }
        });
    }

    /// <summary>
    /// Runs on every frame while the message box is active. Applies a pending replacement, and does the
    /// as-you-type autocorrect right inside the box, where the cursor and selection are known.
    /// </summary>
    private unsafe int MessengerInputCallback(Conversation convo, ref ImGuiInputTextCallbackData data)
    {
        if (convo.PendingText is { } pending)
        {
            convo.PendingText = null;
            data.DeleteChars(0, data.BufTextLen);
            data.InsertChars(0, pending);
            data.CursorPos = data.BufTextLen;
            autocorrect?.Sync(pending, Environment.TickCount64);
        }
        else AutocorrectInCallback(ref data);

        // Last, wrap what is in the box. This only swaps spaces and line breaks, so the cursor and selection stay.
        if (convo.WrapWidth >= 40f)
        {
            var text = new Span<byte>(data.Buf, data.BufTextLen);
            if (SoftWrap.Reflow(text, convo.WrapWidth, ImGui.CalcTextSize(" ").X, MeasureWord)) data.BufDirty = 1;
        }

        return 0;
    }

    private unsafe void AutocorrectInCallback(ref ImGuiInputTextCallbackData data)
    {
        if (!config.AutocorrectTyping && !config.CapitalizeFirstLetter) return;
        var io = ImGui.GetIO();
        if (io.KeyCtrl || io.KeyAlt) return;
        // Only fix words at the end of the text, with nothing selected.
        if (data.CursorPos != data.BufTextLen || data.SelectionStart != data.SelectionEnd) return;

        var text = Encoding.UTF8.GetString(data.Buf, data.BufTextLen);
        autocorrect ??= LoadAutocorrect();
        // The line breaks in the box are only where it wraps, so autocorrect reads the text as the one line it is.
        if (autocorrect.Step(SoftWrap.Flatten(text), Environment.TickCount64, CurrentAutocorrectOptions()) is not { } fix) return;

        var keep = text.Length - Math.Min(fix.Backspaces, text.Length);
        var bytes = Encoding.UTF8.GetByteCount(text[keep..]);
        data.DeleteChars(data.BufTextLen - bytes, bytes);
        data.InsertChars(data.BufTextLen, fix.Type);
        data.CursorPos = data.BufTextLen;
    }

    private AutocorrectOptions CurrentAutocorrectOptions()
    {
        if (shortcutText != config.Shortcuts)
        {
            shortcutText = config.Shortcuts;
            shortcuts = AutocorrectOptions.ParseShortcuts(shortcutText);
        }

        return new AutocorrectOptions(config.IgnoredWords, shortcuts, config.AutocorrectCapitals, config.CapitalizeFirstLetter, config.AutocorrectTyping);
    }
}
