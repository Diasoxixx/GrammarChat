using System.Globalization;
using Dalamud.Bindings.ImGui;

namespace GrammarChat;

/// <summary>The "My mistakes" page: what you get wrong most, counted from the suggestions you take.</summary>
public sealed partial class Plugin
{
    private const string MistakesPage = "My mistakes";
    private Mistakes? mistakeStore;
    private List<Mistake> mistakeList = [];
    private int mistakeVersion = -1;
    private bool mistakesClearArmed;

    private Mistakes MistakeLog => mistakeStore ??= new Mistakes(MistakesFile);
    private static string MistakesFile => Path.Combine(PluginInterface.GetPluginConfigDirectory(), "mistakes.json");

    /// <summary>Called when you take a grammar suggestion. Rewrites and translations don't count.</summary>
    private void NoteMistakes(string original, string taken)
    {
        if (config.TrackMistakes) MistakeLog.Add(original, taken, DateTime.Now);
    }

    /// <summary>Puts a suggestion of the message box's grammar check in the box.</summary>
    private void TakeSuggestion(Conversation convo, string text)
    {
        var check = convo.Check;
        if (SetMessengerText(convo, text) && check.Teaches) NoteMistakes(check.For, text);
    }

    private bool DrawMistakesPage()
    {
        var changed = false;
        var track = config.TrackMistakes;
        if (ImGui.Checkbox("Count my mistakes", ref track)) { config.TrackMistakes = track; changed = true; }
        Theme.Hint("Counts what a grammar suggestion fixed when you take it. It stays on your PC, uses no AI credit, and keeps only the words, not your messages.");

        var log = MistakeLog;
        if (mistakeVersion != log.Version)
        {
            mistakeVersion = log.Version;
            mistakeList = log.Top(50);
        }

        if (log.Taken == 0)
        {
            Theme.Notice(Theme.Cyan, "Nothing yet. Check a message and take a suggestion, and what it fixed shows here.");
            return changed;
        }

        var width = (ImGui.GetContentRegionAvail().X - 20f) / 3f;
        Theme.StatCard("Messages fixed", log.Taken.ToString("N0", CultureInfo.InvariantCulture), Theme.Cyan, width);
        ImGui.SameLine();
        Theme.StatCard("Missing capitals", log.Capitals.ToString("N0", CultureInfo.InvariantCulture), Theme.Violet, width);
        ImGui.SameLine();
        Theme.StatCard("Punctuation", log.Punctuation.ToString("N0", CultureInfo.InvariantCulture), Theme.Magenta, width);

        Heading("Words");
        if (mistakeList.Count == 0) Theme.Hint("No words yet, only capitals and punctuation.");
        foreach (var mistake in mistakeList) changed |= DrawMistake(log, mistake);

        ImGui.Spacing();
        Theme.Hint($"Counting since {log.Since}.");
        if (Theme.Quiet(mistakesClearArmed ? "Click again to start over##mistakes" : "Start over##mistakes"))
        {
            if (mistakesClearArmed) log.Clear();
            mistakesClearArmed = !mistakesClearArmed;
        }

        return changed;
    }

    private bool DrawMistake(Mistakes log, Mistake mistake)
    {
        var id = $"{mistake.From}>{mistake.To}";
        var changed = false;
        ImGui.AlignTextToFramePadding();
        Colored(Theme.Dim, $"{mistake.Count}x");
        ImGui.SameLine(48f);
        Colored(DiffRemove, mistake.From);
        ImGui.SameLine();
        Colored(Theme.Dim, ">");
        ImGui.SameLine();
        Colored(DiffAdd, mistake.To);
        if (ImGui.IsItemHovered()) Theme.Tip($"Last on {mistake.Last}");

        if (CanAutoFix(mistake))
        {
            ImGui.SameLine();
            if (Theme.Quiet($"Fix as I type##{id}"))
            {
                config.Shortcuts = (config.Shortcuts.TrimEnd() + $"\n{mistake.From}={mistake.To}").TrimStart();
                changed = true;
            }

            if (ImGui.IsItemHovered())
                Theme.Tip("Adds it to your autocorrect shortcuts, in the Grammar tab" + (config.AutocorrectTyping ? "" : ".\nThey work once \"Fix words as I type\" is on there"));
        }

        ImGui.SameLine();
        if (Theme.Quiet($"Remove##{id}")) log.Remove(mistake);
        if (ImGui.IsItemHovered()) Theme.Tip("Take it off this list");
        if (Mistakes.Tip(mistake.From, mistake.To) is { Length: > 0 } tip) Theme.Hint(tip);
        return changed;
    }

    /// <summary>Only for something that is never right as it is. "your" is a real word, so it can't be swapped blindly.</summary>
    private bool CanAutoFix(Mistake mistake)
    {
        if (!mistake.From.All(c => char.IsLetter(c) || c == '\'')) return false;
        if (shortcutText != config.Shortcuts)
        {
            shortcutText = config.Shortcuts;
            shortcuts = AutocorrectOptions.ParseShortcuts(shortcutText);
        }

        return !shortcuts.ContainsKey(mistake.From) && !(commonWords ??= LoadCommonWords()).Contains(mistake.From);
    }
}
