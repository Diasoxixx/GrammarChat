namespace GrammarChat;

/// <summary>What a chat log says about one person, for their card.</summary>
/// <param name="LastChat">The last lines of your last chat, oldest first.</param>
/// <param name="LastChatMessages">How many messages that chat had.</param>
/// <param name="Usual">"evening", "morning"... when most of your messages are from one part of the day, or empty.</param>
/// <param name="Topics">Words that came up in several messages lately, most common first.</param>
public sealed record PersonFacts(
    string FirstTime, string LastTime, int Messages, int Mine, int Days,
    IReadOnlyList<LogEntry> LastChat, int LastChatMessages, string Usual, IReadOnlyList<string> Topics);

/// <summary>Works out a person card from their chat log, without the AI. Pure logic with no game code.</summary>
public static class PersonCard
{
    private static readonly TimeSpan NewChat = TimeSpan.FromHours(2);

    /// <summary>Everyday chat words that say nothing about what you talked about. LogAsk already drops the smallest ones.</summary>
    private static readonly HashSet<string> Filler = new((
        "yeah yes yep yup okay okey haha hahaha hehe lmao lmfao thanks thank sorry please hello heya hey night morning evening tomorrow today tonight yesterday now later " +
        "soon will want wanna need going gonna gotta know think thought good great nice cool sure maybe really much many more most some still also back come coming came " +
        "make made look looks looking see seen sent send take took give gave done doing didn't don't doesn't isn't wasn't can't won't couldn't wouldn't it's i'm i'll i've " +
        "you're you'll that's there's what's let's he's she's they're we're gets getting feel feels well right wrong yet only even other another every everyone someone " +
        "people thing things stuff little long time times days week next first after before again always never because though while until without where these those " +
        "love hope wait mean means guess idea fine same pretty kind kinda sort actually probably already almost enough ready help work working try trying find found " +
        "keep left start started stop https http www com wish glad happy cute lol omg btw idk tbh imo pls plz thx tysm tyvm brb afk omw one two three all").Split(' '),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Null when the log has nothing in it.</summary>
    public static PersonFacts? From(string player, IReadOnlyList<LogEntry> log)
    {
        if (log.Count == 0) return null;
        var start = log.Count - 1;
        while (start > 0 && Today.When(log[start].Time) is { } later && Today.When(log[start - 1].Time) is { } earlier && later - earlier < NewChat) start--;

        return new PersonFacts(
            log[0].Time, log[^1].Time, log.Count, log.Count(e => e.Mine), log.Select(e => e.Time.Split(' ')[0]).Distinct().Count(),
            log.Skip(Math.Max(start, log.Count - 5)).ToList(), log.Count - start, UsualTime(log), Topics(player, log));
    }

    /// <summary>The part of the day at least half of your recent messages are from. Empty with too few to tell.</summary>
    private static string UsualTime(IReadOnlyList<LogEntry> log)
    {
        var hours = log.TakeLast(1000).Select(e => Today.When(e.Time)).OfType<DateTime>().Select(t => t.Hour).ToList();
        if (hours.Count < 20) return "";
        var top = hours.GroupBy(h => h switch { < 6 => "at night", < 12 => "in the morning", < 18 => "in the afternoon", _ => "in the evening" })
            .OrderByDescending(g => g.Count()).First();
        return top.Count() * 2 >= hours.Count ? top.Key : "";
    }

    private static List<string> Topics(string player, IReadOnlyList<LogEntry> log)
    {
        var names = player.Split(' ', '@');
        return log.TakeLast(300)
            .SelectMany(e => LogAsk.Keywords(e.Text).Select(w => w.Trim('\''))) // Each word once per message.
            .Where(w => w.Length >= 4 && !w.All(char.IsDigit) && !Filler.Contains(w) && !names.Contains(w, StringComparer.OrdinalIgnoreCase))
            .GroupBy(w => w).Where(g => g.Count() >= 3)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Take(6).Select(g => g.Key).ToList();
    }
}
