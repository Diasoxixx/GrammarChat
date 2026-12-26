using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrammarChat;

/// <summary>
/// A small card about one person: your note, when you last spoke and what about, and what Friend memory knows.
/// Everything on it comes from your PC, without the AI.
/// </summary>
public sealed partial class Plugin
{
    private string? cardFor;
    private volatile PersonFacts? card;
    private volatile bool cardLoading;
    private int cardLines;
    private long cardReadAt;
    private bool cardFocus;
    private string cardNote = "";
    private bool cardNoteActive;
    /// <summary>You typed in the card's note since it was last saved.</summary>
    private bool cardNoteDirty;

    private void OpenCard(string key)
    {
        SaveCardNote();
        if (!string.Equals(cardFor, key, StringComparison.OrdinalIgnoreCase)) card = null;
        cardFor = key;
        cardNote = NoteFor(key);
        cardNoteActive = cardNoteDirty = false;
        cardFocus = true;
        cardReadAt = 0;
        cardLines = -1; // Someone else's count, if their log was busy, must not look like nothing new.
    }

    private void SaveCardNote()
    {
        if (cardFor is not { } key || !cardNoteDirty) return;
        cardNoteDirty = false;
        SaveNote(key, cardNote);
        // The history browser may have the same note open in its own box.
        if (string.Equals(noteFor, key, StringComparison.OrdinalIgnoreCase)) noteDraft = NoteFor(key);
    }

    /// <summary>Reads the log in the background when the card opens, and again after a new message.</summary>
    private void StepCard(string key)
    {
        var now = Environment.TickCount64;
        if (cardLoading || now - cardReadAt < 2000) return;
        var first = cardReadAt == 0;
        cardReadAt = now;
        try
        {
            var lines = history.Count(key);
            if (!first && lines == cardLines) return;
            cardLines = lines;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return; // The log is busy. Tried again in two seconds.
        }

        cardLoading = true;
        _ = Task.Run(() =>
        {
            try
            {
                var log = history.Lines(key).Select(l => ChatHistory.Parse(l, key)).OfType<LogEntry>().ToList();
                var facts = PersonCard.From(key, log);
                if (cardFor == key) card = facts;
            }
            catch (Exception e)
            {
                Log.Warning(e, "Could not read the chat log for the person card");
            }
            finally
            {
                cardLoading = false;
            }
        });
    }

    private void DrawPersonCard()
    {
        if (cardFor is not { } key) return;
        StepCard(key);
        ImGui.SetNextWindowSize(new Vector2(400, 0), ImGuiCond.Always);
        if (cardFocus) { ImGui.SetNextWindowFocus(); cardFocus = false; }
        using var theme = Theme.Push();
        var keepOpen = true;
        if (ImGui.Begin($"{ContactLabel(key)}###GrammarChatPerson", ref keepOpen, ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse))
        {
            DrawCardNote(key);
            if (card is { } facts) DrawCardFacts(facts);
            else Theme.Hint(cardLoading ? "Reading your chat..." : "No chat log with this person yet.");
            DrawCardMemory(key);

            ImGui.Spacing();
            if (config.Messenger.Enabled)
            {
                if (Theme.PrimaryButton("Message##card")) OpenConversation(key);
                ImGui.SameLine();
            }

            if (Theme.Quiet("Read everything##card")) OpenHistory(key);
            Theme.InnerGlow(false);
        }

        ImGui.End();
        if (keepOpen) return;
        SaveCardNote();
        cardFor = null;
        card = null;
    }

    private void DrawCardNote(string key)
    {
        // Follow changes made in the history browser, but never under your cursor.
        if (!cardNoteActive && !cardNoteDirty) cardNote = NoteFor(key);
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##cardNote", "Your note, e.g. raid lead, Tuesdays", ref cardNote, 200)) cardNoteDirty = true;
        cardNoteActive = ImGui.IsItemActive();
        if (ImGui.IsItemDeactivated()) SaveCardNote();
    }

    private void DrawCardFacts(PersonFacts facts)
    {
        var settings = config.Messenger;
        Heading("Last time you talked");
        Colored(Theme.Cyan, Today.When(facts.LastTime) is { } last ? Ago(last) : facts.LastTime);
        if (ImGui.IsItemHovered()) Theme.Tip(Moment(facts.LastTime, settings));
        ImGui.SameLine();
        Colored(Theme.Dim, $"{facts.LastChatMessages:N0} message{(facts.LastChatMessages == 1 ? "" : "s")}");
        foreach (var entry in facts.LastChat)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, entry.Mine ? Theme.Dim : Theme.Body);
            ImGui.TextWrapped($"{(entry.Mine ? "You" : ShortName(entry.Speaker))}: {entry.Text}");
            ImGui.PopStyleColor();
        }

        Heading("About your chats");
        if (facts.Topics.Count > 0) ImGui.TextWrapped("Comes up a lot: " + string.Join(", ", facts.Topics));
        if (facts.Usual.Length > 0) ImGui.TextWrapped($"You mostly talk {facts.Usual}.");
        Theme.Hint($"{facts.Messages:N0} messages over {facts.Days:N0} day{(facts.Days == 1 ? "" : "s")}, {facts.Mine:N0} from you. First talked {DateOf(facts.FirstTime)}.");
    }

    private void DrawCardMemory(string key)
    {
        if (!config.FriendMemory || FriendFor(key)?.Facts.Where(f => !f.Done).ToList() is not { Count: > 0 } facts) return;
        Heading("What I remember");
        foreach (var fact in facts) ImGui.TextWrapped($"- {fact.Fact}" + (fact.Due.Length > 0 ? $"  ({fact.Due})" : ""));
    }
}
