using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;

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
    private bool searchOpen;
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
        noteDirty = false;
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
        ImGui.SetNextWindowSizeConstraints(new Vector2(560, 400), new Vector2(float.MaxValue, float.MaxValue));
        using var theme = Theme.Push();
        var keepOpen = true;
        if (ImGui.Begin("Chat History###GrammarChatHistory", ref keepOpen))
        {
            DrawHistoryTop();
            DrawSearchPanel();
            DrawContactTable();
            DrawHistoryViewer();
            Theme.InnerGlow(false);
        }

        ImGui.End();
        if (keepOpen) return;

        // Closing frees the big conversation again.
        FlushNote(true);
        searchCancel?.Cancel();
        historyOpen = false;
        viewer = null;
        viewerAll = [];
        historyKey = null;
    }

    // ---- The list of people ------------------------------------------------------------------------------------

    private void DrawHistoryTop()
    {
        var settings = config.Messenger;
        ImGui.SetNextItemWidth(240);
        ImGui.InputTextWithHint("##historyFind", "Search people or notes", ref historyFind, 60);
        ImGui.SameLine();
        var channels = settings.HistoryShowChannels;
        if (ImGui.Checkbox("Channels", ref channels))
        {
            settings.HistoryShowChannels = channels;
            PluginInterface.SavePluginConfig(config);
        }

        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Also list Party, Free Company, Linkshells and the other channel logs");
        ImGui.SameLine();
        if (ImGui.SmallButton("Refresh")) RefreshContacts();

        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
        var total = contacts.Sum(c => (long)c.Messages);
        ImGui.TextUnformatted(contactsLoading && contacts.Count == 0
            ? "Reading logs..."
            : $"{shownContacts.Count:N0} conversations, {total:N0} messages in all logs");
        ImGui.PopStyleColor();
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

    private static ImGuiTableColumnFlags SortColumnFlags(int key, MessengerSettings settings)
    {
        var flags = ImGuiTableColumnFlags.None;
        // Names start A to Z. Everything else starts with the most recent or biggest.
        if (settings.HistorySort == key)
        {
            flags |= ImGuiTableColumnFlags.DefaultSort;
            if (settings.HistoryDescending) flags |= ImGuiTableColumnFlags.PreferSortDescending;
        }
        else if (key != SortName)
        {
            flags |= ImGuiTableColumnFlags.PreferSortDescending;
        }

        return flags;
    }

    private void DrawSearchPanel()
    {
        if (ImGui.SmallButton(searchOpen ? "Hide search##searchToggle" : "Search all logs##searchToggle")) searchOpen = !searchOpen;
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Find a word or phrase in every conversation, for one person or between two dates");
        ImGui.SameLine();
        if (ImGui.SmallButton(askOpen ? "Hide AI##askToggle" : "Ask the AI##askToggle")) askOpen = !askOpen;
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Ask a question and get an answer from your chat logs, with the lines it used");
        if (askOpen) DrawAskPanel();
        if (!searchOpen) return;

        var submit = false;
        ImGui.SetNextItemWidth(200);
        submit |= ImGui.InputTextWithHint("##searchWord", "Word or phrase", ref searchWord, 100, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(170);
        submit |= ImGui.InputTextWithHint("##searchPerson", "Person or note", ref searchPerson, 60, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(100);
        submit |= ImGui.InputTextWithHint("##searchFrom", "From date", ref searchFrom, 12, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(100);
        submit |= ImGui.InputTextWithHint("##searchTo", "To date", ref searchTo, 12, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        if (ImGui.SmallButton("Search##searchGo")) submit = true;
        if (submit && !searching) RunSearch();

        if (searchStatus.Length > 0)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
            ImGui.TextUnformatted(searchStatus + "  Dates look like 2026-12-20. Leave one empty for no limit.");
            ImGui.PopStyleColor();
        }

        var hits = searchHits;
        if (hits.Count == 0) return;
        var settings = config.Messenger;
        var height = Math.Clamp(hits.Count * (ImGui.GetTextLineHeight() + 6f) + 8f, 60f, Math.Max(120f, ImGui.GetContentRegionAvail().Y * 0.30f));
        if (!ImGui.BeginChild("##searchResults", new Vector2(0, height), true))
        {
            ImGui.EndChild();
            return;
        }

        for (var i = 0; i < hits.Count; i++)
        {
            var hit = hits[i];
            var who = hit.Entry.Mine ? MyDisplayName(settings) : hit.Entry.Speaker;
            var text = hit.Entry.Text.Length <= 110 ? hit.Entry.Text : hit.Entry.Text[..107] + "...";
            var line = $"{DateOf(hit.Entry.Time)} {Clock(hit.Entry.Time, settings)}   {ContactLabel(hit.Player)}   {who}: {text}";
            if (ImGui.Selectable($"{line}##hit{i}", hit.Player == historyKey && viewerHighlight != null && viewerHighlight == hit.Entry)) OpenHit(hit);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{hit.Entry.Text}\n\nClick to jump to this message in the conversation");
        }

        ImGui.EndChild();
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

        ImGui.SetNextItemWidth(Math.Min(420f, ImGui.GetContentRegionAvail().X));
        if (ImGui.InputTextWithHint("##contactNote", "Note about this contact, e.g. raid lead, Tuesdays", ref noteDraft, 200))
        {
            noteDirty = true;
            noteEditedAt = Environment.TickCount64;
        }
    }

    private void DrawContactTable()
    {
        var settings = config.Messenger;
        var cacheKey = HashCode.Combine(contacts.GetHashCode(), historyFind, settings.HistorySort, settings.HistoryDescending, settings.HistoryShowChannels, config.ContactNotes.Count);
        if (cacheKey != shownKey)
        {
            shownKey = cacheKey;
            shownContacts = FilterContacts();
        }

        var height = Math.Max(140f, ImGui.GetContentRegionAvail().Y * 0.38f);
        const ImGuiTableFlags flags = ImGuiTableFlags.Sortable | ImGuiTableFlags.ScrollY | ImGuiTableFlags.RowBg
                                      | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp
                                      | ImGuiTableFlags.NoSavedSettings;
        if (!ImGui.BeginTable("##contacts", 5, flags, new Vector2(0f, height), 0f)) return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Name", SortColumnFlags(SortName, settings), 2.2f, SortName);
        ImGui.TableSetupColumn("Last talked", SortColumnFlags(SortLast, settings), 2.6f, SortLast);
        ImGui.TableSetupColumn("First talked", SortColumnFlags(SortFirst, settings), 1.8f, SortFirst);
        ImGui.TableSetupColumn("Messages", SortColumnFlags(SortMessages, settings), 0.9f, SortMessages);
        ImGui.TableSetupColumn("Note", ImGuiTableColumnFlags.NoSort, 2.4f);
        ImGui.TableHeadersRow();

        // Clicking a header changes the sort. It is remembered for next time.
        var specs = ImGui.TableGetSortSpecs();
        if (!specs.IsNull && specs.SpecsDirty && specs.SpecsCount > 0)
        {
            var spec = specs.Specs;
            var key = (int)spec.ColumnUserID;
            var descending = spec.SortDirection == ImGuiSortDirection.Descending;
            if (key != settings.HistorySort || descending != settings.HistoryDescending)
            {
                settings.HistorySort = key;
                settings.HistoryDescending = descending;
                PluginInterface.SavePluginConfig(config);
            }

            specs.SpecsDirty = false;
        }

        foreach (var contact in shownContacts)
        {
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
            if (ImGui.Selectable($"{ContactLabel(contact.Player)}##row{contact.Player}", contact.Player == historyKey, ImGuiSelectableFlags.SpanAllColumns))
                SelectContact(contact.Player);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{contact.Player}\n{contact.Messages:N0} messages, {contact.Days:N0} days, log {FormatSize(contact.Bytes)}\nDouble-click to open in the messenger");
            if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && settings.Enabled) OpenConversation(contact.Player);

            ImGui.TableSetColumnIndex(1);
            ImGui.TextUnformatted($"{Moment(contact.LastTime, settings)}   {Ago(contact.Last)}");
            ImGui.TableSetColumnIndex(2);
            ImGui.TextUnformatted(Moment(contact.FirstTime, settings));
            ImGui.TableSetColumnIndex(3);
            ImGui.TextUnformatted(contact.Messages.ToString("N0", CultureInfo.CurrentCulture));
            ImGui.TableSetColumnIndex(4);
            var note = NoteFor(contact.Player);
            if (note.Length > 0)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
                ImGui.TextUnformatted(note);
                ImGui.PopStyleColor();
            }
        }

        ImGui.EndTable();
    }

    // ---- One conversation ------------------------------------------------------------------------------------

    private void DrawHistoryViewer()
    {
        var settings = config.Messenger;
        ImGui.Spacing();
        if (historyKey == null || viewer == null)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
            ImGui.TextWrapped("Pick someone above to read everything you have said to each other. Click a column header to sort by when you last talked, when you first talked, name, or how much you wrote.");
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
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
            ImGui.TextWrapped($"First talked {Moment(summary.FirstTime, settings)}   |   Last talked {Moment(summary.LastTime, settings)} ({Ago(summary.Last)})\n" +
                              $"{summary.Messages:N0} messages ({summary.Mine:N0} from you, {summary.Messages - summary.Mine:N0} from them) over {summary.Days:N0} days   |   log {FormatSize(summary.Bytes)}");
            ImGui.PopStyleColor();
        }

        DrawNoteEditor(historyKey);
        DrawFriendMemory(historyKey);

        if (settings.Enabled)
        {
            if (ImGui.SmallButton("Open in messenger")) OpenConversation(historyKey);
            ImGui.SameLine();
        }

        if (ImGui.SmallButton("Copy shown")) CopyShown();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Copies the messages listed below, oldest first");
        ImGui.SameLine();
        if (ImGui.SmallButton("Export to file")) ExportShown();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Saves the messages listed below as a text file");
        ImGui.SameLine();
        if (ImGui.SmallButton("Open exports folder")) OpenFolder(ExportFolder());
        if (historyStatus.Length > 0)
        {
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
            ImGui.TextUnformatted(historyStatus);
            ImGui.PopStyleColor();
            if (exportedPath != null && ImGui.IsItemHovered()) ImGui.SetTooltip(exportedPath);
        }

        // Narrow it down: by text, by day, and which end to start from.
        ImGui.SetNextItemWidth(230);
        if (ImGui.InputTextWithHint("##viewerFind", "Search this conversation", ref viewerFind, 100)) ApplyViewerFilter();
        ImGui.SameLine();
        DrawDayPicker();
        ImGui.SameLine();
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
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
            ImGui.TextUnformatted($"{shown:N0} of {viewerAll.Count:N0}");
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

    private void DrawDayPicker()
    {
        var label = viewerDay.Length == 0
            ? $"All days ({viewerDays.Count:N0})"
            : $"{DayLabel(viewerDay)} ({viewerDays.FirstOrDefault(d => d.Date == viewerDay).Count:N0})";
        ImGui.SetNextItemWidth(260);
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
        text.AppendLine($"Saved {DateTime.Now:yyyy-MM-dd HH:mm}, {list.Count:N0} messages");
        text.AppendLine();
        foreach (var e in list)
            text.AppendLine($"[{DateOf(e.Time)} {Clock(e.Time, settings)}] {(e.Mine ? myName : e.Speaker)}: {e.Text}");
        return text.ToString();
    }

    private void CopyShown()
    {
        if (historyKey == null) return;
        var entries = ShownOldestFirst().ToList();
        CopyText(FormatConversation(ContactLabel(historyKey), entries));
        historyStatus = $"Copied {entries.Count:N0} messages.";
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
            var path = Path.Combine(folder, $"{safe} {DateTime.Now:yyyy-MM-dd HHmmss}.txt");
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
