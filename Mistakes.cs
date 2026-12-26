using System.Text.Json;

namespace GrammarChat;

/// <summary>One word you keep writing one way, and what it should be.</summary>
public sealed class Mistake
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public int Count { get; set; }
    /// <summary>The day it last happened (yyyy-MM-dd).</summary>
    public string Last { get; set; } = "";
}

/// <summary>What the file holds. Only the words that changed are kept, never the message they were in.</summary>
public sealed class MistakeData
{
    public List<Mistake> Words { get; set; } = [];
    public int Capitals { get; set; }
    public int Punctuation { get; set; }
    /// <summary>How many suggestions you took.</summary>
    public int Taken { get; set; }
    public string Since { get; set; } = "";
}

/// <summary>What one taken suggestion fixed.</summary>
public sealed record Lesson(IReadOnlyList<(string From, string To)> Words, int Capitals, int Punctuation);

/// <summary>
/// Counts the mistakes in suggestions you take, on this PC and without the AI. Pure logic with no game code.
/// </summary>
public sealed class Mistakes
{
    private const int MostWords = 400;

    /// <summary>Little words that get mixed up without looking alike ("we was", "could of").</summary>
    private static readonly HashSet<string> SmallWords = new(
        "is are was were am be been has have had do does did done of off a an the to too than then in on at who whom which that this these those it its me i him he her she them they us we go goes went gone much many less fewer".Split(' '),
        StringComparer.Ordinal);

    private static readonly Dictionary<string, string> Tips = new(StringComparer.Ordinal)
    {
        ["your you're"] = "you're = you are. your = it belongs to you.",
        ["their there"] = "there = a place. their = it belongs to them.",
        ["their they're"] = "they're = they are. their = it belongs to them.",
        ["there they're"] = "they're = they are. there = a place.",
        ["it's its"] = "it's = it is. its = it belongs to it.",
        ["than then"] = "than compares (bigger than). then is about time.",
        ["to too"] = "too = also, or more than enough. to for everything else.",
        ["lose loose"] = "lose = not win, or not find. loose = not tight.",
        ["have of"] = "It sounds like \"of\", but it is could have, should have, would have.",
        ["a an"] = "an goes before a vowel sound: an apple, an hour.",
        ["affect effect"] = "affect = to change something. effect = the result.",
        ["who's whose"] = "who's = who is. whose = it belongs to whom.",
        ["we're were"] = "we're = we are. were = the past of are.",
        ["were where"] = "where = in what place. were = the past of are.",
        ["was were"] = "I, he, she and it take was. we, you and they take were.",
        ["are is"] = "One thing is, more things are.",
        ["do does"] = "he, she and it take does. The others take do.",
        ["has have"] = "he, she and it take has. The others take have.",
    };

    private readonly string path;
    private readonly object gate = new();
    private MistakeData data = new();

    public Mistakes(string path)
    {
        this.path = path;
        data = JsonFile.Read<MistakeData>(path) ?? new MistakeData();
        data.Words ??= [];
    }

    public int Capitals { get { lock (gate) return data.Capitals; } }
    public int Punctuation { get { lock (gate) return data.Punctuation; } }
    public int Taken { get { lock (gate) return data.Taken; } }
    public string Since { get { lock (gate) return data.Since; } }

    /// <summary>Goes up with every change, so a list made from this can be kept until then.</summary>
    public int Version { get; private set; }

    /// <summary>The words you get wrong most, most common first.</summary>
    public List<Mistake> Top(int count)
    {
        lock (gate) return data.Words.OrderByDescending(m => m.Count).ThenByDescending(m => m.Last, StringComparer.Ordinal).Take(count).ToList();
    }

    /// <summary>A short rule for two words that are often mixed up, or empty.</summary>
    public static string Tip(string from, string to) =>
        Tips.GetValueOrDefault($"{from} {to}") ?? Tips.GetValueOrDefault($"{to} {from}") ?? "";

    /// <summary>Compares what you wrote with the suggestion you took. Words that were only swapped for others are not mistakes.</summary>
    public static Lesson Learn(string original, string taken)
    {
        var words = new List<(string From, string To)>();
        var (capitals, punctuation) = (0, 0);
        foreach (var part in WordDiff.Compare(original.Trim(), taken.Trim()))
        {
            if (!part.Changed) continue;
            var (old, now) = (part.Old.Trim().Replace('\u2019', '\''), part.New.Trim().Replace('\u2019', '\''));
            var (from, to) = (Bare(old), Bare(now));
            if (from.Length == 0 || to.Length == 0) continue;

            var (low, high) = (from.ToLowerInvariant(), to.ToLowerInvariant());
            if (low == high || IsMistake(low, high))
            {
                // "I" keeps its capital, or "Fix as I type" would teach autocorrect to write "i'm".
                if (low != high) words.Add((low, high == "i" || high.StartsWith("i'", StringComparison.Ordinal) ? "I" + high[1..] : high));
                if (char.IsLower(from[0]) && char.IsUpper(to[0])) capitals++;
                if (Marks(old) != Marks(now)) punctuation++;
            }
        }

        return new Lesson(words, capitals, punctuation);
    }

    /// <summary>The words without the punctuation around them.</summary>
    internal static string Bare(string text)
    {
        var start = 0;
        var end = text.Length;
        while (start < end && !char.IsLetterOrDigit(text[start])) start++;
        while (end > start && !char.IsLetterOrDigit(text[end - 1])) end--;
        return text[start..end];
    }

    private static string Marks(string text) => new(text.Where(c => char.IsPunctuation(c) && c != '\'').ToArray());

    private static bool IsMistake(string from, string to)
    {
        // "dont" and "don't", "alot" and "a lot", "every one" and "everyone".
        if (Letters(from) == Letters(to)) return true;
        if (from.Contains(' ') || to.Contains(' ') || !from.Any(char.IsLetter)) return false;
        if (SmallWords.Contains(from) && SmallWords.Contains(to)) return true;
        // Close enough to be the same word misspelled, or another form of it. "good" and "great" are not.
        var longest = Math.Max(from.Length, to.Length);
        return from[0] == to[0] && Distance(from, to) <= (longest < 4 ? 1 : longest < 8 ? 2 : 3);
    }

    private static string Letters(string text) => new(text.Where(char.IsLetterOrDigit).ToArray());

    /// <summary>How many letters to add, drop, change or swap to get from one word to the other.</summary>
    private static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
        for (var j = 1; j <= b.Length; j++)
        {
            d[i, j] = Math.Min(Math.Min(d[i - 1, j], d[i, j - 1]) + 1, d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
        }

        return d[a.Length, b.Length];
    }

    /// <summary>Counts a suggestion you took.</summary>
    public void Add(string original, string taken, DateTime now)
    {
        var lesson = Learn(original, taken);
        if (lesson.Words.Count == 0 && lesson.Capitals == 0 && lesson.Punctuation == 0) return;
        lock (gate)
        {
            var day = FriendMemory.Day(now);
            if (data.Since.Length == 0) data.Since = day;
            data.Taken++;
            data.Capitals += lesson.Capitals;
            data.Punctuation += lesson.Punctuation;
            foreach (var (from, to) in lesson.Words)
            {
                var known = data.Words.FirstOrDefault(m => m.From == from && m.To == to);
                if (known == null) data.Words.Add(known = new Mistake { From = from, To = to });
                known.Count++;
                known.Last = day;
            }

            // Room is made by dropping what happened least, and longest ago.
            if (data.Words.Count > MostWords)
                data.Words = data.Words.OrderByDescending(m => m.Count).ThenByDescending(m => m.Last, StringComparer.Ordinal).Take(MostWords * 3 / 4).ToList();
            Save();
        }
    }

    /// <summary>Everything in the file, for a backup.</summary>
    public MistakeData Copy()
    {
        lock (gate)
            return new MistakeData
            {
                Capitals = data.Capitals, Punctuation = data.Punctuation, Taken = data.Taken, Since = data.Since,
                Words = data.Words.Select(m => new Mistake { From = m.From, To = m.To, Count = m.Count, Last = m.Last }).ToList(),
            };
    }

    public void Remove(Mistake mistake)
    {
        lock (gate)
        {
            data.Words.Remove(mistake);
            Save();
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            data = new MistakeData();
            Save();
        }
    }

    private void Save()
    {
        Version++;
        try
        {
            JsonFile.Save(path, JsonSerializer.Serialize(data));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Counting is a nicety: it never gets in the way of using a suggestion.
        }
    }
}
