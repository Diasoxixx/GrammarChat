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
            if (!IsGap(text[i]) || (i + 1 < text.Length && IsGap(text[i + 1]))) continue;
            list.Add(text[start..(i + 1)]);
            start = i + 1;
        }

        if (start < text.Length) list.Add(text[start..]);
        return list;
    }

    /// <summary>Spaces and line breaks both end a word, and stay with it.</summary>
    private static bool IsGap(char c) => c is ' ' or '\n';

    /// <summary>Two words count as the same when only the trailing space differs ("end " and "end").</summary>
    private static bool Same(string a, string b) => a.TrimEnd(' ') == b.TrimEnd(' ');

    /// <summary>The comparison, with neighbouring removed and added words joined into one change.</summary>
    public static List<DiffPart> Compare(string original, string suggestion)
    {
        var a = Tokens(original);
        var b = Tokens(suggestion);

        // Longest common run of words (dynamic programming). Chat messages are short, so this is cheap.
        var table = new int[a.Count + 1, b.Count + 1];
        for (var i = a.Count - 1; i >= 0; i--)
        for (var j = b.Count - 1; j >= 0; j--)
            table[i, j] = Same(a[i], b[j]) ? table[i + 1, j + 1] + 1 : Math.Max(table[i + 1, j], table[i, j + 1]);

        var parts = new List<DiffPart>();
        List<string> oldRun = [], newRun = [];

        void Flush()
        {
            if (oldRun.Count == 0 && newRun.Count == 0) return;
            if (oldRun.Count == newRun.Count)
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
            if (text.Length > 0 && !IsGap(text[text.Length - 1]) && !IsGap(piece[0])) text.Append(' ');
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
