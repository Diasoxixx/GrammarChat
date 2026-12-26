using System.Text;

namespace GrammarChat;

/// <summary>One piece of a comparison: text both sides share, or a change from Old to New (either can be empty).</summary>
public sealed record DiffPart(string Old, string New, bool Changed);

/// <summary>
/// Compares your text with a suggestion word by word, so each change can be taken or left on its own.
/// Pure logic with no game or ImGui code, so it can be tested alone.
/// </summary>
public static class WordDiff
{
    /// <summary>Splits into words, each one keeping the spaces or line breaks that follow it, so joining the tokens gives the text back exactly.</summary>
    public static List<string> Tokens(string text)
    {
        var list = new List<string>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            // A word ends after its spaces. Chinese and Japanese have none, so there every character stands alone.
            var ends = IsGap(text[i]) || Spaceless(text[i]) || (i + 1 < text.Length && Spaceless(text[i + 1]));
            if (!ends || (i + 1 < text.Length && IsGap(text[i + 1]))) continue;
            list.Add(text[start..(i + 1)]);
            start = i + 1;
        }

        if (start < text.Length) list.Add(text[start..]);
        return list;
    }

    /// <summary>Spaces and line breaks both end a word, and stay with it.</summary>
    private static bool IsGap(char c) => c is ' ' or '\n';

    /// <summary>Chinese and Japanese writing, which puts no spaces between words. Korean does use them.</summary>
    private static bool Spaceless(char c) => c is >= '\u3000' and <= '\u30FF' or >= '\u3400' and <= '\u4DBF' or >= '\u4E00' and <= '\u9FFF' or >= '\uFF00' and <= '\uFFEF';

    /// <summary>Two words count as the same when only the trailing space differs ("end " and "end").</summary>
    private static bool Same(string a, string b) => a.TrimEnd(' ') == b.TrimEnd(' ');

    /// <summary>Two texts of about 2,000 words that share nothing. Beyond this it would take too long, and be no use to read.</summary>
    private const long MostWork = 4_000_000;

    /// <summary>The comparison, with neighbouring removed and added words joined into one change.</summary>
    public static List<DiffPart> Compare(string original, string suggestion)
    {
        var a = Tokens(original);
        var b = Tokens(suggestion);

        // What both start and end with needs no comparing. That is most of a long text.
        var parts = new List<DiffPart>();
        var lead = 0;
        while (lead < a.Count && lead < b.Count && Same(a[lead], b[lead])) lead++;
        for (var i = 0; i < lead; i++) parts.Add(new DiffPart(a[i], b[i], false));
        var tail = 0;
        while (tail < a.Count - lead && tail < b.Count - lead && Same(a[^(tail + 1)], b[^(tail + 1)])) tail++;
        var after = Enumerable.Range(0, tail).Select(i => new DiffPart(a[a.Count - tail + i], b[b.Count - tail + i], false)).ToList();
        a = a.GetRange(lead, a.Count - lead - tail);
        b = b.GetRange(lead, b.Count - lead - tail);
        if ((long)a.Count * b.Count > MostWork)
        {
            parts.Add(new DiffPart(string.Concat(a), string.Concat(b), true));
            parts.AddRange(after);
            return parts;
        }

        // Longest common run of words (dynamic programming). Chat messages are short, so this is cheap.
        var table = new int[a.Count + 1, b.Count + 1];
        for (var i = a.Count - 1; i >= 0; i--)
        for (var j = b.Count - 1; j >= 0; j--)
            table[i, j] = Same(a[i], b[j]) ? table[i + 1, j + 1] + 1 : Math.Max(table[i + 1, j], table[i, j + 1]);

        List<string> oldRun = [], newRun = [];

        void Flush()
        {
            if (oldRun.Count == 0 && newRun.Count == 0) return;
            if (oldRun.Count == newRun.Count && !oldRun.Concat(newRun).Any(w => Spaceless(w[0])))
            {
                // Same number of words on both sides: each word is its own change, so "i cant" to "I can't" is two.
                for (var k = 0; k < oldRun.Count; k++) parts.Add(new DiffPart(oldRun[k], newRun[k], true));
            }
            else
            {
                parts.Add(new DiffPart(string.Concat(oldRun), string.Concat(newRun), true));
            }

            oldRun.Clear();
            newRun.Clear();
        }

        int x = 0, y = 0;
        while (x < a.Count || y < b.Count)
        {
            if (x < a.Count && y < b.Count && Same(a[x], b[y]))
            {
                // A shared word is not a change, even when only its trailing space differs.
                Flush();
                parts.Add(new DiffPart(a[x], b[y], false));
                x++;
                y++;
            }
            else if (y >= b.Count || (x < a.Count && table[x + 1, y] >= table[x, y + 1]))
            {
                oldRun.Add(a[x++]);
            }
            else
            {
                newRun.Add(b[y++]);
            }
        }

        Flush();
        parts.AddRange(after);
        return parts;
    }

    /// <summary>
    /// The text with only the chosen changes taken. Shared parts stay, a taken change uses the suggestion's words,
    /// and a change left alone keeps yours. Changes are counted in the order they appear.
    /// </summary>
    public static string Merge(IReadOnlyList<DiffPart> parts, Func<int, bool> taken)
    {
        var text = new StringBuilder();
        var n = 0;

        // Every piece is whole words, so a space goes between two pieces when the first did not end with one.
        void Add(string piece)
        {
            if (piece.Length == 0) return;
            if (text.Length > 0 && !IsGap(text[text.Length - 1]) && !IsGap(piece[0]) && !Spaceless(text[text.Length - 1]) && !Spaceless(piece[0])) text.Append(' ');
            text.Append(piece);
        }

        foreach (var part in parts)
        {
            if (!part.Changed) Add(part.New);
            else Add(taken(n++) ? part.New : part.Old);
        }

        // Only the ends are trimmed: a word kept from the suggestion may bring a trailing space along.
        return text.ToString().Trim();
    }

    public static int ChangeCount(IEnumerable<DiffPart> parts) => parts.Count(p => p.Changed);
}
