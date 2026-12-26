using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrammarChat;

/// <summary>Your text compared with one suggestion, and which of the changes are taken so far.</summary>
public sealed class DiffReview
{
    public string Original { get; }
    public string Option { get; }
    public List<DiffPart> Parts { get; }
    public bool[] Taken { get; }
    /// <summary>A short rule for each change, or empty.</summary>
    public string[] Why { get; }

    public DiffReview(string original, string option)
    {
        Original = original;
        Option = option;
        Parts = WordDiff.Compare(original, option);
        Taken = new bool[WordDiff.ChangeCount(Parts)];
        Why = WhyChange.ForAll(Parts);
    }

    public int Count => Taken.Length;
    public int TakenCount => Taken.Count(t => t);
    public string Result => WordDiff.Merge(Parts, i => Taken[i]);

    public void SetAll(bool value) => Array.Fill(Taken, value);
}

/// <summary>Shows the differences between your text and a suggestion, so each change can be taken on its own.</summary>
public sealed partial class Plugin
{
    private static readonly Vector4 DiffAdd = new(0.30f, 0.85f, 0.45f, 1f);
    private static readonly Vector4 DiffRemove = new(1f, 0.42f, 0.45f, 1f);

    /// <summary>Keeps the review for this text and suggestion, making a new one only when either changed.</summary>
    private static DiffReview ReviewFor(ref DiffReview? slot, string original, string option)
    {
        if (slot == null || slot.Original != original || slot.Option != option) slot = new DiffReview(original, option);
        return slot;
    }

    /// <summary>
    /// Draws the text with every change as a small button: green once taken, red while your own words are kept.
    /// Click one to switch it. Returns the text to use when "Use this" is clicked, otherwise null.
    /// </summary>
    private string? DrawDiff(DiffReview review, string id, float width)
    {
        if (review.Count == 0)
        {
            Theme.Hint("Nothing to compare: the suggestion is the same as your text.");
            return null;
        }

        var style = ImGui.GetStyle();
        var space = ImGui.CalcTextSize(" ").X;
        var x = 0f;
        var gap = space; // None after a character of a language without spaces.
        var change = 0;

        // Words flow left to right and go down a line when they would pass the edge.
        void Place(float w)
        {
            if (x > 0f && x + w <= width) ImGui.SameLine(0f, gap);
            else x = 0f;
        }

        foreach (var part in review.Parts)
        {
            if (!part.Changed)
            {
                foreach (var token in WordDiff.Tokens(part.New))
                {
                    var shown = token.TrimEnd(' ', '\n');
                    var w = ImGui.CalcTextSize(shown).X;
                    Place(w);
                    ImGui.TextUnformatted(shown);
                    gap = token[^1] is ' ' or '\n' ? space : 0f;
                    x += w + gap;
                    if (token.Contains('\n')) x = 0f; // A line break in the text starts a new line here too.
                }

                continue;
            }

            var oldText = part.Old.Trim().Replace("\n", " / ");
            var newText = part.New.Trim().Replace("\n", " / ");
            var label = oldText.Length == 0 ? $"+ {newText}" : newText.Length == 0 ? $"- {oldText}" : $"{oldText} > {newText}";
            var taken = review.Taken[change];
            // A change longer than a line would run off the edge. The tip has all of it.
            label = Fitted(label, width - style.FramePadding.X * 2);
            if (gap == 0f) { gap = space; x += space; }
            var buttonWidth = ImGui.CalcTextSize(label).X + style.FramePadding.X * 2;
            Place(buttonWidth);

            var tint = taken ? DiffAdd : DiffRemove;
            ImGui.PushStyleColor(ImGuiCol.Button, Theme.A(tint, 0.30f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.A(tint, 0.50f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, Theme.A(tint, 0.65f));
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Bright);
            if (ImGui.SmallButton($"{label}##{id}{change}")) review.Taken[change] = !taken;
            ImGui.PopStyleColor(4);
            // Without the punctuation around it: "cant," would never match the word "cant".
            var mineWords = string.Join(' ', part.Old.Split([' ', '\n', ','], StringSplitOptions.RemoveEmptyEntries).Select(w => w.Trim('.', '!', '?', ';', ':', '"', '(', ')')).Where(w => w.Length > 0));
            if (mineWords.Length > 0 && ImGui.BeginPopupContextItem($"keep##{id}{change}"))
            {
                if (ImGui.Selectable($"Always keep \"{Short(mineWords)}\" (add to My words)"))
                {
                    LearnWord(mineWords);
                    review.Taken[change] = false;
                }

                ImGui.EndPopup();
            }
            if (ImGui.IsItemHovered())
            {
                var why = review.Why[change];
                Theme.Tip((why.Length > 0 ? why + "\n\n" : "") + (taken
                    ? $"Taken. Click to keep your own words instead.\nYours: {(oldText.Length == 0 ? "(nothing)" : oldText)}\nRight-click: always keep your words."
                    : $"Click to take this change.\nSuggested: {(newText.Length == 0 ? "(remove it)" : newText)}\nRight-click: always keep your words."));
            }

            x += buttonWidth + space;
            change++;
        }

        ImGui.Spacing();
        if (Theme.Quiet($"Take all##all{id}")) review.SetAll(true);
        ImGui.SameLine();
        if (Theme.Quiet($"Take none##none{id}")) review.SetAll(false);
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted($"{review.TakenCount} of {review.Count} taken");
        ImGui.PopStyleColor();

        string? result = null;
        ImGui.SameLine();
        if (Theme.PrimaryButton($"Use this##use{id}")) result = review.Result;
        if (ImGui.IsItemHovered()) Theme.Tip(review.Result);
        return result;
    }

    /// <summary>Little buttons for choosing which suggestion to compare, when there is more than one.</summary>
    private static int DrawReviewPicker(int selected, int count, string id)
    {
        if (count < 2) return 0;
        selected = Math.Clamp(selected, 0, count - 1);
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Compare with");
        ImGui.PopStyleColor();
        for (var i = 0; i < count; i++)
        {
            ImGui.SameLine();
            if (Theme.Quiet($"{i + 1}##{id}pick{i}", selected == i)) selected = i;
        }

        return selected;
    }
}
