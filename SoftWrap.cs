using System.Text;

namespace GrammarChat;

/// <summary>
/// Word wrap for an ImGui text box that cannot wrap by itself.
/// The wrapped text is the same text with some spaces swapped for line breaks, and nothing added or removed.
/// So its length is unchanged, and so is the position of every character: the cursor and any selection stay put.
/// A line break here is always "a space that happens to fall at the end of a line", so turning every line break
/// back into a space (<see cref="Flatten"/>) gives exactly what was typed.
/// </summary>
internal static class SoftWrap
{
    /// <summary>How wide a piece of UTF-8 text is when drawn, in pixels.</summary>
    internal delegate float Measure(ReadOnlySpan<byte> utf8);

    private const byte Space = (byte)' ';
    private const byte Break = (byte)'\n';

    private static bool IsSeparator(byte b) => b is Space or Break;

    /// <summary>
    /// Sets each run of spaces and line breaks in <paramref name="text"/> to spaces, except where the next word would
    /// not fit on the line: there the last one of the run becomes a line break. A word wider than a whole line stays
    /// on a line of its own. Returns true if any byte changed. Only spaces and line breaks are ever touched.
    /// </summary>
    public static bool Reflow(Span<byte> text, float width, float spaceWidth, Measure measure)
    {
        var changed = false;
        var i = 0;
        var lineWidth = 0f;
        var lineHasWord = false;

        while (i < text.Length)
        {
            var runStart = i;
            while (i < text.Length && IsSeparator(text[i])) i++;
            var runEnd = i;

            var wordStart = i;
            while (i < text.Length && !IsSeparator(text[i])) i++;
            var wordEnd = i;

            var breakHere = false;
            if (wordStart == wordEnd)
            {
                // Only separators are left, so nothing follows that could need a new line.
            }
            else
            {
                var wordWidth = measure(text[wordStart..wordEnd]);
                var gap = (runEnd - runStart) * spaceWidth;
                if (!lineHasWord)
                {
                    lineWidth = gap + wordWidth;
                    lineHasWord = true;
                }
                else if (lineWidth + gap + wordWidth <= width)
                {
                    lineWidth += gap + wordWidth;
                }
                else
                {
                    breakHere = true;
                    lineWidth = wordWidth;
                }
            }

            for (var k = runStart; k < runEnd; k++)
            {
                var wanted = breakHere && k == runEnd - 1 ? Break : Space;
                if (text[k] == wanted) continue;
                text[k] = wanted;
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>The same as the span version, for a string. Line breaks already in it are ignored: it is wrapped from scratch.</summary>
    public static string Reflow(string text, float width, float spaceWidth, Measure measure)
    {
        if (text.Length == 0) return text;
        var bytes = Encoding.UTF8.GetBytes(text);
        // Every space and line break is set to what it should be, so what the text had before makes no difference.
        Reflow(bytes, width, spaceWidth, measure);
        return Encoding.UTF8.GetString(bytes);
    }

    /// <summary>What was typed: every line break put back to the space it came from.</summary>
    public static string Flatten(string wrapped) => wrapped.Contains('\n') ? wrapped.Replace('\n', ' ') : wrapped;

    /// <summary>How many lines the wrapped text takes up.</summary>
    public static int CountLines(string wrapped)
    {
        var lines = 1;
        foreach (var c in wrapped)
        {
            if (c == '\n') lines++;
        }

        return lines;
    }
}
