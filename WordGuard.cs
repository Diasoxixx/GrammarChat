using System.Text;
using System.Text.RegularExpressions;

namespace GrammarChat;

/// <summary>A protected word or name found in a message: as you wrote it, and where.</summary>
public sealed record Protected(string Text, int Start, int Length);

/// <summary>
/// Keeps FFXIV words safe from grammar checks: game slang and abbreviations, the game's own names (places, duties,
/// jobs, NPCs, items...), the names of people you chat with, and your own words. Finds them in a message, so the AI can be
/// told to leave them alone, and spots suggestions that changed one anyway. Pure logic with no game code.
/// </summary>
public sealed class WordGuard
{
    /// <summary>The guard in use, swapped whole when the names are (re)loaded, so readers never see it half built.</summary>
    public static volatile WordGuard? Current;

    /// <summary>How a term is protected.</summary>
    private enum Kind
    {
        /// <summary>A name that is also a common English word ("Rose", "Titan"): only when written with a capital, mid-sentence.</summary>
        CommonName = 0,
        /// <summary>A job short name that is also a word (WAR, ARM, MIN): only when written in capitals.</summary>
        Capitals = 1,
        /// <summary>Always, however it is written.</summary>
        Always = 2,
    }

    private const int MaxWords = 6;

    /// <summary>Slang and short forms people use in FFXIV chat, which an AI tends to "fix". Always kept.</summary>
    public static readonly string[] Slang =
    [
        // Roles, fights and gear.
        "dps", "dd", "mit", "mits", "lb", "lb1", "lb2", "lb3", "aoe", "aoes", "dots", "hots", "gcd", "gcds", "ogcd", "ogcds", "cd",
        "cds", "rez", "rezz", "ilvl", "ilv", "msq", "fc", "ls", "cwls", "pf", "df", "lfg", "lfm", "lf", "wts", "wtb", "wtt",
        "ex", "exs", "ult", "ults", "ucob", "uwu", "dsr", "fru", "prog", "glam", "glams",
        "gpose", "gposer", "mog", "mogs", "mogstation", "gil", "mb", "hq", "nq", "mats", "tomes", "tomestones", "sprout",
        "sprouts", "doh", "dol", "dow", "dom", "mgp", "pvp", "pve",
        // Job short names.
        "pld", "drk", "gnb", "whm", "sch", "ast", "sge", "mnk", "drg", "nin", "sam", "rpr", "vpr", "brd", "mch", "dnc", "blm",
        "smn", "rdm", "pct", "blu", "gla", "mrd", "cnj", "pgl", "lnc", "rog", "thm", "acn", "crp", "bsm", "gsm", "ltw", "wvr",
        "alc", "btn", "fsh",
        // Chat slang.
        "o7", "gg", "ggs", "ty", "tyfp", "tyvm", "tysm", "np", "ez", "gl", "glhf", "wp", "omw", "pls", "plz", "rn", "idk",
        "imo", "btw", "ngl", "tbh", "ofc", "nvm", "mb", "sry", "thx", "lmao", "lol", "xd", "owo", "brb", "afk", "rp", "ooc", "ic",
        // Places and peoples people shorten.
        "eorzea", "eorzean", "aetheryte", "aetherytes", "aethernet", "aetherial", "limsa", "uldah", "ul'dah", "gridania",
        "ishgard", "kugane", "doma", "crystarium", "eulmore", "sharlayan", "garlemald", "tuliyollal", "idyllshire", "lala",
        "lalas", "lalafell", "lalafells", "miqote", "miqo'te", "roe", "roegadyn", "elezen", "hyur", "viera", "hrothgar",
        "hroth", "raen", "xaela", "moogle", "moogles", "kupo", "chocobo", "chocobos", "bozja", "eureka",
    ];

    /// <summary>Job short names that are also English words: kept only when written in capitals (WAR, ARM).</summary>
    public static readonly string[] CapitalsOnly = ["war", "arm", "min", "arc", "cul", "dot", "hot", "tea", "top"];

    private readonly Dictionary<string, Kind> terms = new(StringComparer.Ordinal);

    public int Count => terms.Count;

    private static WordGuard? basic;

    /// <summary>Slang only, for the moment before the names have been loaded. Made on first use, after everything it needs.</summary>
    public static WordGuard Basic => basic ??= new WordGuard([], [], _ => false);

    /// <param name="myWords">Your own words: always kept.</param>
    /// <param name="names">Game names and the names of people you chat with.</param>
    /// <param name="isCommon">True for an everyday English word, which a one-word name then only covers when written with a capital.</param>
    public WordGuard(IEnumerable<string> myWords, IEnumerable<string> names, Func<string, bool> isCommon)
    {
        foreach (var name in names) AddName(name, isCommon);
        foreach (var word in CapitalsOnly) Add(word, Kind.Capitals);
        foreach (var word in Slang) Add(word, Kind.Always);
        foreach (var word in myWords) Add(word, Kind.Always);
    }

    private void AddName(string name, Func<string, bool> isCommon)
    {
        var key = Key(name);
        if (key.Length < 3 || key.All(c => char.IsDigit(c) || c == ' ')) return;
        var single = !key.Contains(' ');
        Add(key, single && isCommon(key) ? Kind.CommonName : Kind.Always);

        // "the Praetorium" is also written "Praetorium".
        if (key.StartsWith("the ", StringComparison.Ordinal)) AddName(key[4..], isCommon);
    }

    /// <summary>Adds a term, keeping the stronger protection when it is already known.</summary>
    private void Add(string text, Kind kind)
    {
        var key = Key(text);
        if (key.Length == 0) return;
        if (!terms.TryGetValue(key, out var known) || kind > known) terms[key] = kind;
    }

    private static readonly Regex Word = new(@"[\p{L}\p{N}'\-]+", RegexOptions.Compiled);

    /// <summary>Lower case, single spaces, plain apostrophes, soft hyphens gone: how terms are compared.</summary>
    public static string Key(string text)
    {
        var clean = text.Replace('\u2019', '\'').Replace("\u00AD", "");
        return string.Join(' ', Word.Matches(clean).Select(m => m.Value.Trim('\'', '-')).Where(w => w.Length > 0)).ToLowerInvariant();
    }

    /// <summary>The protected terms in a message, longest match first, as written there.</summary>
    public List<Protected> Find(string text)
    {
        var clean = text.Replace('\u2019', '\'');
        var words = Word.Matches(clean).Where(m => m.Value.Trim('\'', '-').Length > 0).ToList();
        var found = new List<Protected>();
        for (var i = 0; i < words.Count;)
        {
            var matched = 0;
            for (var n = Math.Min(MaxWords, words.Count - i); n >= 1 && matched == 0; n--)
            {
                var start = words[i].Index;
                var end = words[i + n - 1].Index + words[i + n - 1].Length;
                var key = Key(clean[start..end]);
                if (!terms.TryGetValue(key, out var kind)) continue;

                var written = text[start..end];
                var ok = kind switch
                {
                    Kind.Always => true,
                    Kind.Capitals => written.Any(char.IsLetter) && written.Where(char.IsLetter).All(char.IsUpper),
                    _ => char.IsUpper(written[0]) && !StartsSentence(clean, start),
                };
                if (!ok) continue;
                found.Add(new Protected(written.Trim('\'', '-'), start, end - start));
                matched = n;
            }

            i += Math.Max(1, matched);
        }

        return found;
    }

    /// <summary>True at the start of the text or right after . ! or ?, where a capital says nothing about a name.</summary>
    private static bool StartsSentence(string text, int index)
    {
        for (var i = index - 1; i >= 0; i--)
        {
            if (char.IsWhiteSpace(text[i]) || text[i] is '"' or '(' or '*') continue;
            return text[i] is '.' or '!' or '?';
        }

        return true;
    }

    /// <summary>The protected terms of the original that a suggestion lost (a plural or "'s" added is fine, and so are capitals).</summary>
    public static List<string> Lost(string original, string suggestion, IReadOnlyCollection<Protected> found)
    {
        var lost = new List<string>();
        foreach (var text in found.Select(f => f.Text).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var pattern = new Regex(@"(?<![\p{L}\p{N}'])" + string.Join(@"[\s\-]+", Key(text).Split(' ').Select(Regex.Escape)) +
                                    @"(?:'s|s|es)?(?![\p{L}\p{N}])", RegexOptions.IgnoreCase);
            var clean = suggestion.Replace('\u2019', '\'');
            if (pattern.Matches(clean).Count < pattern.Matches(original.Replace('\u2019', '\'')).Count) lost.Add(text);
        }

        return lost;
    }

    /// <summary>What the AI is told: this is game chat, and which words in this message must stay.</summary>
    public static string Instruction(IReadOnlyCollection<Protected> found)
    {
        var text = new StringBuilder(
            "This is chat from the game Final Fantasy XIV. Game words, abbreviations, slang and names are written on purpose: " +
            "never expand, translate, respell or replace them, and never change what the message means. Only fix real grammar, " +
            "spelling and punctuation mistakes in ordinary words. When you are not sure about a word, leave it as it is.");
        var words = found.Select(f => f.Text).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (words.Count > 0) text.Append("\nKeep these exactly as written (fixing only their capital letters is fine): ").Append(string.Join(", ", words)).Append('.');
        return text.ToString();
    }
}
