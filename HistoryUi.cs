using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrammarChat;

/// <summary>
/// The history browser: everyone you have talked to, sortable by when you last or first talked, with the full
/// conversation underneath. You can filter it by day or text, and copy it or save it as a text file.
/// </summary>
public sealed partial class Plugin
{
    private const int SortLast = 0, SortFirst = 1, SortName = 2, SortMessages = 3;

    private bool historyOpen;
    private List<LogSummary> contacts = [];
    private volatile bool contactsLoading;
    private bool historyDirty;
    private long contactsRefreshedAt;
    private string historyFind = "";
    private List<LogSummary> shownContacts = [];
    private int shownKey;

    private string? historyKey;
    private Conversation? viewer;
    private List<LogEntry> viewerAll = [];
    private int viewerLines;
    private List<(string Date, int Count)> viewerDays = [];
    private string viewerDay = "";
    private string viewerFind = "";
    private int viewerSnap;
    private bool viewerAtEnd = true;
    /// <summary>The message a search result pointed at. It is highlighted, and the list scrolls to it once.</summary>
    private LogEntry? viewerHighlight;
    private int viewerJump;
    private string historyStatus = "";
    private string? exportedPath;

    // Notes on contacts, and the search through every log.
    private string noteFor = "";
    private string noteDraft = "";
    private bool noteDirty;
    private long noteEditedAt;
    private string searchWord = "", searchPerson = "", searchFrom = "", searchTo = "";
    private List<SearchHit> searchHits = [];
    private volatile bool searching;
    private bool searchCutOff;
    private string searchStatus = "";
    private CancellationTokenSource? searchCancel;
    private const int SearchLimit = 500;

    private string NoteFor(string key) => config.ContactNotes.TryGetValue(key, out var note) ? note : "";

    private void SaveNote(string key, string note)
    {
        note = note.Trim();
        if (note.Length == 0) config.ContactNotes.Remove(key);
        else config.ContactNotes[key] = note;
        PluginInterface.SavePluginConfig(config);
        if (string.Equals(key, noteFor, StringComparison.OrdinalIgnoreCase)) noteDirty = false; // Not a note still being typed for someone else.
        shownKey = 0; // The list shows notes, so build it again.
    }

    /// <summary>Saves the note a moment after you stop typing, so the settings file is not written on every key.</summary>
    private void FlushNote(bool now)
    {
        if (!noteDirty || noteFor.Length == 0) return;
        if (now || Environment.TickCount64 - noteEditedAt > 800) SaveNote(noteFor, noteDraft);
    }

    /// <summary>Looks through every log, in the background, for the word, person and days entered.</summary>
    private void RunSearch()
    {
        var from = ChatHistory.NormalizeDay(searchFrom);
        var to = ChatHistory.NormalizeDay(searchTo);
        if (from == null || to == null)
        {
            searchStatus = "Dates look like 2026-12-20.";
            return;
        }

        if (searchWord.Trim().Length == 0 && searchPerson.Trim().Length == 0 && from.Length == 0 && to.Length == 0)
        {
            searchStatus = "Type a word, a person or a date to search for.";
            return;
        }

        searchCancel?.Cancel();
        var cancel = searchCancel = new CancellationTokenSource();
        var word = searchWord;
        var who = searchPerson.Trim();
        var notes = new Dictionary<string, string>(config.ContactNotes, StringComparer.OrdinalIgnoreCase);
        var showChannels = config.Messenger.HistoryShowChannels;
        searching = true;
        searchStatus = "Searching...";
        _ = Task.Run(() =>
        {
            try
            {
                bool Person(string key)
                {
                    if (!showChannels && ChatChannel.ByKey(key) != null) return false;
                    if (who.Length == 0) return true;
                    return key.Contains(who, StringComparison.OrdinalIgnoreCase)
                           || ContactLabel(key).Contains(who, StringComparison.OrdinalIgnoreCase)
                           || (notes.TryGetValue(key, out var note) && note.Contains(who, StringComparison.OrdinalIgnoreCase));
                }

                var hits = history.Search(word, Person, from, to, SearchLimit, out var cutOff, cancel.Token);
                if (cancel.IsCancellationRequested) return;
                searchHits = hits;
                searchCutOff = cutOff;
                searchStatus = hits.Count == 0 ? "Nothing found." : cutOff ? $"Showing the newest {hits.Count:N0}. Narrow it down to see the rest." : $"{hits.Count:N0} found.";
            }
            catch (Exception e)
            {
                Log.Warning(e, "Could not search the chat logs");
                searchStatus = $"Search failed: {e.Message}";
            }
            finally
            {
                if (searchCancel == cancel) searching = false;
            }
        });
    }

    /// <summary>Opens the person's whole conversation, scrolled to the message a search result pointed at and highlighted.</summary>
    private void OpenHit(SearchHit hit)
    {
        SelectContact(hit.Player);
        viewerDay = "";
        viewerFind = "";
        // The shown entry is a different object from the search result, so find the same line in the log.
        viewerHighlight = viewerAll.FirstOrDefault(e => e == hit.Entry);
        ApplyViewerFilter();
        if (viewerHighlight == null) return;
        viewerJump = 60;
        viewerSnap = 0;
    }

    /// <summary>Drops the filters and shows the whole conversation, scrolled to this message and highlighted.</summary>
    private void ShowInContext(LogEntry entry)
    {
        viewerFind = "";
        viewerDay = "";
        viewerHighlight = entry;
        ApplyViewerFilter();
        viewerJump = 60;
        viewerSnap = 0;
    }

    private void OpenHistory(string? key = null)
    {
        historyOpen = true;
        RefreshContacts();
        if (key != null) SelectContact(key);
    }

    /// <summary>Reads every log's summary in the background. Logs can be big, so never on the draw thread.</summary>
    private void RefreshContacts()
    {
        if (contactsLoading) return;
        contactsLoading = true;
        historyDirty = false;
        contactsRefreshedAt = Environment.TickCount64;
        _ = Task.Run(() =>
        {
            try
            {
                var list = new List<LogSummary>();
                foreach (var player in history.Players())
                {
                    if (history.Summarize(player) is { } summary) list.Add(summary);
                }

                contacts = list;
            }
            catch (Exception e)
            {
                Log.Warning(e, "Could not read the chat logs");
            }
            finally
            {
                contactsLoading = false;
            }
        });
    }

    private void SelectContact(string key)
    {
        FlushNote(true);
        historyKey = key;
        ClearSelection();
        viewerDay = "";
        viewerFind = "";
        viewerHighlight = null;
        viewerJump = 0;
        exportedPath = null;
        historyStatus = "";
        ReloadViewer();
    }

    /// <summary>Reads the person's whole log into the viewer.</summary>
    private void ReloadViewer()
    {
        if (historyKey == null) return;
        try
        {
            viewerAll = history.Lines(historyKey).Select(line => ChatHistory.Parse(line, historyKey)).OfType<LogEntry>().ToList();
            viewerLines = history.Count(historyKey);
        }
        catch (IOException e)
        {
            Log.Warning(e, "Could not read the chat log");
            viewerAll = [];
        }

        // A new read makes new entry objects, so find the highlighted message again.
        if (viewerHighlight != null) viewerHighlight = viewerAll.FirstOrDefault(e => e == viewerHighlight);
        viewerDays = viewerAll.GroupBy(e => DateOf(e.Time)).Select(g => (g.Key, g.Count())).OrderBy(d => d.Key, StringComparer.Ordinal).ToList();
        if (viewerDay.Length > 0 && viewerDays.All(d => d.Date != viewerDay)) viewerDay = "";
        if (viewer?.Key != historyKey) viewer = new Conversation(historyKey, ChatChannel.ByKey(historyKey));
        ApplyViewerFilter();
        viewerSnap = 3;
    }

    /// <summary>A message arrived while you are reading: add it without losing your place, unless you were at the end.</summary>
    private void RefreshViewer()
    {
        var before = viewer?.Messages.ToList() ?? [];
        var heights = viewer?.Heights.ToList() ?? [];
        ReloadViewer();
        if (viewer == null) return;
        if (!viewerAtEnd) viewerSnap = 0;

        // Keep the heights already worked out, so the scroll position still means the same message.
        var added = viewer.Messages.Count - before.Count;
        if (added < 0 || heights.Count != before.Count) return;
        var newestFirst = config.Messenger.HistoryNewestFirst;
        if (!viewer.Messages.Skip(newestFirst ? added : 0).Take(before.Count).SequenceEqual(before)) return;
        var room = Enumerable.Repeat(-1f, added);
        viewer.Heights.AddRange(newestFirst ? room.Concat(heights) : heights.Concat(room));
        // The old first message may have shown the day above it, which now sits higher up.
        if (newestFirst && added > 0 && viewer.Heights.Count > added) viewer.Heights[added] = -1f;
    }

    /// <summary>Works out which messages the viewer shows: one day, or lines containing the search text, in the order you chose.</summary>
    private void ApplyViewerFilter()
    {
        if (viewer == null) return;
        ClearSelection();
        IEnumerable<LogEntry> shown = viewerAll;
        if (viewerDay.Length > 0) shown = shown.Where(e => DateOf(e.Time) == viewerDay);
        if (viewerFind.Length > 0)
        {
            shown = shown.Where(e => e.Text.Contains(viewerFind, StringComparison.OrdinalIgnoreCase)
                                     || e.Speaker.Contains(viewerFind, StringComparison.OrdinalIgnoreCase));
        }

        var list = shown.ToList();
        if (config.Messenger.HistoryNewestFirst) list.Reverse();
        viewer.Messages.Clear();
        viewer.Messages.AddRange(list);
        viewer.Heights.Clear();
        viewerSnap = 3;
    }

    private void DrawHistoryWindow()
    {
        if (!historyOpen) return;
        if (historyDirty && !contactsLoading && Environment.TickCount64 - contactsRefreshedAt > 3000) RefreshContacts();
        FlushNote(false);

        ImGui.SetNextWindowSize(new Vector2(900, 640), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(640, 420), new Vector2(float.MaxValue, float.MaxValue));
        using var theme = Theme.Push();
        var keepOpen = true;
        if (ImGui.Begin("Chat History###GrammarChatHistory", ref keepOpen))
        {
            // People, search and questions on the left. The conversation keeps the whole right side, so it never gets squeezed out.
            var left = Math.Clamp(ImGui.GetContentRegionAvail().X * 0.36f, 230f, 400f);
            ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
            if (ImGui.BeginChild("##historyLeft", new Vector2(left, 0), false)) DrawHistoryLeft();
            ImGui.EndChild();
            ImGui.SameLine();
            var right = ImGui.BeginChild("##historyRight", Vector2.Zero, false);
            ImGui.PopStyleColor();
            if (right) DrawHistoryViewer();
            ImGui.EndChild();
            DrawDeleteAsk();
            Theme.InnerGlow(false);
        }

        ImGui.End();
        if (keepOpen) return;

        // Closing frees the big conversation again.
        FlushNote(true);
        searchCancel?.Cancel();
        if (searching) searchStatus = "";
        historyOpen = false;
        viewer = null;
        viewerAll = [];
        historyKey = null;
    }

    // ---- The list of people ------------------------------------------------------------------------------------

    private const int LeftPeople = 0, LeftSearch = 1, LeftAsk = 2;
    private int historyLeft;

    private static readonly (string Label, int Sort)[] HistorySorts =
        [("Last talked", SortLast), ("First talked", SortFirst), ("Name", SortName), ("Most messages", SortMessages)];

    private void DrawHistoryLeft()
    {
        ReadOnlySpan<string> names = ["People", "Search", "Ask AI"];
        ReadOnlySpan<string> tips =
        [
            "Everyone you have talked to",
            "Find a word or phrase in every conversation, for one person or between two dates",
            "Ask a question and get an answer from your chat logs, with the lines it used",
        ];
        var gap = 5f;
        var width = MathF.Floor((ImGui.GetContentRegionAvail().X - gap * 2) / 3f);
        for (var i = 0; i < names.Length; i++)
        {
            if (i > 0) ImGui.SameLine(0f, gap);
            if (Theme.Quiet($"{names[i]}##left{i}", historyLeft == i, new Vector2(width, 0))) historyLeft = i;
            if (ImGui.IsItemHovered()) Theme.Tip(tips[i]);
        }

        ImGui.Spacing();
        if (historyLeft == LeftSearch) DrawSearchPanel();
        else if (historyLeft == LeftAsk) DrawAskPanel();
        else DrawPeople();
    }

    private void DrawPeople()
    {
        var settings = config.Messenger;
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##historyFind", "Find a person or note", ref historyFind, 60);

        var arrow = settings.HistoryDescending ? "Newest" : "Oldest";
        if (settings.HistorySort == SortName) arrow = settings.HistoryDescending ? "Z to A" : "A to Z";
        if (settings.HistorySort == SortMessages) arrow = settings.HistoryDescending ? "Most" : "Fewest";
        var arrowWidth = ImGui.CalcTextSize("Newest").X + ImGui.GetStyle().FramePadding.X * 2 + 4f;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - arrowWidth - 5f);
        if (ImGui.BeginCombo("##historySort", "Sort: " + HistorySorts.First(o => o.Sort == settings.HistorySort || o.Sort == SortLast && settings.HistorySort > SortMessages).Label))
        {
            foreach (var (label, sort) in HistorySorts)
            {
                if (!ImGui.Selectable(label, sort == settings.HistorySort)) continue;
                settings.HistorySort = sort;
                // Names start A to Z. Everything else starts with the most recent or biggest.
                settings.HistoryDescending = sort != SortName;
                PluginInterface.SavePluginConfig(config);
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine(0f, 5f);
        if (Theme.Quiet($"{arrow}##historyOrder", false, new Vector2(arrowWidth, 0)))
        {
            settings.HistoryDescending = !settings.HistoryDescending;
            PluginInterface.SavePluginConfig(config);
        }

        if (ImGui.IsItemHovered()) Theme.Tip("Click to turn the order around");

        var channels = settings.HistoryShowChannels;
        if (ImGui.Checkbox("Channels too", ref channels))
        {
            settings.HistoryShowChannels = channels;
            PluginInterface.SavePluginConfig(config);
        }

        if (ImGui.IsItemHovered()) Theme.Tip("Also list Party, Free Company, Linkshells and the other channel logs");
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
        ImGui.TextUnformatted(contactsLoading && contacts.Count == 0 ? "Reading logs..." : $"{shownContacts.Count:N0} shown");
        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered()) Theme.Tip($"{contacts.Sum(c => (long)c.Messages):N0} messages in all logs");
        DrawContactList();
    }

    private List<LogSummary> FilterContacts()
    {
        var settings = config.Messenger;
        var query = contacts.Where(c => settings.HistoryShowChannels || ChatChannel.ByKey(c.Player) == null);
        if (historyFind.Trim().Length > 0)
        {
            var find = historyFind.Trim();
            query = query.Where(c => c.Player.Contains(find, StringComparison.OrdinalIgnoreCase)
                                     || ContactLabel(c.Player).Contains(find, StringComparison.OrdinalIgnoreCase)
                                     || NoteFor(c.Player).Contains(find, StringComparison.OrdinalIgnoreCase));
        }

        var desc = settings.HistoryDescending;
        IOrderedEnumerable<LogSummary> sorted = settings.HistorySort switch
        {
            SortFirst => desc ? query.OrderByDescending(c => c.First) : query.OrderBy(c => c.First),
            SortName => desc ? query.OrderByDescending(c => c.Player, StringComparer.OrdinalIgnoreCase) : query.OrderBy(c => c.Player, StringComparer.OrdinalIgnoreCase),
            SortMessages => desc ? query.OrderByDescending(c => c.Messages) : query.OrderBy(c => c.Messages),
            _ => desc ? query.OrderByDescending(c => c.Last) : query.OrderBy(c => c.Last),
        };
        return sorted.ThenBy(c => c.Player, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void DrawSearchPanel()
    {
        var submit = false;
        ImGui.SetNextItemWidth(-1);
        submit |= ImGui.InputTextWithHint("##searchWord", "Word or phrase", ref searchWord, 100, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SetNextItemWidth(-1);
        submit |= ImGui.InputTextWithHint("##searchPerson", "Person or note (optional)", ref searchPerson, 60, ImGuiInputTextFlags.EnterReturnsTrue);
        var go = ImGui.CalcTextSize("Search").X + ImGui.GetStyle().FramePadding.X * 2;
        var half = MathF.Floor((ImGui.GetContentRegionAvail().X - go - 10f) / 2f);
        ImGui.SetNextItemWidth(half);
        submit |= ImGui.InputTextWithHint("##searchFrom", "From date", ref searchFrom, 12, ImGuiInputTextFlags.EnterReturnsTrue);
        if (ImGui.IsItemHovered()) Theme.Tip("Like 2026-12-20. Leave it empty for no limit.");
        ImGui.SameLine(0f, 5f);
        ImGui.SetNextItemWidth(half);
        submit |= ImGui.InputTextWithHint("##searchTo", "To date", ref searchTo, 12, ImGuiInputTextFlags.EnterReturnsTrue);
        if (ImGui.IsItemHovered()) Theme.Tip("Like 2026-12-20. Leave it empty for no limit.");
        ImGui.SameLine(0f, 5f);
        if (Theme.PrimaryButton("Search##searchGo")) submit = true;
        if (submit && !searching) RunSearch();
        Theme.Hint(searchStatus.Length > 0 ? searchStatus : "Looks through every conversation. Click a result to jump to it.");

        var hits = searchHits;
        if (hits.Count == 0) return;
        if (ImGui.BeginChild("##searchResults", Vector2.Zero, false))
        {
            for (var i = 0; i < hits.Count; i++)
            {
                if (MessageRow(i, hits[i].Player, hits[i].Entry)) OpenHit(hits[i]);
            }
        }

        ImGui.EndChild();
    }

    /// <summary>Text cut short with "..." so it fits.</summary>
    private static string Fitted(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width) return text;
        var (low, high) = (0, text.Length);
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (ImGui.CalcTextSize(text[..mid] + "...").X <= width) low = mid;
            else high = mid - 1;
        }

        if (low > 0 && char.IsHighSurrogate(text[low - 1])) low--;
        return text[..low].TrimEnd() + "...";
    }

    /// <summary>One message in a list of results: whose chat and when, then the text on up to two lines. True when clicked.</summary>
    private bool MessageRow(int index, string player, LogEntry entry, string mark = "")
    {
        const float pad = 6f;
        var settings = config.Messenger;
        var line = ImGui.GetTextLineHeight();
        var width = ImGui.GetContentRegionAvail().X;
        var text = $"{(entry.Mine ? MyDisplayName(settings) : ShortName(entry.Speaker))}: {entry.Text}";
        var lines = WrapText(text, width - pad * 2, width - pad * 2);
        var rows = Math.Min(2, lines.Length);
        var pos = ImGui.GetCursorScreenPos();
        var chosen = viewerHighlight != null && player == historyKey && viewerHighlight == entry;
        var clicked = ImGui.Selectable($"##hit{index}", chosen, ImGuiSelectableFlags.None, new Vector2(0, line * (rows + 1) + pad));
        if (!ImGui.IsItemVisible()) return clicked;
        if (ImGui.IsItemHovered()) Theme.Tip($"{ContactLabel(player)}, {Moment(entry.Time, settings)}\n{entry.Text}\n\nClick to jump to this message");

        var dl = ImGui.GetWindowDrawList();
        var when = $"{DateOf(entry.Time)} {(entry.Time.Length >= 16 ? entry.Time[11..16] : "")}".Trim();
        var whenWidth = ImGui.CalcTextSize(when).X;
        dl.AddText(pos + new Vector2(pad, pad / 2f), Theme.U(Theme.Cyan), Fitted(mark + ShortName(ContactLabel(player)), width - whenWidth - pad * 3));
        dl.AddText(pos + new Vector2(width - whenWidth - pad, pad / 2f), Theme.U(Theme.Dim), when);
        for (var i = 0; i < rows; i++)
        {
            // The last line shown stands for everything that is left.
            var part = i == rows - 1 && lines.Length > rows
                ? Fitted(text[lines[i].Start..].Replace('\n', ' '), width - pad * 2)
                : text.Substring(lines[i].Start, lines[i].Length);
            dl.AddText(pos + new Vector2(pad, pad / 2f + line * (i + 1)), Theme.U(Theme.Body), part);
        }

        return clicked;
    }

    /// <summary>The note you keep on this contact, such as "raid lead, Tuesdays". It is saved a moment after you stop typing.</summary>
    private void DrawNoteEditor(string key)
    {
        if (noteFor != key)
        {
            FlushNote(true);
            noteFor = key;
            noteDraft = NoteFor(key);
            noteDirty = false;
        }

        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##contactNote", "Note about this contact, e.g. raid lead, Tuesdays", ref noteDraft, 200))
        {
            noteDirty = true;
            noteEditedAt = Environment.TickCount64;
        }
    }

    private string? deleteAsk;
    private bool deleteAskOpen;
    private bool deleteNotesToo;

    /// <summary>The right-click menu of someone in the people list.</summary>
    private void DrawContactMenu(string key)
    {
        if (!ImGui.BeginPopupContextItem($"##menu{key}")) return;
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Cyan);
        ImGui.TextUnformatted(ContactLabel(key));
        ImGui.PopStyleColor();
        ImGui.Separator();
        if (config.Messenger.Enabled && ImGui.Selectable("Open in messenger")) OpenConversation(key);
        if (ImGui.Selectable("Read the conversation") && key != historyKey) SelectContact(key);
        if (key.Contains('@') && ImGui.Selectable("Person card")) OpenCard(key);
        if (ImGui.Selectable("Copy name")) CopyText(key);
        ImGui.Separator();
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Magenta);
        if (ImGui.Selectable("Delete conversation..."))
        {
            deleteAsk = key;
            deleteAskOpen = true;
            deleteNotesToo = false;
        }

        ImGui.PopStyleColor();
        ImGui.EndPopup();
    }

    /// <summary>Asks before a conversation is deleted, since that can't be undone.</summary>
    private void DrawDeleteAsk()
    {
        if (deleteAskOpen)
        {
            deleteAskOpen = false;
            ImGui.OpenPopup("##deleteConversation");
        }

        if (deleteAsk is not { } key || !ImGui.BeginPopup("##deleteConversation")) return;
        var count = contacts.FirstOrDefault(c => c.Player == key)?.Messages ?? 0;
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Magenta);
        ImGui.TextUnformatted("DELETE THIS CONVERSATION?");
        ImGui.PopStyleColor();
        ImGui.TextUnformatted($"{ContactLabel(key)}: {count:N0} messages.\nThis can't be undone.");
        var facts = FriendFor(key)?.Facts.Count ?? 0;
        if (NoteFor(key).Length > 0 || facts > 0)
        {
            ImGui.Checkbox(facts > 0 ? "Also forget my note and what is remembered about them" : "Also delete my note about them", ref deleteNotesToo);
        }

        if (Theme.DangerButton("Delete"))
        {
            DeleteConversation(key, deleteNotesToo);
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (Theme.Quiet("Cancel")) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    /// <summary>Deletes someone's log from the disk, and clears it from every place that shows it. New messages start a new log.</summary>
    private void DeleteConversation(string key, bool notesToo)
    {
        try
        {
            history.Delete(key);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning(e, "Could not delete the chat log");
            historyStatus = $"Could not delete it: {e.Message}";
            return;
        }

        if (string.Equals(historyKey, key, StringComparison.OrdinalIgnoreCase))
        {
            FlushNote(true);
            ClearSelection();
            historyKey = null;
            viewer = null;
            viewerAll = [];
            viewerHighlight = null;
        }

        if (conversations.TryGetValue(key, out var convo))
        {
            convo.Messages.Clear();
            convo.Heights.Clear();
            convo.Sent.Clear();
            convo.Recall = -1;
            convo.Recalled = null;
            convo.Unread = 0;
            convo.CatchUp = null;
            convo.CaughtUpTo = null;
        }

        contacts = contacts.Where(c => !string.Equals(c.Player, key, StringComparison.OrdinalIgnoreCase)).ToList();
        searchHits = searchHits.Where(h => !string.Equals(h.Player, key, StringComparison.OrdinalIgnoreCase)).ToList();
        askCited = askCited.Where(c => !string.Equals(c.Player, key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (string.Equals(cardFor, key, StringComparison.OrdinalIgnoreCase)) { card = null; cardReadAt = 0; }
        historyDirty = todayDirty = true;
        quietFriends = quietFriends.Where(f => !string.Equals(f.Player, key, StringComparison.OrdinalIgnoreCase)).ToList();
        plans = plans.Where(p => !string.Equals(p.Player, key, StringComparison.OrdinalIgnoreCase)).ToList();
        quietReadAt = 0;
        today = today with
        {
            ForYou = today.ForYou.Where(c => !string.Equals(c.Player, key, StringComparison.OrdinalIgnoreCase)).ToList(),
            ForThem = today.ForThem.Where(c => !string.Equals(c.Player, key, StringComparison.OrdinalIgnoreCase)).ToList(),
        };

        lock (friendGate) friendActivity.Remove(key); // Nothing left to learn from.
        if (!notesToo) return;
        if (noteFor == key) { noteFor = ""; noteDirty = false; }
        SaveNote(key, "");
        if (string.Equals(cardFor, key, StringComparison.OrdinalIgnoreCase)) cardNoteDirty = false;
        lock (friendGate) { friends.Remove(key); friendForgets++; }
        SaveFriends();
    }

    private void DrawContactList()
    {
        const float pad = 6f;
        var settings = config.Messenger;
        var cacheKey = HashCode.Combine(contacts.GetHashCode(), historyFind, settings.HistorySort, settings.HistoryDescending, settings.HistoryShowChannels, config.ContactNotes.Count);
        if (cacheKey != shownKey)
        {
            shownKey = cacheKey;
            shownContacts = FilterContacts();
        }

        if (!ImGui.BeginChild("##contacts", Vector2.Zero, false))
        {
            ImGui.EndChild();
            return;
        }

        if (shownContacts.Count == 0 && !contactsLoading) Theme.Hint(contacts.Count == 0 ? "No logs yet. They start with your next tell." : "Nobody matches.");
        var line = ImGui.GetTextLineHeight();
        var width = ImGui.GetContentRegionAvail().X;
        var dl = ImGui.GetWindowDrawList();
        foreach (var contact in shownContacts)
        {
            // Name and when, then your note or how much you wrote.
            var pos = ImGui.GetCursorScreenPos();
            if (ImGui.Selectable($"##row{contact.Player}", contact.Player == historyKey, ImGuiSelectableFlags.AllowDoubleClick, new Vector2(0, line * 2 + pad)))
            {
                if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && settings.Enabled) OpenConversation(contact.Player);
                else if (contact.Player != historyKey) SelectContact(contact.Player);
            }

            DrawContactMenu(contact.Player);

            if (!ImGui.IsItemVisible()) continue;
            var note = NoteFor(contact.Player);
            if (ImGui.IsItemHovered())
            {
                Theme.Tip($"{contact.Player}\n{(note.Length > 0 ? note + "\n" : "")}First talked {Moment(contact.FirstTime, settings)}\nLast talked {Moment(contact.LastTime, settings)}\n" +
                                 $"{contact.Messages:N0} messages, {contact.Days:N0} days, log {FormatSize(contact.Bytes)}" +
                                 (settings.Enabled ? "\nDouble-click to open in the messenger" : "") + "\nRight-click for more");
            }

            var when = settings.HistorySort == SortFirst ? DateOf(contact.FirstTime) : Ago(contact.Last);
            var whenWidth = ImGui.CalcTextSize(when).X;
            dl.AddText(pos + new Vector2(pad, pad / 2f), Theme.U(Theme.Bright), Fitted(ContactLabel(contact.Player), width - whenWidth - pad * 3));
            dl.AddText(pos + new Vector2(width - whenWidth - pad, pad / 2f), Theme.U(Theme.Dim), when);
            var second = note.Length > 0 ? note : $"{contact.Messages:N0} messages";
            dl.AddText(pos + new Vector2(pad, pad / 2f + line), Theme.U(note.Length > 0 ? Theme.Cyan : Theme.Dim), Fitted(second, width - pad * 2));
        }

        ImGui.EndChild();
    }

    // ---- One conversation ------------------------------------------------------------------------------------

    private void DrawHistoryViewer()
    {
        var settings = config.Messenger;
        ImGui.Spacing();
        if (historyKey == null || viewer == null)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
            ImGui.TextWrapped("Pick someone on the left to read everything you have said to each other.");
            ImGui.PopStyleColor();
            return;
        }

        // A message arrived while this is open: read the log again.
        if (history.Count(historyKey) != viewerLines) RefreshViewer();
        if (viewer == null) return;

        var summary = contacts.FirstOrDefault(c => c.Player == historyKey);
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Cyan);
        ImGui.TextUnformatted(ContactLabel(historyKey));
        ImGui.PopStyleColor();
        if (summary != null)
        {
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
            ImGui.TextUnformatted(Fitted($"{summary.Messages:N0} messages over {summary.Days:N0} days, last {Ago(summary.Last)}", ImGui.GetContentRegionAvail().X));
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
            {
                Theme.Tip($"First talked {Moment(summary.FirstTime, settings)}\nLast talked {Moment(summary.LastTime, settings)}\n" +
                                 $"{summary.Mine:N0} messages from you, {summary.Messages - summary.Mine:N0} from them\nLog {FormatSize(summary.Bytes)}");
            }
        }

        DrawNoteEditor(historyKey);
        DrawFriendMemory(historyKey);

        const float between = 5f;
        var words = ToolWidth("Messenger", true) + ToolWidth("Copy", true) + ToolWidth("Export", true) + ToolWidth("Exports folder", true) + between * 3
                    <= ImGui.GetContentRegionAvail().X;
        if (settings.Enabled)
        {
            if (ToolButton("##hMessenger", FontAwesomeIcon.CommentDots, "Messenger", "Open this conversation in the messenger", words, main: true, themed: true)) OpenConversation(historyKey);
            ImGui.SameLine(0f, between);
        }

        if (ToolButton("##hCopy", FontAwesomeIcon.Copy, "Copy", "Copy the messages listed below, oldest first", words, themed: true)) CopyShown();
        ImGui.SameLine(0f, between);
        if (ToolButton("##hExport", FontAwesomeIcon.FileExport, "Export", "Save the messages listed below as a text file", words, themed: true)) ExportShown();
        ImGui.SameLine(0f, between);
        if (ToolButton("##hFolder", FontAwesomeIcon.FolderOpen, "Exports folder", "Open the folder with your exported files", words, themed: true)) OpenFolder(ExportFolder());
        if (historyStatus.Length > 0)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
            ImGui.TextWrapped(historyStatus);
            ImGui.PopStyleColor();
            if (exportedPath != null && ImGui.IsItemHovered()) Theme.Tip(exportedPath);
        }

        // Narrow it down: by text, by day, and which end to start from.
        var check = ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize("Newest first").X;
        var boxes = Math.Max(120f, ImGui.GetContentRegionAvail().X - check - between * 2);
        ImGui.SetNextItemWidth(MathF.Floor(boxes * 0.52f));
        if (ImGui.InputTextWithHint("##viewerFind", "Search this conversation", ref viewerFind, 100)) ApplyViewerFilter();
        ImGui.SameLine(0f, between);
        DrawDayPicker(MathF.Floor(boxes * 0.48f));
        ImGui.SameLine(0f, between);
        var newest = settings.HistoryNewestFirst;
        if (ImGui.Checkbox("Newest first", ref newest))
        {
            settings.HistoryNewestFirst = newest;
            PluginInterface.SavePluginConfig(config);
            ApplyViewerFilter();
        }

        var shown = viewer.Messages.Count;
        if (viewerDay.Length > 0 || viewerFind.Length > 0)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
            ImGui.TextWrapped($"{shown:N0} of {viewerAll.Count:N0} messages." + (viewerFind.Length > 0 && shown > 0 ? " Click one to see it in the whole conversation." : ""));
            ImGui.PopStyleColor();
        }

        if (!ImGui.BeginChild("##historyMessages", Vector2.Zero, !settings.XimStyle))
        {
            ImGui.EndChild();
            return;
        }

        ImGui.SetWindowFontScale(settings.FontScale);
        if (shown == 0)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
            ImGui.TextUnformatted(viewerAll.Count == 0 ? "This log is empty." : "No messages match.");
            ImGui.PopStyleColor();
        }
        else
        {
            viewerAtEnd = settings.HistoryNewestFirst ? ImGui.GetScrollY() <= 4f : ImGui.GetScrollY() >= ImGui.GetScrollMaxY() - 4f;
            DrawMessages(viewer);
            if (ImGui.BeginPopupContextWindow("##historyContext"))
            {
                DrawTextMenuItems(viewer);
                if (ImGui.Selectable("Copy shown messages")) CopyShown();
                ImGui.EndPopup();
            }

            // After opening or filtering, start at the newest message (or the top when newest comes first).
            if (viewerSnap > 0 && viewerJump <= 0)
            {
                viewerSnap--;
                if (settings.HistoryNewestFirst) ImGui.SetScrollY(0f);
                else ImGui.SetScrollHereY(1f);
            }
        }

        ImGui.EndChild();
    }

    private void DrawDayPicker(float width)
    {
        var label = viewerDay.Length == 0
            ? $"All days ({viewerDays.Count:N0})"
            : $"{DayLabel(viewerDay)} ({viewerDays.FirstOrDefault(d => d.Date == viewerDay).Count:N0})";
        ImGui.SetNextItemWidth(width);
        if (!ImGui.BeginCombo("##viewerDay", label)) return;

        if (ImGui.Selectable($"All days ({viewerDays.Count:N0})", viewerDay.Length == 0))
        {
            viewerDay = "";
            ApplyViewerFilter();
        }

        // Dates are listed in the same direction as the messages.
        var days = config.Messenger.HistoryNewestFirst ? Enumerable.Reverse(viewerDays) : viewerDays;
        foreach (var (date, count) in days)
        {
            if (!ImGui.Selectable($"{DayLabel(date)}   ({count:N0})##day{date}", date == viewerDay)) continue;
            viewerDay = date;
            ApplyViewerFilter();
        }

        ImGui.EndCombo();
    }

    // ---- Copy and export -------------------------------------------------------------------------------------

    /// <summary>The messages being shown, oldest first, whatever order they are listed in.</summary>
    private IEnumerable<LogEntry> ShownOldestFirst() =>
        viewer == null ? [] : config.Messenger.HistoryNewestFirst ? Enumerable.Reverse(viewer.Messages) : viewer.Messages;

    private string FormatConversation(string title, IEnumerable<LogEntry> entries)
    {
        var settings = config.Messenger;
        var myName = MyDisplayName(settings);
        var list = entries.ToList();
        var text = new StringBuilder();
        text.AppendLine($"Chat history with {title}");
        text.AppendLine($"Saved {ChatHistory.Stamp(DateTime.Now)[..16]}, {list.Count:N0} messages");
        text.AppendLine();
        foreach (var e in list)
            text.AppendLine($"[{DateOf(e.Time)} {Clock(e.Time, settings)}] {(e.Mine ? myName : e.Speaker)}: {e.Text}");
        return text.ToString();
    }

    private void CopyShown()
    {
        if (historyKey == null) return;
        var entries = ShownOldestFirst().ToList();
        historyStatus = CopyText(FormatConversation(ContactLabel(historyKey), entries))
            ? $"Copied {entries.Count:N0} messages."
            : "Could not copy: another program is using the clipboard. Try again.";
        exportedPath = null;
    }

    private string ExportFolder() => Path.Combine(PluginInterface.GetPluginConfigDirectory(), "exports");

    private void ExportShown()
    {
        if (historyKey == null) return;
        try
        {
            var folder = ExportFolder();
            Directory.CreateDirectory(folder);
            var safe = string.Concat(historyKey.Split(Path.GetInvalidFileNameChars()));
            var path = Path.Combine(folder, $"{safe} {ChatHistory.Stamp(DateTime.Now).Replace(":", "")}.txt");
            var entries = ShownOldestFirst().ToList();
            File.WriteAllText(path, FormatConversation(ContactLabel(historyKey), entries), Encoding.UTF8);
            exportedPath = path;
            historyStatus = $"Saved {entries.Count:N0} messages to {Path.GetFileName(path)}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning(e, "Could not export the chat history");
            historyStatus = $"Could not save: {e.Message}";
        }
    }

    private void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
        }
        catch (Exception e)
        {
            Log.Warning(e, "Could not open the folder");
            historyStatus = $"Could not open the folder: {e.Message}";
        }
    }

    // ---- Wording ---------------------------------------------------------------------------------------------

    private static string ContactLabel(string key) => ChatChannel.ByKey(key)?.Label ?? key;

    /// <summary>"2026-12-12 9:05:09 PM", using your clock setting.</summary>
    private static string Moment(string time, MessengerSettings settings) => $"{DateOf(time)} {Clock(time, settings)}";

    private static string DayLabel(string date) =>
        DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? $"{date} ({day.ToString("ddd", CultureInfo.CurrentCulture)})"
            : date;

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:F1} KB",
        _ => $"{bytes / 1024.0 / 1024.0:F1} MB",
    };

    /// <summary>"3 days ago", "yesterday", "2 months ago".</summary>
    private static string Ago(DateTime then) => Ago(DateTime.Now - then);

    private static string Ago(TimeSpan span)
    {
        static string Unit(double value, string unit) => $"{(int)value} {unit}{((int)value == 1 ? "" : "s")} ago";
        if (span.TotalSeconds < 60) return "just now";
        if (span.TotalMinutes < 60) return Unit(span.TotalMinutes, "minute");
        if (span.TotalHours < 24) return Unit(span.TotalHours, "hour");
        if (span.TotalDays < 2) return "yesterday";
        if (span.TotalDays < 30) return Unit(span.TotalDays, "day");
        if (span.TotalDays < 365) return Unit(span.TotalDays / 30, "month");
        return Unit(span.TotalDays / 365, "year");
    }
}
