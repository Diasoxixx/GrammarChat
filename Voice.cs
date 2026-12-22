using System.Text;
using System.Text.RegularExpressions;

namespace GrammarChat;

/// <summary>
/// Turns your own past messages into a short description of how you write, so replies can sound like you.
/// Pure logic with no game code.
/// </summary>
public static class Voice
{
    private static readonly Regex Link = new(@"https?://|www\.", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Emoticon = new(@"(:[)(DPp3o/]|;\)|<3|\bxd\b|\^_?\^)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly string[] Slang =
    [
        "lol", "lmao", "gg", "ggs", "ty", "thx", "np", "pls", "plz", "o7", "brb", "omw", "yep", "yeah", "nah", "ok", "okay",
        "haha", "hehe", "xd", "mb", "sry", "idk", "tbh", "imo", "rn", "wp", "glhf", "afk",
    ];

    /// <summary>
    /// Picks example messages from the ones you sent (oldest first in, newest first out), spread over your recent writing
    /// instead of the last few lines only. Skips commands, links, very short and very long lines, and repeats.
    /// </summary>
    public static List<string> Pick(IEnumerable<string> lines, int count)
    {
        count = Math.Max(1, count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usable = new List<string>();
        foreach (var raw in Enumerable.Reverse(lines))
        {
            var line = raw.Trim();
            if (line.Length < 12 || line.Length > 220 || line[0] == '/' || Link.IsMatch(line)) continue;
            if (!seen.Add(line)) continue;
            usable.Add(line);
            if (usable.Count >= count * 5) break;
        }

        if (usable.Count <= count) return usable;
        var picked = new List<string>();
        for (var i = 0; i < count; i++) picked.Add(usable[(int)((long)i * usable.Count / count)]);
        return picked;
    }

    /// <summary>Habits worked out from your messages, as short lines. Empty when there are too few messages to say anything.</summary>
    public static string Profile(IReadOnlyList<string> lines)
    {
        var real = lines.Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '/').ToList();
        if (real.Count < 5) return "";
        var total = (double)real.Count;
        var notes = new List<string>();

        var words = real.Average(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
        notes.Add(words < 5 ? "Short messages, about " + $"{words:0} words." : words < 11 ? $"Medium-length messages, about {words:0} words." : $"Longer messages, about {words:0} words.");

        var lower = real.Count(l => char.IsLower(l[0])) / total;
        if (lower >= 0.7) notes.Add("Usually starts a message with a lowercase letter.");
        else if (lower <= 0.2) notes.Add("Usually starts a message with a capital letter.");

        var ends = real.Count(l => ".!?".Contains(l[^1])) / total;
        if (ends >= 0.7) notes.Add("Usually ends a message with punctuation.");
        else if (ends <= 0.25) notes.Add("Rarely ends a message with a full stop or other punctuation.");

        var exclaim = real.Count(l => l.Contains('!')) / total;
        if (exclaim >= 0.25) notes.Add("Often uses exclamation marks.");
        if (real.Count(l => Emoticon.IsMatch(l)) / total >= 0.1) notes.Add("Sometimes uses emoticons such as :).");

        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in real)
        {
            foreach (var word in Regex.Split(line, @"[^\p{L}\p{N}']+"))
            {
                if (word.Length == 0 || !Slang.Contains(word, StringComparer.OrdinalIgnoreCase)) continue;
                counts[word] = counts.GetValueOrDefault(word) + 1;
            }
        }

        var favourite = counts.Where(c => c.Value >= Math.Max(3, real.Count / 33)).OrderByDescending(c => c.Value).Take(6).Select(c => c.Key).ToList();
        if (favourite.Count > 0) notes.Add("Words and slang I use: " + string.Join(", ", favourite) + ".");
        return string.Join('\n', notes.Select(n => "- " + n));
    }

    private static string Bullets(IEnumerable<string> examples) => string.Join('\n', examples.Select(e => "- " + e));

    /// <summary>The addition to a reply prompt.</summary>
    public static string ForReplies(IReadOnlyList<string> examples, string profile)
    {
        if (examples.Count == 0 && profile.Length == 0) return "";
        var text = new StringBuilder();
        text.Append("How I write. Below are real messages I sent in chat. Write the reply the way I would: my word choice, length, punctuation, capital letters and slang. ");
        text.Append("Do not copy them or mention them, and do not sound more formal or more casual than I do.\n");
        if (profile.Length > 0) text.Append("My habits:\n").Append(profile).Append('\n');
        if (examples.Count > 0) text.Append("Examples of my messages:\n").Append(Bullets(examples));
        return text.ToString().TrimEnd();
    }

    /// <summary>The addition to a grammar prompt: what is my own style and not a mistake.</summary>
    public static string ForGrammar(IReadOnlyList<string> examples, string profile)
    {
        if (examples.Count == 0 && profile.Length == 0) return "";
        var text = new StringBuilder();
        text.Append("My own voice. Below are real messages I wrote. Use them only to tell my style from real mistakes: keep my wording, slang, capital letters and punctuation habits, ");
        text.Append("fix only real errors, and do not make the message more formal. Never answer them or mention them.\n");
        if (profile.Length > 0) text.Append("My habits:\n").Append(profile).Append('\n');
        if (examples.Count > 0) text.Append("Examples of my messages:\n").Append(Bullets(examples));
        return text.ToString().TrimEnd();
    }
}
