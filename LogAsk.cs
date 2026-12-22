using System.Text.RegularExpressions;

namespace GrammarChat;

/// <summary>One chat line given to the AI, numbered so its answer can point back to it.</summary>
public sealed record AskLine(int Number, string Player, LogEntry Entry);

/// <summary>
/// Chooses which chat lines to send with a question, within a size limit, and reads the line numbers an answer used.
/// Pure logic with no game code.
/// </summary>
public static class LogAsk
{
    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "what", "when", "where", "who", "whom", "why", "how", "did", "does", "was", "were", "are", "for", "you", "your",
        "they", "them", "their", "with", "from", "that", "this", "have", "has", "had", "about", "said", "say", "says", "tell", "told",
        "time", "any", "can", "could", "would", "should", "which", "there", "here", "then", "than", "into", "over", "last", "ever",
        "anything", "something", "talk", "talked", "chat", "message", "messages", "him", "her", "she", "his", "been", "being", "our",
        "out", "not", "but", "too", "very", "just", "like", "get", "got", "ask", "asked", "mention", "mentioned",
    };

    /// <summary>The words of a question worth looking for in the logs.</summary>
    public static List<string> Keywords(string question) =>
        Regex.Split(question, @"[^\p{L}\p{N}']+")
            .Where(w => w.Length >= 3 && !Stop.Contains(w))
            .Select(w => w.ToLowerInvariant()).Distinct().ToList();

    private static string Who(LogEntry e) => e.Mine ? "Me" : e.Speaker;

    private static string Stamp(string time) => time.Length >= 16 ? time[..16] : time;

    /// <summary>"#12 2026-12-08 20:00 Aya Kai: see you" (with the conversation in brackets when asking about everyone).</summary>
    public static string Format(AskLine line, bool everyone) =>
        everyone
            ? $"#{line.Number} {Stamp(line.Entry.Time)} [{line.Player}] {Who(line.Entry)}: {line.Entry.Text}"
            : $"#{line.Number} {Stamp(line.Entry.Time)} {Who(line.Entry)}: {line.Entry.Text}";

    private static int Cost(string player, LogEntry e, bool everyone) =>
        10 + 16 + Who(e).Length + 3 + e.Text.Length + (everyone ? player.Length + 3 : 0);

    /// <summary>
    /// Everything when it fits in maxChars. Otherwise the lines that contain a keyword (with the line before and after, up to
    /// 70 percent of the room), then the newest lines for the rest. The result is oldest first and numbered from 1.
    /// </summary>
    public static List<AskLine> Select(IReadOnlyList<(string Player, LogEntry Entry)> all, IReadOnlyList<string> keywords, int maxChars, bool everyone)
    {
        var chosen = new SortedSet<int>();
        var used = 0;
        var total = 0;
        for (var i = 0; i < all.Count; i++) total += Cost(all[i].Player, all[i].Entry, everyone);

        if (total <= maxChars)
        {
            for (var i = 0; i < all.Count; i++) chosen.Add(i);
        }
        else
        {
            bool Add(int index, int limit)
            {
                if (index < 0 || index >= all.Count || chosen.Contains(index)) return true;
                var cost = Cost(all[index].Player, all[index].Entry, everyone);
                if (used + cost > limit) return false;
                chosen.Add(index);
                used += cost;
                return true;
            }

            var matchLimit = (int)(maxChars * 0.7);
            for (var i = all.Count - 1; i >= 0 && keywords.Count > 0; i--)
            {
                var (player, entry) = all[i];
                if (!keywords.Any(k => entry.Text.Contains(k, StringComparison.OrdinalIgnoreCase)
                                       || Who(entry).Contains(k, StringComparison.OrdinalIgnoreCase))) continue;
                if (!Add(i, matchLimit)) break;
                if (i > 0 && all[i - 1].Player == player) Add(i - 1, matchLimit);
                if (i + 1 < all.Count && all[i + 1].Player == player) Add(i + 1, matchLimit);
            }

            for (var i = all.Count - 1; i >= 0; i--)
            {
                if (!Add(i, maxChars)) break;
            }
        }

        var list = new List<AskLine>();
        foreach (var index in chosen) list.Add(new AskLine(list.Count + 1, all[index].Player, all[index].Entry));
        return list;
    }

    /// <summary>The lines an answer pointed at, such as "[#12]" or "[#12, #15]", in the order they first appear.</summary>
    public static List<AskLine> Citations(string answer, IReadOnlyList<AskLine> lines)
    {
        var found = new List<AskLine>();
        foreach (Match match in Regex.Matches(answer, @"#(\d+)"))
        {
            if (!int.TryParse(match.Groups[1].Value, out var number) || number < 1 || number > lines.Count) continue;
            var line = lines[number - 1];
            if (found.All(f => f.Number != number)) found.Add(line);
        }

        return found;
    }
}
