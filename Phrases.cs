using System.Text.RegularExpressions;

namespace GrammarChat;

/// <summary>Quick phrases with parts that are filled in when you pick one: "Hi {name}!". Pure logic with no game code.</summary>
public static class Phrases
{
    /// <summary>What can be filled in, and what it stands for.</summary>
    public static readonly (string Name, string Means)[] Parts =
    [
        ("name", "the first name of the person you write to (in a channel: who spoke last)"),
        ("me", "your own first name"),
        ("job", "your job"),
        ("place", "where you are"),
        ("world", "the world you are on"),
        ("time", "the server time"),
    ];

    private static readonly Regex Part = new(@"\{(?<n>[A-Za-z]+)\}", RegexOptions.Compiled);

    public static bool HasParts(string phrase) => Part.Matches(phrase).Any(m => IsPart(m.Groups["n"].Value));

    private static bool IsPart(string name) => Parts.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The phrase with every part filled in. One that isn't known now is left out; other text in braces stays as it is.</summary>
    /// <param name="value">What a part stands for, or null when that isn't known.</param>
    public static string Fill(string phrase, Func<string, string?> value)
    {
        var gone = false;
        var text = Part.Replace(phrase, m =>
        {
            var name = m.Groups["n"].Value.ToLowerInvariant();
            if (!IsPart(name)) return m.Value;
            if (value(name) is { Length: > 0 } known) return known;
            gone = true;
            return "";
        });
        // "Hi {name}, ..." without a name is "Hi, ...", not "Hi , ...".
        return gone ? Regex.Replace(Regex.Replace(text, @" {2,}", " "), @" +(?=[,.!?]|$)", "").Trim() : text;
    }

    /// <summary>"Aya" from "Aya Kai@Omega" or "Aya Kai". Null when it doesn't look like a name.</summary>
    public static string? FirstName(string player)
    {
        // Names from another world, or with a party number in front, can bring the game's own signs along.
        var first = new string(player.Split('@')[0].SkipWhile(c => !char.IsLetter(c)).ToArray()).Split(' ')[0];
        return first.Length > 1 ? first : null;
    }
}
