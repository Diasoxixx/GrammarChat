using System.Text.RegularExpressions;

namespace GrammarChat;

/// <summary>How a message may come across, and the same text without the shouting when that is all it needs.</summary>
public sealed record ToneNote(string Id, string Reason, string? Fix);

/// <summary>
/// Spots messages that may read harsher than you mean: all capitals, insults, blame, or a very short cold answer.
/// A few plain rules for English on your PC, without the AI. Pure logic with no game code.
/// </summary>
public static class Tone
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant;

    /// <summary>With one of these around, blunt words are most likely a joke between friends.</summary>
    private static readonly Regex Joking = new(@"\b(?:lol+|lmf?ao+|rofl|xd+|jk|j/k|(?:ha){2,}h?|(?:he){2,}h?|kidding|love (?:you|u|ya))\b|[:;]-?[)DPp3](?!\w)|<3|\^\^", Options);

    /// <summary>Harsh whoever it is about, joke or not.</summary>
    private static readonly Regex Hurtful = new(@"\b(?:kys|kill your ?self|go die|stfu|f+u+c*k+ (?:you|u|off)|shut (?:the \w+ )?up|i hate (?:you|u)|nobody (?:likes|asked) (?:you|u))\b", Options);

    private const string You = @"(?:you(?:'?re| are)?|u(?: r| are)?|ur|your)";

    private static readonly Regex Insult = new(
        $@"\b{You}\s+(?:(?:all|guys|are|just|so|such|really|too|an?|the|fucking|freaking|kind of|kinda)\s+)*" +
        @"(?:idiots?|stupid|morons?|dumb(?:ass)?|trash|garbage|useless|pathetic|worthless|losers?|clueless|suck|annoying|terrible|awful)\b(?! at drawing)" +
        @"|^(?:idiots?|morons?|dumbass|loser)\b", Options);

    private static readonly Regex Blame = new(
        @"\b(?:what(?:'?s| is) wrong with (?:you|u)|how hard (?:is it|can it be)|learn to (?:play|read)|l2p|git gud|are (?:you|u) (?:blind|deaf)\b" +
        @"|(?:you|u) (?:always|never) (?:listen|help|answer|reply|care|show up|do|forget|mess|die|fail)|(?:it'?s|this is|that'?s) (?:all )?(?:your|ur) fault" +
        @"|why can'?t (?:you|u) (?:just|ever)|i(?:'?ve)? already told (?:you|u)|do (?:you|u) even)", Options);

    private static readonly Regex Cold = new(@"^(?:k|fine|whatever|so what|who cares|don'?t care|idc|if you say so)[.!]*$", Options);
    private static readonly Regex Impatient = new(@"\?{3,}|\bhurry (?:the \w+ )?up\b|\banswer me\b", Options);

    /// <summary>What may come across wrong, or null when it reads fine.</summary>
    public static ToneNote? Check(string text)
    {
        text = text.Trim().Replace('\u2019', '\'');
        if (Hurtful.IsMatch(text)) return new ToneNote("hurtful", "This can really hurt.", null);
        var joking = Joking.IsMatch(text);
        if (!joking && Insult.IsMatch(text)) return new ToneNote("insult", "This may read as an insult.", null);
        if (!joking && Blame.IsMatch(text)) return new ToneNote("blame", "This may read as blaming them.", null);
        if (Shouts(text)) return new ToneNote("caps", "All capitals can read as shouting.", Quieter(text));
        if (!joking && Impatient.IsMatch(text)) return new ToneNote("impatient", "This may read as impatient.", null);
        return Cold.IsMatch(text) ? new ToneNote("cold", "Short answers like this can read as cold or annoyed.", null) : null;
    }

    /// <summary>Two long words or more, most of them in capitals. "LFM DPS" and one word for emphasis are fine.</summary>
    private static bool Shouts(string text)
    {
        var words = Words(text).Where(w => w.Length >= 4).ToList();
        var loud = words.Count(w => w.Any(char.IsUpper) && !w.Any(char.IsLower));
        return loud >= 2 && loud * 4 >= words.Count * 3;
    }

    private static IEnumerable<string> Words(string text) => Regex.Matches(text, @"[\p{L}']+").Select(m => m.Value);

    /// <summary>The text in small letters, with a capital at the start of each sentence and for "I".</summary>
    private static string Quieter(string text)
    {
        var small = text.ToLowerInvariant();
        small = Regex.Replace(small, @"\bi\b", "I");
        return Regex.Replace(small, @"(?:^|[.!?]\s+)\p{Ll}", m => m.Value.ToUpperInvariant());
    }
}
