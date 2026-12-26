using System.Globalization;
using System.Text.RegularExpressions;

namespace GrammarChat;

/// <summary>Someone in the Today page: the newest messages nobody has answered yet, oldest first.</summary>
/// <param name="Asked">One of those messages is a question.</param>
public sealed record OpenChat(string Player, IReadOnlyList<LogEntry> Messages, bool Asked)
{
    public LogEntry Last => Messages[^1];
}

/// <summary>What the Today page shows, worked out from the ends of the chat logs.</summary>
public sealed record TodayList(IReadOnlyList<OpenChat> ForYou, IReadOnlyList<OpenChat> ForThem, IReadOnlyList<string> TalkedToday)
{
    public static readonly TodayList Empty = new([], [], []);
}

/// <summary>
/// Finds the tells you haven't answered, and the questions of yours nobody answered. It only reads the chat logs on your PC and
/// uses no AI. Pure logic with no game code.
/// </summary>
public static class Today
{
    /// <summary>Older than this and it is no longer something for today.</summary>
    public const int DaysForYou = 7;
    private const int DaysForThem = 3;

    private static readonly Regex Ends = new(
        @"^(?:ok(?:ay|i|ie)?|k+|kk|yes|yep|yeah|yup|sure|alright|cool|nice|great|perfect|ty+|tysm|tyvm|thx|thanks?(?: you| u| a lot| so much)?|np|no problem|no worries" +
        @"|you'?re welcome|yw|gg+s?|gn|gnight|good ?night|night|bye+|cya|see (?:you|ya|u)(?: (?:later|soon|then|there|tomorrow))?|later|take care|have fun|have a good (?:one|day|night|evening)" +
        @"|lol+|lmao+|xd+|(?:ha)+h?|(?:he)+h?|o7|o/|\\o|\^\^|<3|you too|u too|same|will do|got it|omw|brb)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex Asks = new(
        @"[?\u061F\uFF1F]|^(?:hey |hi |so |and |btw )?(?:can|could|would|will|do|did|are|is|have|when|what|where|who|why|how|wanna|want to|u|you) (?:you|u|we|i|it|is|are|free|up|wanna|want|need|coming|there|time|do|did|many|much)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>A message that closes a chat and expects nothing back: "ty", "see you later", "lol ok", "o7".</summary>
    public static bool IsClosing(string text)
    {
        // "ok ty!" and "haha, see you" are two closings in one message.
        var parts = Regex.Split(text.Trim(), @"[.!,~]+\s*").Select(p => p.Trim(' ', ')', '(', ':', ';', 'D')).Where(p => p.Length > 0).ToList();
        return parts.All(p => Ends.IsMatch(p) || p.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => Ends.IsMatch(w)));
    }

    public static bool IsQuestion(string text) => Asks.IsMatch(text.Trim());

    /// <param name="ends">The newest messages of each tell log, oldest first.</param>
    /// <param name="done">Per person, the time of the last message you ticked off.</param>
    public static TodayList Build(IEnumerable<(string Player, IReadOnlyList<LogEntry> Lines)> ends, IReadOnlyDictionary<string, string> done, DateTime now)
    {
        var forYou = new List<OpenChat>();
        var forThem = new List<OpenChat>();
        var talked = new List<(string Player, string Time)>();
        var since = ChatHistory.Stamp(now.AddDays(-DaysForYou));
        var sinceThem = ChatHistory.Stamp(now.AddDays(-DaysForThem));
        var day = ChatHistory.Stamp(now)[..10];

        foreach (var (player, lines) in ends)
        {
            if (lines.Count == 0 || !player.Contains('@')) continue;
            var last = lines[^1];
            if (last.Time.StartsWith(day, StringComparison.Ordinal)) talked.Add((player, last.Time));

            // Everything one side said since the other last spoke.
            var from = lines.Count - 1;
            while (from > 0 && lines[from - 1].Mine == last.Mine) from--;
            var run = lines.Skip(from).ToList();
            if (string.CompareOrdinal(last.Time, last.Mine ? sinceThem : since) < 0) continue;
            if (done.TryGetValue(player, out var ticked) && string.CompareOrdinal(last.Time, ticked) <= 0) continue;

            var asked = run.Any(e => IsQuestion(e.Text));
            if (last.Mine)
            {
                if (asked) forThem.Add(new OpenChat(player, run, true));
            }
            else if (asked || !run.All(e => IsClosing(e.Text))) forYou.Add(new OpenChat(player, run, asked));
        }

        // Questions first, then the newest.
        return new TodayList(
            forYou.OrderByDescending(c => c.Asked).ThenByDescending(c => c.Last.Time, StringComparer.Ordinal).ToList(),
            forThem.OrderByDescending(c => c.Last.Time, StringComparer.Ordinal).ToList(),
            talked.OrderByDescending(t => t.Time, StringComparer.Ordinal).Select(t => t.Player).ToList());
    }

    /// <summary>When a log line was written, or null for one that can't be read.</summary>
    public static DateTime? When(string time) =>
        DateTime.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.None, out var when) ? when : null;
}
