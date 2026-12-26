namespace GrammarChat;

/// <summary>Keys to send: erase some characters, then type the replacement.</summary>
public sealed record TextEdit(int Backspaces, string Type);

public enum FixKind { Spelling, Shortcut, Capital, Undo }

/// <summary>What the last edit did, shown in settings so you can tell it is working.</summary>
public sealed record FixInfo(FixKind Kind, string From, string To);

/// <summary>Settings read on every step, so changes apply straight away.</summary>
public sealed record AutocorrectOptions(
    string IgnoredWords, IReadOnlyDictionary<string, string> Shortcuts, bool Capitals, bool FirstLetter = false, bool Words = true)
{
    /// <summary>Reads lines like "brb=be right back".</summary>
    public static Dictionary<string, string> ParseShortcuts(string text)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var at = line.IndexOf('=');
            if (at <= 0 || at == line.Length - 1) continue;
            var from = line[..at].Trim();
            if (from.All(c => char.IsLetter(c) || c == '\'')) map[from] = line[(at + 1)..].Trim();
        }

        return map;
    }
}

/// <summary>Phone-style autocorrect: fixes a word when you finish it. Backspace right after undoes it.</summary>
public sealed class Autocorrect
{
    private const string Delimiters = " .,!?;:";
    private const long MinimumFrequency = 3_000_000;
    private static readonly string[] KeyRows = ["qwertyuiop", "asdfghjkl", "zxcvbnm"];

    private static readonly Dictionary<string, string> Always = new(StringComparer.OrdinalIgnoreCase)
    {
        ["i"] = "I", ["im"] = "I'm", ["ive"] = "I've", ["i'm"] = "I'm", ["i'll"] = "I'll", ["i've"] = "I've",
        ["dont"] = "don't", ["cant"] = "can't", ["didnt"] = "didn't", ["doesnt"] = "doesn't", ["isnt"] = "isn't",
        ["arent"] = "aren't", ["wasnt"] = "wasn't", ["couldnt"] = "couldn't", ["shouldnt"] = "shouldn't",
        ["wouldnt"] = "wouldn't", ["thats"] = "that's", ["whats"] = "what's", ["youre"] = "you're",
        ["theyre"] = "they're", ["theres"] = "there's", ["teh"] = "the", ["adn"] = "and", ["yuo"] = "you", ["wierd"] = "weird", ["alot"] = "a lot", ["tommorow"] = "tomorrow", ["definately"] = "definitely", ["seperate"] = "separate",
    };

    private static readonly string[] GameWords =
        ("dps tanks heals healer prog parse aggro gil glam mog mogs ult savage trib roulette lalafell miqote " +
         "lol lmao hrothgar viera roegadyn elezen aura limsa gridania uldah gcd ogcd lb wipe pug pf fc rn idk imo btw omg").Split(' ');

    private readonly Dictionary<string, long> words = new(StringComparer.Ordinal);
    private readonly HashSet<string> ignored = new(StringComparer.OrdinalIgnoreCase);

    private string previous = "";
    private string? expected;
    private long expectedUntil;
    private (string After, string Original, string Fixed, bool Learn)? undo;
    /// <summary>Where a fix was just undone, so finishing the same word again doesn't bring it back.</summary>
    private (int Start, string Word)? kept;

    public FixInfo? Last { get; private set; }

    /// <summary>The latest fixes, newest last.</summary>
    public List<FixInfo> Recent { get; } = [];

    /// <summary>Stops fixing this word for the rest of the session.</summary>
    public void Ignore(string word) => ignored.Add(word);

    /// <summary>Tells it a change was made from outside, so it is not mistaken for typing.</summary>
    public void Sync(string text, long now)
    {
        previous = text;
        undo = null;
        kept = null;
        Expect(text, now);
    }

    private void Remember(FixInfo info)
    {
        Last = info;
        Recent.Add(info);
        if (Recent.Count > 20) Recent.RemoveAt(0);
    }
    public int Fixes { get; private set; }

    /// <summary>Raised when you undo a spelling fix, so the word can be remembered as correct.</summary>
    public event Action<string>? Learned;

    public Autocorrect(IEnumerable<string> frequencyLines)
    {
        foreach (var line in frequencyLines)
        {
            var parts = line.Trim('\uFEFF', ' ').Split(' ');
            if (parts.Length == 2 && long.TryParse(parts[1], out var count)) words[parts[0]] = count;
        }

        ignored.UnionWith(GameWords);
    }

    /// <summary>Call whenever the chat bar is read, with the cursor at the end. Returns keys to send, if any.</summary>
    public TextEdit? Step(string current, long now, AutocorrectOptions options)
    {
        if (expected != null)
        {
            // Wait for the keys we sent to arrive.
            if (current != expected && now < expectedUntil) return null;
            expected = null;
            previous = current;
            return null;
        }

        if (current == previous) return null;
        var before = previous;
        previous = current;

        if (undo is { } last)
        {
            undo = null;
            // Backspace straight after a correction brings your word back.
            if (before == last.After && current == last.After[..^1])
            {
                ignored.Add(last.Original);
                kept = (current.Length - last.Fixed.Length, last.Original);
                if (last.Learn) Learned?.Invoke(last.Original);
                Last = new FixInfo(FixKind.Undo, last.Fixed, last.Original);
                Expect(current[..^last.Fixed.Length] + last.Original, now);
                return new TextEdit(last.Fixed.Length, last.Original);
            }
        }

        if (current.Length != before.Length + 1 || !current.StartsWith(before, StringComparison.Ordinal)) return null;

        // The first letter of a message becomes a capital as soon as you type it.
        if (options.FirstLetter && char.IsLower(current[^1]) && Grammar.Split(current) is { Body.Length: 1 })
        {
            var capital = char.ToUpperInvariant(current[^1]).ToString();
            Remember(new FixInfo(FixKind.Capital, current[^1].ToString(), capital));
            Fixes++;
            Expect(current[..^1] + capital, now);
            return new TextEdit(1, capital);
        }

        if (!options.Words) return null;
        var delimiter = current[^1];
        if (!Delimiters.Contains(delimiter) || Grammar.Split(current) is not { } parts) return null;

        var end = current.Length - 1;
        var start = end;
        while (start > parts.Prefix.Length && (char.IsLetter(current[start - 1]) || current[start - 1] == '\'')) start--;
        // Skip anything glued to digits, links, name@world and the like.
        if (start == end || (start > parts.Prefix.Length && current[start - 1] != ' ')) return null;

        var word = current[start..end];
        var undone = kept == (start, word);
        kept = null;
        if (undone) return null;
        // Your own shortcut wins over the ignored words, which hold "brb" and the like from the start.
        var shortcut = options.Shortcuts.GetValueOrDefault(word);
        if (shortcut == null && IgnoredSet(options.IgnoredWords).Contains(word)) return null;
        var head = current[parts.Prefix.Length..start].TrimEnd();
        var sentenceStart = head.Length == 0 || ".!?".Contains(head[^1]);

        var fix = shortcut ?? Correct(word, sentenceStart, options.Capitals);
        if (fix == null) return null;
        var kind = shortcut != null ? FixKind.Shortcut : fix.Equals(word, StringComparison.OrdinalIgnoreCase) ? FixKind.Capital : FixKind.Spelling;
        Remember(new FixInfo(kind, word, fix));
        Fixes++;

        var after = current[..start] + fix + delimiter;
        undo = (after, word, fix, shortcut == null && kind == FixKind.Spelling);
        Expect(after, now);
        return new TextEdit(word.Length + 1, fix + delimiter);
    }

    private string ignoredText = "";
    private HashSet<string> ignoredSet = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Your ignored words as a set, rebuilt only when the text changes.</summary>
    private HashSet<string> IgnoredSet(string text)
    {
        if (text == ignoredText) return ignoredSet;
        ignoredText = text;
        ignoredSet = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return ignoredSet;
    }

    public string? Correct(string word, bool sentenceStart, bool capitals = false)
    {
        if (ignored.Contains(word)) return null;
        var capital = char.IsUpper(word[0]);
        // ALL CAPS is deliberate, and a capital mid-sentence is probably a name.
        if (word.Length > 1 && word.Skip(1).Any(char.IsUpper)) return null;
        var lower = word.ToLowerInvariant();

        string? fix = Always.GetValueOrDefault(lower);
        if (fix == null)
        {
            // A real word needs no spelling fix, but may need a capital at the start of a sentence.
            if (!capital && sentenceStart && capitals && lower.Length >= 3 && words.ContainsKey(lower)) return char.ToUpperInvariant(word[0]) + word[1..];
            if ((capital && !sentenceStart) || lower.Length < 4 || lower.Contains('\'') || words.ContainsKey(lower)) return null;
            fix = BestFix(lower);
        }

        if (fix == null) return null;
        if (capital || (capitals && sentenceStart)) fix = char.ToUpperInvariant(fix[0]) + fix[1..];
        return fix == word ? null : fix;
    }

    private void Expect(string text, long now)
    {
        expected = text;
        expectedUntil = now + 500;
    }

    /// <summary>The one word you most likely meant, or null when it is not clear enough to change.</summary>
    private string? BestFix(string word)
    {
        var scores = new Dictionary<string, double>();
        foreach (var (candidate, weight) in Edits(word))
        {
            if (!words.TryGetValue(candidate, out var frequency) || frequency < MinimumFrequency) continue;
            var score = frequency * (double)weight;
            if (!scores.TryGetValue(candidate, out var best) || score > best) scores[candidate] = score;
        }

        var ranked = scores.OrderByDescending(p => p.Value).Take(2).ToList();
        if (ranked.Count == 0) return null;
        // Two good answers means a guess, and a wrong fix is worse than none.
        return ranked.Count == 1 || ranked[0].Value >= ranked[1].Value * 3 ? ranked[0].Key : null;
    }

    /// <summary>
    /// Only mistakes real typing makes. Short words are often slang or names, so they get only the two safest kinds.
    /// </summary>
    private static IEnumerable<(string Word, int Weight)> Edits(string word)
    {
        var careful = word.Length < 6;
        for (var i = 0; i <= word.Length; i++)
        {
            var (head, tail) = (word[..i], word[i..]);
            if (tail.Length > 1) yield return (head + tail[1] + tail[0] + tail[2..], 30); // swapped letters
            if (i > 0) yield return (head + word[i - 1] + tail, 60); // a double letter typed once
            if (careful || tail.Length == 0) continue;

            if (i > 0 && word[i - 1] == tail[0]) yield return (head + tail[1..], 10); // letter typed twice
            for (var c = 'a'; c <= 'z'; c++)
            {
                if (c != tail[0] && Neighbours(tail[0], c)) yield return (head + c + tail[1..], 4); // finger slipped
            }
        }
    }

    private static bool Neighbours(char a, char b)
    {
        for (var row = 0; row < KeyRows.Length; row++)
        {
            var x = KeyRows[row].IndexOf(a);
            if (x < 0) continue;
            for (var other = Math.Max(0, row - 1); other <= Math.Min(2, row + 1); other++)
            {
                var y = KeyRows[other].IndexOf(b);
                if (y >= 0 && Math.Abs(x - y) <= 1) return true;
            }
        }

        return false;
    }
}
