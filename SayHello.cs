namespace GrammarChat;

/// <summary>Someone you used to talk to often and haven't for a while.</summary>
public sealed record QuietFriend(string Player, LogEntry Last, int Days);

/// <summary>
/// Finds friends you haven't talked to for a while, and writes a first line to start from. Only the chat logs on your PC, no AI.
/// Pure logic with no game code.
/// </summary>
public static class SayHello
{
    /// <summary>After this long it is no longer "a while".</summary>
    public const int MostDays = 180;
    /// <summary>What counts as a friend and not a passing chat: this many messages, on this many days, with both of you talking.</summary>
    private const int Messages = 30, ChatDays = 4;
    private const int Shown = 3;

    /// <summary>For people you never want to see here.</summary>
    public const string Never = "9999-12-31";

    /// <param name="skipped">Per person, the day (yyyy-MM-dd) until which they are not offered.</param>
    public static List<QuietFriend> Find(IEnumerable<(string Player, IReadOnlyList<LogEntry> Lines)> logs, IReadOnlyDictionary<string, string> skipped, int quietDays, DateTime now)
    {
        var today = FriendMemory.Day(now);
        var found = new List<(QuietFriend Friend, int Days)>();
        foreach (var (player, lines) in logs)
        {
            if (lines.Count < Messages || !player.Contains('@') || Today.When(lines[^1].Time) is not { } last) continue;
            var quiet = (now.Date - last.Date).Days;
            if (quiet < quietDays || quiet > MostDays) continue;
            if (skipped.TryGetValue(player, out var until) && string.CompareOrdinal(until, today) > 0) continue;
            var mine = lines.Count(e => e.Mine);
            if (mine * 5 < lines.Count || mine * 5 > lines.Count * 4) continue;
            var days = lines.Select(e => e.Time.Split(' ')[0]).Distinct().Count();
            if (days >= ChatDays) found.Add((new QuietFriend(player, lines[^1], quiet), days));
        }

        // The people you talked to on the most days come first.
        return found.OrderByDescending(f => f.Days).ThenBy(f => f.Friend.Player, StringComparer.Ordinal).Take(Shown).Select(f => f.Friend).ToList();
    }

    private static readonly string[] Lines =
    [
        "Hey {0}! It's been a while, how have you been?",
        "Hi {0}, long time no see! What have you been up to?",
        "Hey {0}, how are things? We haven't talked in ages.",
        "Hi {0}! Hope you're doing well. Want to do something together soon?",
        "Hey {0}, I was just thinking of you. How's it going?",
    ];

    /// <summary>A line to start from. Another number gives another line.</summary>
    public static string Draft(string player, int number) =>
        string.Format(System.Globalization.CultureInfo.InvariantCulture, Lines[number % Lines.Length], player.Split(' ', '@')[0]);
}
