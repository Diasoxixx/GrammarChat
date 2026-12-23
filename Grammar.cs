using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GrammarChat;

public sealed record Fix(int Offset, int Length, string Replacement);
/// <summary>Options holds only versions that differ from Original.</summary>
/// <param name="Note">Something to tell you about the check, such as suggestions that were hidden.</param>
/// <param name="Correct">The AI found nothing to fix; the options are only other ways to say it.</param>
public sealed record Result(string Original, IReadOnlyList<string> Options, string Note = "", bool Correct = false);

public static class Grammar
{
    // Chat commands whose text is a message. Other slash commands are left alone.
    private static readonly Regex ChatPrefix = new(
        @"^(/(?:tell|t)\s+(?:<\w+>|\S+\s+\S+@\S+|\S+\s+\S+)\s+" +
        @"|/(?:say|s|yell|y|shout|sh|party|p|alliance|a|freecompany|fc|reply|r|novice|n|beginner|b|pvpteam|pt|emote|em|(?:cwlinkshell|cwl|linkshell|l)[1-8])\s+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Splits "/p hello" into ("/p ", "hello"). Returns null for non-chat commands.</summary>
    public static (string Prefix, string Body)? Split(string input)
    {
        var match = ChatPrefix.Match(input);
        if (match.Success) return (match.Value, input[match.Length..]);
        return input.StartsWith('/') ? null : ("", input);
    }

    public static async Task<Result> CheckAsync(HttpClient http, Configuration config, string text, CancellationToken token)
    {
        var json = await Net.WithTimeoutAsync(config, "LanguageTool", token, async cancel =>
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["text"] = text,
                ["language"] = config.Language,
            });
            using var response = await http.PostAsync($"{config.Server.TrimEnd('/')}/v2/check", content, cancel).ConfigureAwait(false);
            if ((int)response.StatusCode is 429 or 502 or 503 or 504) throw new TransientException($"LanguageTool returned {(int)response.StatusCode}.");
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        }).ConfigureAwait(false);
        var guarded = config.ProtectGameWords ? (WordGuard.Current ?? WordGuard.Basic).Find(text) : [];
        return Parse(text, json, config.IgnoredWords, guarded);
    }

    public static Result Parse(string text, string json, string ignoredWords, IReadOnlyList<Protected>? guarded = null)
    {
        var ignored = ignoredWords.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        using var doc = JsonDocument.Parse(json);
        var fixes = new List<Fix>();
        var end = 0;

        foreach (var m in doc.RootElement.GetProperty("matches").EnumerateArray().OrderBy(m => m.GetProperty("offset").GetInt32()))
        {
            var offset = m.GetProperty("offset").GetInt32();
            var length = m.GetProperty("length").GetInt32();
            var replacements = m.GetProperty("replacements");
            if (offset < end || offset + length > text.Length || replacements.GetArrayLength() == 0) continue;
            if (ignored.Contains(text.Substring(offset, length))) continue;
            // Never touch a game word or name.
            if (guarded != null && guarded.Any(g => offset < g.Start + g.Length && g.Start < offset + length)) continue;

            fixes.Add(new Fix(offset, length, replacements[0].GetProperty("value").GetString() ?? ""));
            end = offset + length;
        }

        var corrected = new StringBuilder(text);
        for (var i = fixes.Count - 1; i >= 0; i--)
            corrected.Remove(fixes[i].Offset, fixes[i].Length).Insert(fixes[i].Offset, fixes[i].Replacement);

        var fixedText = corrected.ToString();
        return new Result(text, fixedText == text ? [] : [fixedText]);
    }
}
