using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GrammarChat;

/// <summary>Cleans up what models wrap around an answer, and makes text fit in a chat message.</summary>
public static class AnswerText
{
    private static readonly Regex Thinking = new(@"<think(?:ing)?>.*?</think(?:ing)?>", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);
    private static readonly Regex Intro = new(@"^(?:sure|certainly|of course|okay|ok|here(?:'s| is| are)|corrected (?:message|version|text)s?|(?:the )?corrections?)\b[^:]*:$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Label = new(@"^(?:corrected(?: (?:message|version|text))?|(?:version|option|suggestion) \d)\s*:\s+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Bullet = new(@"^(?:\d[.)]|[-*•])\s+", RegexOptions.Compiled);

    /// <summary>Drops the thinking some models (often local ones) write into the answer itself.</summary>
    public static string WithoutThinking(string reply)
    {
        reply = Thinking.Replace(reply, "");
        // Some servers cut off the opening tag.
        foreach (var tag in new[] { "</think>", "</thinking>" })
        {
            var close = reply.LastIndexOf(tag, StringComparison.OrdinalIgnoreCase);
            if (close >= 0) reply = reply[(close + tag.Length)..];
        }

        return reply.Trim();
    }

    /// <summary>
    /// The message (or messages, one per line, when several were asked for) in a model's answer, without introductions,
    /// labels, bullets or quotes around it. Anything your own message also has is left alone.
    /// </summary>
    public static List<string> Lines(string original, string reply, bool several)
    {
        original = original.Trim();
        var lines = WithoutThinking(reply).Split('\n')
            .Select(line => new string(line.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim())
            .Where(line => line.Length > 0 && !line.StartsWith("```", StringComparison.Ordinal))
            .ToList();
        if (lines.Count > 1 && Intro.IsMatch(lines[0]) && !Intro.IsMatch(original)) lines.RemoveAt(0);
        if (!several && lines.Count > 1) lines = [string.Join(' ', lines)];
        return lines.Select(line => Unwrap(original, line, several)).Where(line => line.Length > 0).ToList();
    }

    private static string Unwrap(string original, string line, bool several)
    {
        if (line == original) return line;
        if (several && !Bullet.IsMatch(original)) line = Bullet.Replace(line, "");
        if (!Label.IsMatch(original)) line = Label.Replace(line, "");
        foreach (var (open, close) in new[] { ("**", "**"), ("\"", "\""), ("“", "”"), ("`", "`") })
        {
            if (original.StartsWith(open, StringComparison.Ordinal) || line.Length <= open.Length + close.Length) continue;
            if (!line.StartsWith(open, StringComparison.Ordinal) || !line.EndsWith(close, StringComparison.Ordinal)) continue;
            var inside = line[open.Length..^close.Length];
            // "Hi" and "bye" is two quotes, not one around everything.
            if (inside.Contains(open, StringComparison.Ordinal) || inside.Contains(close, StringComparison.Ordinal)) continue;
            line = inside.Trim();
        }

        return line;
    }

    /// <summary>Shortens text to fit, at the end of a sentence if one is near, or else after a whole word.</summary>
    public static string Fit(string text, int maxBytes)
    {
        text = text.Trim();
        if (maxBytes <= 0) return "";
        if (Encoding.UTF8.GetByteCount(text) <= maxBytes) return text;
        var (used, end) = (0, 0);
        foreach (var rune in text.EnumerateRunes())
        {
            if (used + rune.Utf8SequenceLength > maxBytes) break;
            used += rune.Utf8SequenceLength;
            end += rune.Utf16SequenceLength;
        }

        if (end == 0) return "";
        for (var i = end - 1; i >= end / 2; i--)
        {
            if (text[i] is '。' or '！' or '？') return text[..(i + 1)];
            if (text[i] is '.' or '!' or '?' && (i + 1 >= text.Length || text[i + 1] == ' ')) return text[..(i + 1)];
        }

        if (text[end] == ' ') return text[..end].TrimEnd();
        var space = text.LastIndexOf(' ', end - 1);
        return space >= end / 2 ? text[..space].TrimEnd() : text[..end];
    }

    /// <summary>The readable part of an error answer: most services put it in error.message.</summary>
    public static string ErrorMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0) root = root[0];
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("error", out var error)) root = error;
                if (root.ValueKind == JsonValueKind.String) return Cut(root.GetString()!);
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String)
                    return Cut(message.GetString()!);
            }
        }
        catch (JsonException)
        {
            // Not JSON: show it as it is.
        }

        return Cut(body);

        static string Cut(string text) => text.Length <= 200 ? text : text[..200] + "...";
    }
}
