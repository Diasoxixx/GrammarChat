using System.Text.RegularExpressions;

namespace GrammarChat;

/// <summary>Why a message looks meant for someone else, and which conversation it could be for (null when that is unclear).</summary>
/// <param name="Id">The same for the same kind of doubt about the same people, so "It's fine" is remembered while you finish typing.</param>
/// <param name="Tone">It is about how the message may come across, not about where it goes.</param>
/// <param name="Fix">The same message, better, when that needs no AI.</param>
public sealed record WrongChatWarning(string Id, string Reason, string? MoveTo, bool Tone = false, string? Fix = null)
{
    public string Title => Tone ? "Tone check:" : "Wrong chat?";
}

/// <summary>
/// Spots messages that look like they are about to go to the wrong chat: an answer to a tell typed in Free Company chat, a tell
/// that greets somebody else, private words in a public channel, or a command that lost its slash. It only compares what you typed
/// with who spoke lately, on your PC. No AI, and nothing is sent anywhere. Pure logic with no game code.
/// </summary>
public sealed class WrongChat
{
    private const long Minute = 60_000;
    /// <summary>A tell counts as "just now" for this long, and a channel as quiet after this long.</summary>
    private const long Fresh = 2 * Minute;
    private const long Quiet = 5 * Minute;
    /// <summary>People you can be greeting by name: whoever spoke to you or near you this recently.</summary>
    private const long Around = 30 * Minute;

    private readonly Dictionary<string, (long Theirs, long Mine)> chats = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Who spoke, in which conversation, and when.</summary>
    private readonly Dictionary<string, (string Chat, long At)> speakers = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Regex Command = new(
        @"^/(?:tell|t|r|reply|say|s|yell|y|shout|sh|party|p|alliance|a|freecompany|fc|novice|n|beginner|b|pvpteam|pt|(?:cwlinkshell|cwl|linkshell|l)[1-8])\s",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>"tell Aya Kai@Omega hi", "fc/ hi" and "\p hi": a command whose slash is missing or in the wrong place.</summary>
    private static readonly Regex LostSlash = new(
        @"^(?:(?:tell|t)\s+\S+\s+\S+@\S+\s|(?:tell|t|r|p|fc|say|sh|a|l[1-8]|cwl[1-8])/\s|[\\.](?:tell|t|r|p|fc|say|sh|a|l[1-8]|cwl[1-8])\s)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex Everyone = new(@"\b(?:all|everyone|everybody|guys|folks|fc|party|team|anyone|anybody|y'?all|evening|morning)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex Private = new(
        @"\b(?:between (?:you and me|us)|just between us|don'?t tell (?:anyone|anybody|them|him|her)|keep (?:it|this) (?:a )?(?:secret|private|quiet|between us)" +
        @"|my (?:password|phone number|address|real name|email) is)\b|\b[\w.+\-]+@[\w\-]+\.[a-z]{2,}\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private const string Greeting = @"(?:hey|hi|hello|heya|hiya|yo|sup|ty|thx|thanks|thank you|sorry|sry|ok|okay|yes|yeah|yep|no|nah|night|gn|bye|welcome back|wb)";

    /// <summary>Notes who said something and where. Call for every tell and channel message.</summary>
    public void Heard(string chat, string speaker, bool mine, long now)
    {
        var (theirs, own) = chats.GetValueOrDefault(chat, (long.MinValue, long.MinValue));
        chats[chat] = mine ? (theirs, now) : (now, own);
        if (mine) return;
        // A tell from someone beats having seen them in a channel, since that is where an answer would go.
        if (!IsTell(chat) && speakers.TryGetValue(speaker, out var known) && IsTell(known.Chat) && now - known.At < Around) return;
        speakers[speaker] = (chat, now);
        if (speakers.Count > 500) Forget(now);
    }

    private void Forget(long now)
    {
        foreach (var name in speakers.Where(s => now - s.Value.At > Around).Select(s => s.Key).ToList()) speakers.Remove(name);
    }

    private static bool IsTell(string chat) => chat.Contains('@');

    private static string NameOf(string chat) => chat.Split('@')[0];

    private static bool Within(long then, long now, long span) => then != long.MinValue && now - then <= span;

    /// <summary>What looks wrong about sending this text to this conversation, or null when it looks fine.</summary>
    /// <param name="chat">Name Surname@World for a tell, or a channel's key.</param>
    /// <param name="label">What to call the conversation in the warning.</param>
    public WrongChatWarning? Check(string chat, string label, string text, long now)
    {
        text = text.Trim();
        if (text.Length < 2) return null;

        // In the chat bar, a real command never gets here: its text does.
        if (Command.IsMatch(text)) return new WrongChatWarning("command", $"This goes to {label} as plain text, with the \"{text.Split(' ')[0]}\" in it.", null);
        if (LostSlash.IsMatch(text)) return new WrongChatWarning("slash", $"This looks like a command with its slash missing. It would be said in {label}.", null);
        return IsTell(chat) ? CheckTell(chat, text, now) : CheckChannel(chat, label, text, now);
    }

    /// <summary>A tell that starts with, or is only a greeting to, someone else who is around.</summary>
    private WrongChatWarning? CheckTell(string chat, string text, long now)
    {
        var partner = NameOf(chat).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var (speaker, seen) in speakers)
        {
            if (!Within(seen.At, now, Around)) continue;
            var first = speaker.Split(' ')[0];
            // Someone with the same first name, or a name too short to be sure about.
            if (first.Length < 3 || partner.Contains(first, StringComparer.OrdinalIgnoreCase)) continue;
            if (!Addresses(text, first)) continue;
            return new WrongChatWarning($"name|{speaker}", $"This tell goes to {NameOf(chat)}, but it starts with {first}.", seen.Chat);
        }

        return null;
    }

    /// <summary>"Aya, are you there", "hey Aya are you there" and "thanks Aya". Not "Aya is coming too".</summary>
    private static bool Addresses(string text, string first)
    {
        if (!text.Contains(first, StringComparison.OrdinalIgnoreCase)) return false;
        var name = Regex.Escape(first);
        return Regex.IsMatch(text, $@"^(?:{name}\s*(?:[,!?:]|$)|{Greeting}[,!]?\s+{name}(?![\p{{L}}\p{{N}}'\-]))", RegexOptions.IgnoreCase);
    }

    private WrongChatWarning? CheckChannel(string chat, string label, string text, long now)
    {
        var (from, at) = LastUnanswered(now);
        if (Private.IsMatch(text)) return new WrongChatWarning("private", $"This looks private, and everyone in {label} can read it.", from);

        // You were just told something and have not answered, while nobody is talking here.
        if (from == null || !Within(at, now, Fresh) || Everyone.IsMatch(text)) return null;
        var (theirs, mine) = chats.GetValueOrDefault(chat, (long.MinValue, long.MinValue));
        if (Within(theirs, now, Quiet) || Within(mine, now, Quiet)) return null;
        return new WrongChatWarning($"tell|{from}", $"This goes to {label}. {NameOf(from)} just sent you a tell that you haven't answered.", from);
    }

    /// <summary>The newest tell you have not answered yet.</summary>
    private (string? From, long At) LastUnanswered(long now)
    {
        string? from = null;
        var at = long.MinValue;
        foreach (var (chat, (theirs, mine)) in chats)
        {
            if (!IsTell(chat) || !Within(theirs, now, Around) || mine >= theirs || theirs <= at) continue;
            (from, at) = (chat, theirs);
        }

        return (from, at);
    }
}
