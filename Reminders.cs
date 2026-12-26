using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GrammarChat;

/// <summary>Something you asked to be reminded of.</summary>
public sealed class Reminder
{
    public string Text { get; set; } = "";
    /// <summary>When it happens, in the PC's time, written like the chat logs.</summary>
    public string When { get; set; } = "";
    /// <summary>When to say so.</summary>
    public string Alert { get; set; } = "";
    /// <summary>Whose chat it came from, or empty.</summary>
    public string Player { get; set; } = "";
    /// <summary>It was announced already.</summary>
    public bool Said { get; set; }
}

/// <summary>A message that seems to make a plan for a moment still to come.</summary>
public sealed record Plan(string Player, LogEntry Entry, DateTime When)
{
    public string Id => $"{Player}|{Entry.Time}|{Entry.Text}";
}

/// <summary>
/// Finds the day and time in a chat message ("tomorrow at 8", "friday 20:30", "in 2 hours", "9pm ST"). Pure logic, no AI.
/// Anything unclear is left alone: a wrong reminder is worse than none, and you can always type the time yourself.
/// </summary>
public static class PlanTime
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant;

    private static readonly Regex In = new(@"\bin (?:about |like |around )?(?<n>\d{1,3}|an?|half an) ?(?<u>minutes?|mins?|m|hours?|hrs?|hr|h|days?)\b", Options);

    private static readonly Regex Clock = new(
        @"(?<![\d.,:/$#+\-])(?<at>\b(?:at|around|by|from|for|till|until|@) ?)?(?<h>[01]?\d|2[0-4])(?:[:.](?<m>[0-5]\d)|h(?<m>[0-5]\d)?(?![a-z]))?\s?(?<half>[ap]\.?m\b\.?)?(?![\d:%/]|[.,]\d)(?:\s?(?<zone>st|server(?: time)?|utc|gmt|est|edt|cst|cdt|mst|mdt|pst|pdt|cet|cest|bst|jst|aest|aedt|eorzea(?: time)?|et|pt)\b)?",
        Options);

    /// <summary>What can follow a bare number that makes it an amount, not a time ("at 8 people", "for 3 runs").</summary>
    private static readonly Regex Amount = new(@"^\s*(?:people|players|ppl|runs?|times?|gil|k\b|m\b|mil|days?|weeks?|months?|years?|hours?|hrs?|h\b|minutes?|mins?|of\b|more|percent|x\b|man\b|stars?|stacks?|wipes?|pulls?)", Options);

    private static readonly Regex Day = new(
        @"\b(?<d>today|tonight|tonite|tomorrow|tmr|tmrw|tomorow|tommorow|tommorrow|(?<next>next )?(?:mon|tues?|wed(?:nes)?|thu(?:rs?)?|fri|sat(?:ur)?|sun)(?:day)?)\b|\b(?<date>20\d\d-\d\d?-\d\d?)\b", Options);

    private static readonly Regex Part = new(@"\b(?<p>morning|afternoon|evening|night)\b", Options);
    private static readonly Regex Past = new(@"\b(?:yesterday|last (?:night|week|mon\w*|tue\w*|wed\w*|thu\w*|fri\w*|sat\w*|sun\w*)|ago|was|were|did|had|went|got(?! to| a\b))\b", Options);

    /// <param name="text">The message, or what you typed.</param>
    /// <param name="sent">When it was written: "tomorrow" is the day after that.</param>
    /// <param name="utcOffset">How far the PC's clock is ahead of UTC. The game's server time is UTC.</param>
    /// <returns>The moment in the PC's time, or null.</returns>
    public static DateTime? Find(string text, DateTime sent, TimeSpan utcOffset)
    {
        // "I was stuck in an hour long queue" is no plan either.
        if (Past.IsMatch(text)) return null;
        if (In.Match(text) is { Success: true } wait)
        {
            var amount = wait.Groups["n"].Value.ToLowerInvariant() switch { "a" or "an" => 1.0, "half an" => 0.5, var n => double.Parse(n, CultureInfo.InvariantCulture) };
            return char.ToLowerInvariant(wait.Groups["u"].Value[0]) switch
            {
                'm' => sent.AddMinutes(amount),
                'h' => sent.AddHours(amount),
                _ => null, // "in 3 days" says no time.
            };
        }

        // The date's own numbers are not a time.
        var dayMatch = Day.Match(text);
        var rest = dayMatch.Success ? text.Remove(dayMatch.Index, dayMatch.Length).Insert(dayMatch.Index, new string(' ', dayMatch.Length)) : text;
        var part = Part.Match(text) is { Success: true } p ? p.Groups["p"].Value.ToLowerInvariant() : "";
        var word = dayMatch.Groups["d"].Value.ToLowerInvariant();
        if (word is "tonight" or "tonite") part = "night";

        foreach (Match clock in Clock.Matches(rest))
        {
            var hour = int.Parse(clock.Groups["h"].Value, CultureInfo.InvariantCulture);
            var minute = clock.Groups["m"].Success ? int.Parse(clock.Groups["m"].Value, CultureInfo.InvariantCulture) : 0;
            var half = clock.Groups["half"].Value.ToLowerInvariant();
            var written = clock.Value;
            // "20:00", "8pm" and "20h" are times by themselves. A bare "8" needs "at", or a day right by it.
            var plain = !clock.Groups["m"].Success && half.Length == 0 && !written.Contains('h', StringComparison.OrdinalIgnoreCase);
            if (written.Contains('.') && half.Length == 0 && !clock.Groups["at"].Success) continue; // "7.35" is a patch.
            var after = rest[(clock.Index + clock.Length)..];
            if (plain && (Amount.IsMatch(after) || !(clock.Groups["at"].Success || (dayMatch.Success && Beside(dayMatch, clock))))) continue;
            if (plain && clock.Groups["at"].Value.TrimStart().StartsWith("for", StringComparison.OrdinalIgnoreCase) && !dayMatch.Success) continue;
            if (hour == 24 && minute != 0) continue;
            if (half.Length > 0 && hour is (0 or > 12)) continue;

            var zone = clock.Groups["zone"].Value.ToLowerInvariant();
            var server = zone is "st" or "utc" or "gmt" || zone.StartsWith("server", StringComparison.Ordinal);
            // Other zones depend on where the writer is and the time of year: you can type those yourself.
            if (zone.Length > 0 && !server) return null;

            // Work in the writer's clock, and turn it into the PC's at the end.
            var shift = server ? utcOffset : TimeSpan.Zero;
            var now = sent - shift;
            // "8" can be morning or evening. "08:00" and "20:00" can't.
            var guess = half.Length == 0 && hour is >= 1 and <= 12 && clock.Groups["h"].Value[0] != '0';
            if (half.StartsWith('p') && hour < 12) hour += 12;
            else if (half.StartsWith('a') && hour == 12) hour = 0;
            else if (guess && part.Length > 0)
            {
                guess = false;
                hour %= 12;
                // "tonight at 1" is after midnight.
                if (part == "night" && hour < 6) hour += 24;
                else if (part != "morning") hour += 12;
            }

            DateTime day;
            if (dayMatch.Groups["date"].Success)
            {
                if (!DateTime.TryParse(dayMatch.Groups["date"].Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out day)) return null;
            }
            else if (word.StartsWith("tom", StringComparison.Ordinal) || word.StartsWith("tmr", StringComparison.Ordinal)) day = now.Date.AddDays(1);
            else if (word is "today" or "tonight" or "tonite") day = now.Date;
            else if (word.Length > 0)
            {
                var name = word.StartsWith("next ", StringComparison.Ordinal) ? word[5..] : word;
                var ahead = ((int)Weekday(name) - (int)now.DayOfWeek + 7) % 7;
                day = now.Date.AddDays(ahead);
                if (dayMatch.Groups["next"].Success && ahead == 0) day = day.AddDays(7);
            }
            else
            {
                // No day: the next time the clock says so.
                var first = now.Date.AddHours(guess ? hour % 12 : hour).AddMinutes(minute);
                while (first <= now) first = first.AddHours(guess ? 12 : 24);
                return first + shift;
            }

            // "friday at 8" is the evening. "friday at 11" too: people play at night.
            if (guess && hour < 12) hour += 12;
            var when = day.AddHours(hour).AddMinutes(minute);
            if (when <= now && word.Length > 0 && word is not ("today" or "tonight" or "tonite")) when = when.AddDays(7);
            return when > now ? when + shift : null;
        }

        return null;
    }

    private static bool Beside(Match day, Match clock) =>
        clock.Index >= day.Index + day.Length ? clock.Index - (day.Index + day.Length) <= 1 : day.Index - (clock.Index + clock.Length) is >= 0 and <= 1;

    private static DayOfWeek Weekday(string name) => name[..2] switch
    {
        "mo" => DayOfWeek.Monday, "tu" => DayOfWeek.Tuesday, "we" => DayOfWeek.Wednesday, "th" => DayOfWeek.Thursday,
        "fr" => DayOfWeek.Friday, "sa" => DayOfWeek.Saturday, _ => DayOfWeek.Sunday,
    };

    /// <summary>Plans in these chats that are still to come, soonest first. One for each moment and person.</summary>
    public static List<Plan> Upcoming(IEnumerable<(string Player, IReadOnlyList<LogEntry> Lines)> chats, DateTime now, Func<DateTime, TimeSpan> offset)
    {
        var plans = new List<Plan>();
        foreach (var (player, lines) in chats)
        {
            foreach (var entry in lines)
            {
                if (Today.When(entry.Time) is not { } sent || Find(entry.Text, sent, offset(sent)) is not { } when) continue;
                // A few minutes from now needs no reminder.
                if (when > now.AddMinutes(5)) plans.Add(new Plan(player, entry, when));
            }
        }

        // The newest message about the same moment says it best.
        return plans.GroupBy(p => (p.Player, p.When)).Select(g => g.Last()).OrderBy(p => p.When).ToList();
    }
}

/// <summary>Your reminders, kept in reminders.json on the PC.</summary>
public sealed class ReminderList
{
    public sealed class Saved
    {
        public List<Reminder> Items { get; set; } = [];
        /// <summary>Plans you said no to.</summary>
        public List<string> Skipped { get; set; } = [];
    }

    private readonly string path;
    private Saved data = new();

    public ReminderList(string path)
    {
        this.path = path;
        try
        {
            if (File.Exists(path)) data = JsonSerializer.Deserialize<Saved>(File.ReadAllText(path)) ?? new Saved();
            data.Items ??= [];
            data.Skipped ??= [];
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
    }

    public IReadOnlyList<Reminder> Items => data.Items;

    public bool Knows(Plan plan) =>
        data.Skipped.Contains(plan.Id) || data.Skipped.Contains(Moment(plan.Player, ChatHistory.Stamp(plan.When))) || data.Items.Any(r => r.Player == plan.Player && r.When == ChatHistory.Stamp(plan.When));

    private static string Moment(string player, string when) => $"{player}|{when}";

    /// <param name="minutesBefore">How early to say so. Something sooner than that is said when it happens.</param>
    public Reminder Add(string text, DateTime when, string player, int minutesBefore, DateTime now)
    {
        var alert = when.AddMinutes(-minutesBefore);
        var reminder = new Reminder { Text = text.Trim(), When = ChatHistory.Stamp(when), Alert = ChatHistory.Stamp(alert > now ? alert : when), Player = player };
        data.Items.Add(reminder);
        data.Items.Sort((a, b) => string.CompareOrdinal(a.When, b.When));
        Save();
        return reminder;
    }

    public void Skip(Plan plan) => Skip(plan.Id);

    private void Skip(string id)
    {
        data.Skipped.Add(id);
        if (data.Skipped.Count > 200) data.Skipped.RemoveRange(0, 100);
        Save();
    }

    public void Remove(Reminder reminder)
    {
        data.Items.Remove(reminder);
        // A plan that was dealt with isn't offered again.
        if (reminder.Player.Length > 0) Skip(Moment(reminder.Player, reminder.When));
        else Save();
    }

    public void Snooze(Reminder reminder, DateTime until)
    {
        reminder.Alert = ChatHistory.Stamp(until);
        reminder.Said = false;
        Save();
    }

    /// <summary>The reminders to announce now. Each comes back once. Ones long over are dropped.</summary>
    public List<Reminder> Due(DateTime now)
    {
        var stamp = ChatHistory.Stamp(now);
        var old = ChatHistory.Stamp(now.AddHours(-12));
        var due = data.Items.Where(r => !r.Said && string.CompareOrdinal(r.Alert, stamp) <= 0 && string.CompareOrdinal(r.When, old) > 0).ToList();
        foreach (var reminder in due) reminder.Said = true;
        var over = data.Items.RemoveAll(r => string.CompareOrdinal(r.When, old) <= 0 && string.CompareOrdinal(r.Alert, old) <= 0);
        if (due.Count > 0 || over > 0) Save();
        return due;
    }

    private void Save()
    {
        try
        {
            if (Path.GetDirectoryName(path) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(data));
            File.Move(temp, path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Still kept until the game closes.
        }
    }
}
