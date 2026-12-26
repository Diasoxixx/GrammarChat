namespace GrammarChat;

/// <summary>
/// A short rule for one change in a suggestion, when there is a clear one. Simple rules for English on the PC, without the AI.
/// Says nothing when it isn't sure: no reason is better than a wrong one. Pure logic with no game code.
/// </summary>
public static class WhyChange
{
    private static readonly HashSet<string> Days = new("monday tuesday wednesday thursday friday saturday sunday january february april june july august september october november december".Split(' '));

    /// <summary>In these, 's is short for "is" or "has". In other words it may also show who something belongs to.</summary>
    private static readonly HashSet<string> IsShort = new("he she it that what there here who where when how".Split(' '));

    /// <summary>The reason for every change, in order. Empty where there is no clear one.</summary>
    public static string[] ForAll(IReadOnlyList<DiffPart> parts)
    {
        var reasons = new List<string>();
        var before = ""; // The suggestion's text just before this part.
        foreach (var part in parts)
        {
            if (part.Changed) reasons.Add(For(part.Old, part.New, before));
            if (part.New.Trim().Length > 0) before = part.New;
        }

        return reasons.ToArray();
    }

    /// <param name="before">What comes right before it. Empty at the start of the message.</param>
    public static string For(string old, string now, string before)
    {
        (old, now) = (Plain(old), Plain(now));
        var (from, to) = (Mistakes.Bare(old), Mistakes.Bare(now));
        var (low, high) = (from.ToLowerInvariant(), to.ToLowerInvariant());

        if (now.Length == 0)
            return low.Length > 0 && low == Mistakes.Bare(LastWord(Plain(before))).ToLowerInvariant() ? "It was there twice." : "";
        if (old.Length == 0) return high is "a" or "an" or "the" ? "English often needs \"a\", \"an\" or \"the\" before a thing." : "";
        if (from.Length == 0 || to.Length == 0) return "";
        if (Mistakes.Tip(low, high) is { Length: > 0 } tip) return tip;

        if (low == high)
        {
            if (from != to) return char.IsLower(from[0]) && char.IsUpper(to[0]) ? Capital(high, before) : "";
            return EndMark(old, now);
        }

        if (low.Replace("'", "") == high.Replace("'", "") && Short(high) is { Length: > 0 } meaning) return $"The ' stands for the letters left out: {(high.StartsWith("i'", StringComparison.Ordinal) ? "I" + high[1..] : high)} = {meaning}.";
        if (low.Replace(" ", "") == high.Replace(" ", "")) return high.Contains(' ') ? "Written as separate words." : "Written as one word.";
        if (low.Contains(' ') || high.Contains(' ')) return "";
        if (low.Length > 3 && low.Length == high.Length && low.Order().SequenceEqual(high.Order())) return "Two letters were swapped.";
        return "";
    }

    private static string Capital(string word, string before)
    {
        if (word == "i" || word.StartsWith("i'", StringComparison.Ordinal)) return "\"I\" always gets a capital.";
        if (Days.Contains(word)) return "Days and months get a capital.";
        return before.Trim().Length == 0 || before.TrimEnd()[^1] is '.' or '!' or '?' || before.EndsWith('\n') ? "A sentence starts with a capital." : "";
    }

    private static string EndMark(string old, string now)
    {
        if (old[^1] == now[^1]) return "";
        return now[^1] switch { '?' => "A question ends with a question mark.", '.' when char.IsLetterOrDigit(old[^1]) => "A sentence ends with a full stop.", _ => "" };
    }

    /// <summary>What a short form stands for: "don't" is "do not". Empty when it isn't one, or could be two things.</summary>
    private static string Short(string word)
    {
        var mark = word.IndexOf('\'');
        if (mark < 1) return "";
        var start = word[..mark];
        return word[mark..] switch
        {
            "'t" when word is "can't" => "cannot",
            "'t" when word is "won't" => "will not",
            "'t" when word is "ain't" or "shan't" => "",
            "'t" when start.EndsWith('n') && start.Length > 2 => start[..^1] + " not",
            "'re" => start + " are",
            "'ll" => start + " will",
            "'ve" => start + " have",
            "'m" when start == "i" => "I am",
            "'s" when start == "let" => "let us",
            "'s" when IsShort.Contains(start) => start + " is",
            _ => "",
        };
    }

    private static string Plain(string text) => text.Trim().Replace('\u2019', '\'');

    private static string LastWord(string text) => text.Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
}
