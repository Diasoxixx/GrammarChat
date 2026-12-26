using System.Diagnostics;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;

namespace GrammarChat;

/// <summary>
/// The text of a message in the tell windows and the history browser: drag to select (across messages too),
/// Ctrl+C or right-click to copy, and web links you can click. ImGui can't select plain text, so the text is
/// wrapped and drawn here, line by line.
/// </summary>
public sealed partial class Plugin
{
    private readonly record struct TextLine(int Start, int Length);
    private readonly record struct LinkSpan(int Start, int End);

    private sealed class TextSelection
    {
        public Conversation? Convo;
        public bool Active;
        public int AIndex, AChar, FIndex, FChar;
        public LogEntry? AEntry, FEntry;
        public bool Dragging, Moved;
        public string? DownLink;
        public LogEntry? DownEntry;
        public string? ContextLink;
        /// <summary>The message that was right-clicked.</summary>
        public LogEntry? ContextEntry;
        public bool HitThisFrame;
    }

    private readonly TextSelection textSel = new();
    private bool copyWasDown;

    private static readonly Regex LinkPattern = new(@"(?:https?://|www\.)[^\s<>""]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Dictionary<(string Text, int First, int Width, int Size, int Font), TextLine[]> WrapCache = new();
    private static readonly TextLine[] EmptyLines = [new TextLine(0, 0)];

    // ---------------------------------------------------------------- Links

    private static List<LinkSpan> FindLinks(string text)
    {
        var result = new List<LinkSpan>();
        if (text.Length < 4 || (!text.Contains("http", StringComparison.OrdinalIgnoreCase) && !text.Contains("www.", StringComparison.OrdinalIgnoreCase)))
            return result;
        foreach (Match match in LinkPattern.Matches(text))
        {
            var end = match.Index + match.Length;
            // A full stop or bracket right after a link belongs to the sentence.
            while (end > match.Index + 4 && ".,;:!?)]}'\"".Contains(text[end - 1]) && !ClosesOwnBracket(text, match.Index, end)) end--;
            if (end - match.Index > 6) result.Add(new LinkSpan(match.Index, end));
        }

        return result;
    }

    /// <summary>True when the link ends with a bracket it opened itself, as in ".../wiki/Titan_(Hard)".</summary>
    private static bool ClosesOwnBracket(string text, int start, int end)
    {
        if (text[end - 1] != ')') return false;
        var link = text.AsSpan(start, end - start);
        return link.Count('(') >= link.Count(')');
    }

    private static string? LinkAt(string text, List<LinkSpan> links, int cell)
    {
        foreach (var link in links)
        {
            if (cell >= link.Start && cell < link.End) return text[link.Start..link.End];
        }

        return null;
    }

    /// <summary>Opens a web link in the browser. Only http and https.</summary>
    private static void OpenLink(string url)
    {
        if (url.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) url = "https://" + url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) return;
        try
        {
            Process.Start(new ProcessStartInfo { FileName = uri.AbsoluteUri, UseShellExecute = true });
        }
        catch (Exception e)
        {
            Log.Warning(e, "Could not open a link");
        }
    }

    // ---------------------------------------------------------------- Wrapping

    private static float TextWidth(string text, int start, int end) =>
        end <= start ? 0f : ImGui.CalcTextSize(text.Substring(start, end - start)).X;

    /// <summary>Splits the text into lines that fit. The first line may be shorter (when it follows a name on the same row).</summary>
    private static TextLine[] WrapText(string text, float firstWidth, float width)
    {
        if (text.Length == 0) return EmptyLines;
        var key = (text, (int)MathF.Round(firstWidth), (int)MathF.Round(width), (int)MathF.Round(ImGui.GetFontSize() * 10f), (int)MathF.Round(ImGui.CalcTextSize(FontProbe).X * 10f));
        if (WrapCache.TryGetValue(key, out var cached)) return cached;
        if (WrapCache.Count > 1500) WrapCache.Clear();

        var lines = new List<TextLine>();
        var pos = 0;
        while (pos <= text.Length)
        {
            var newline = text.IndexOf('\n', pos);
            var end = newline < 0 ? text.Length : newline;
            if (end == pos) lines.Add(new TextLine(pos, 0));
            else WrapParagraph(text, pos, end, lines, firstWidth, width);
            if (newline < 0) break;
            pos = newline + 1;
        }

        var result = lines.ToArray();
        WrapCache[key] = result;
        return result;
    }

    /// <summary>The text with line breaks where it would pass the width.</summary>
    internal static string WrappedText(string text, float width) =>
        ImGui.CalcTextSize(text).X <= width ? text : string.Join('\n', WrapText(text, width, width).Select(l => text.Substring(l.Start, l.Length)));

    private static void WrapParagraph(string text, int start, int end, List<TextLine> lines, float firstWidth, float width)
    {
        var s = start;
        while (s < end)
        {
            var room = lines.Count == 0 ? firstWidth : width;
            var fit = s;
            var cur = s;
            var byChars = false;
            while (cur < end)
            {
                // The next word, with the spaces in front of it.
                var tokenEnd = cur;
                while (tokenEnd < end && text[tokenEnd] == ' ') tokenEnd++;
                while (tokenEnd < end && text[tokenEnd] != ' ') tokenEnd++;
                var tooWide = TextWidth(text, s, tokenEnd) > room;
                if (tooWide && fit > s) break;
                if (tooWide)
                {
                    // One word wider than the line: break it anywhere.
                    var low = 1;
                    var high = tokenEnd - s;
                    while (low < high)
                    {
                        var mid = (low + high + 1) / 2;
                        if (TextWidth(text, s, s + mid) <= room) low = mid;
                        else high = mid - 1;
                    }

                    if (s + low < end && char.IsLowSurrogate(text[s + low])) low = low > 1 ? low - 1 : Math.Min(2, end - s);
                    fit = s + low;
                    cur = fit;
                    byChars = true;
                    break;
                }

                fit = tokenEnd;
                cur = tokenEnd;
            }

            lines.Add(new TextLine(s, fit - s));
            if (byChars)
            {
                s = fit;
                continue;
            }

            s = cur;
            while (s < end && text[s] == ' ') s++;
        }
    }

    /// <summary>Which character of the line is at this many pixels from its left. With "cell" it's the character under the mouse, otherwise the nearest gap between two.</summary>
    private static int CharAt(string text, TextLine line, float dx, bool cell)
    {
        if (dx <= 0f || line.Length == 0) return line.Start;
        var low = 0;
        var high = line.Length;
        // Smallest count of characters that is wider than dx.
        while (low < high)
        {
            var mid = (low + high) / 2;
            if (TextWidth(text, line.Start, line.Start + mid + 1) > dx) high = mid;
            else low = mid + 1;
        }

        if (low >= line.Length) return cell ? line.Start + line.Length : line.Start + line.Length;
        if (cell) return line.Start + low;
        var before = TextWidth(text, line.Start, line.Start + low);
        var after = TextWidth(text, line.Start, line.Start + low + 1);
        return line.Start + (dx - before < after - dx ? low : low + 1);
    }

    // ---------------------------------------------------------------- Selection

    private bool HasSelection(Conversation convo) =>
        textSel.Convo == convo && textSel.Active && (textSel.AIndex != textSel.FIndex || textSel.AChar != textSel.FChar);

    private void ClearSelection()
    {
        textSel.Active = false;
        textSel.Dragging = false;
        textSel.Moved = false;
        textSel.AEntry = textSel.FEntry = null;
        textSel.DownLink = null;
        textSel.DownEntry = null;
    }

    private (int StartIndex, int StartChar, int EndIndex, int EndChar) SelectionRange()
    {
        var s = textSel;
        return s.AIndex < s.FIndex || (s.AIndex == s.FIndex && s.AChar <= s.FChar)
            ? (s.AIndex, s.AChar, s.FIndex, s.FChar)
            : (s.FIndex, s.FChar, s.AIndex, s.AChar);
    }

    private bool SelectedPart(Conversation convo, int index, int length, out int from, out int to)
    {
        from = to = 0;
        if (!HasSelection(convo)) return false;
        var (si, sc, ei, ec) = SelectionRange();
        if (index < si || index > ei) return false;
        from = index == si ? Math.Clamp(sc, 0, length) : 0;
        to = index == ei ? Math.Clamp(ec, 0, length) : length;
        return from < to;
    }

    private string SelectedText(Conversation convo)
    {
        if (!HasSelection(convo)) return "";
        var (si, sc, ei, ec) = SelectionRange();
        var builder = new StringBuilder();
        for (var i = si; i <= ei && i < convo.Messages.Count; i++)
        {
            var message = convo.Messages[i];
            var from = i == si ? Math.Clamp(sc, 0, message.Text.Length) : 0;
            var to = i == ei ? Math.Clamp(ec, 0, message.Text.Length) : message.Text.Length;
            if (to <= from && si != ei) continue;
            var part = message.Text[from..Math.Max(from, to)];
            if (si == ei)
            {
                builder.Append(part);
                continue;
            }

            if (builder.Length > 0) builder.Append('\n');
            if (from == 0) builder.Append(message.Mine ? MyDisplayName(config.Messenger) : ShortName(message.Speaker)).Append(": ");
            builder.Append(part);
        }

        return builder.ToString();
    }

    /// <summary>Copies the text. False when another program kept the clipboard busy.</summary>
    private static bool CopyText(string text)
    {
        if (text.Length == 0) return true;
        // Another program can hold the clipboard for a moment, so try a few times before giving up quietly.
        for (var tries = 0; tries < 8; tries++)
        {
            if (WinClipboard.TrySetText(text)) return true;
            Thread.Sleep(4);
        }

        Log.Warning("Could not copy: another program is using the clipboard.");
        return false;
    }

    /// <summary>Entries for the right-click menu: open or copy the link under the mouse, and copy the selected text.</summary>
    private void DrawTextMenuItems(Conversation convo)
    {
        if (textSel.ContextLink is { } link)
        {
            if (ImGui.Selectable("Open link")) OpenLink(link);
            if (ImGui.Selectable("Copy link")) CopyText(link);
        }

        if (HasSelection(convo) && ImGui.Selectable("Copy selected text")) CopyText(SelectedText(convo));
        if (textSel.ContextEntry is { } entry && ImGui.Selectable("Remind me about this..."))
        {
            var sent = Today.When(entry.Time) ?? DateTime.Now;
            var when = PlanTime.Find(entry.Text, sent, LocalOffset(sent));
            reminderEditing = null;
            NewReminder(entry.Text, convo.Key, when > DateTime.Now ? when : null);
        }
    }

    /// <summary>A selection points at message numbers: drop it if the list changed under it.</summary>
    private void CheckSelection(Conversation convo)
    {
        var s = textSel;
        if (!s.Active || s.Convo != convo) return;
        var count = convo.Messages.Count;
        if (s.AIndex >= count || s.FIndex >= count
            || !ReferenceEquals(convo.Messages[s.AIndex], s.AEntry) || !ReferenceEquals(convo.Messages[s.FIndex], s.FEntry))
            ClearSelection();
    }

    /// <summary>Called once after the messages are drawn: finishes a drag, scrolls while dragging at an edge, and handles a plain click.</summary>
    private void FinishTextInteraction(Conversation convo, bool jumpOnClick, bool clickedHere)
    {
        var s = textSel;
        if (s.Convo != convo) return;
        if (clickedHere && !s.HitThisFrame) ClearSelection();

        // Ctrl+C, unless a text box is being typed in.
        // Read from Windows, like the other shortcuts: the game keeps keys to itself while no text box is active.
        var copyDown = KeyDown(Keys.Control) && KeyDown(0x43);
        if (copyDown && !copyWasDown && HasSelection(convo) && !ImGui.GetIO().WantTextInput && GameFocused()
            && ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
            CopyText(SelectedText(convo));
        copyWasDown = copyDown;

        if (!s.Dragging) return;

        if (ImGui.IsMouseDragging(ImGuiMouseButton.Left, 3f)) s.Moved = true;
        var mouse = ImGui.GetMousePos();
        var top = ImGui.GetWindowPos().Y;
        var bottom = top + ImGui.GetWindowHeight();
        if (mouse.Y < top + 12f) ImGui.SetScrollY(Math.Max(0f, ImGui.GetScrollY() - 18f));
        else if (mouse.Y > bottom - 12f) ImGui.SetScrollY(ImGui.GetScrollY() + 18f);

        if (ImGui.IsMouseDown(ImGuiMouseButton.Left)) return;
        s.Dragging = false;
        if (s.Moved || s.AIndex != s.FIndex || s.AChar != s.FChar) return;

        // Let go without dragging: a click.
        var link = s.DownLink;
        var entry = s.DownEntry;
        ClearSelection();
        if (link != null) OpenLink(link);
        else if (jumpOnClick && entry != null) ShowInContext(entry);
    }

    // ---------------------------------------------------------------- Drawing

    /// <summary>
    /// Draws the text of one message and handles the mouse on it. <paramref name="x0"/> is where the first line starts,
    /// <paramref name="left"/> where the others do (they differ when the text follows a name on the same row).
    /// </summary>
    private void DrawBody(Conversation convo, int index, LogEntry entry, Vector4 color, bool compact, float left, float total, float x0, float bandTop)
    {
        var text = entry.Text;
        var lh = ImGui.GetTextLineHeight();
        var firstWidth = Math.Max(30f, total - (x0 - left));
        var lines = WrapText(text, firstWidth, Math.Max(30f, total));
        var y0 = ImGui.GetCursorScreenPos().Y;
        var height = lines.Length * lh;
        var dl = ImGui.GetWindowDrawList();
        var mouse = ImGui.GetMousePos();

        // Invisible buttons over the text: they stop a drag on the text from moving the whole window.
        bool over;
        if (!compact)
        {
            ImGui.InvisibleButton($"##t{index}", new Vector2(Math.Max(1f, total), height));
            over = ImGui.IsItemHovered();
        }
        else
        {
            ImGui.InvisibleButton($"##t{index}", new Vector2(firstWidth, lh));
            over = ImGui.IsItemHovered();
            if (lines.Length > 1)
            {
                ImGui.SetCursorScreenPos(new Vector2(left, y0 + lh));
                ImGui.InvisibleButton($"##u{index}", new Vector2(Math.Max(1f, total), (lines.Length - 1) * lh));
                over |= ImGui.IsItemHovered();
            }
        }

        var links = FindLinks(text);
        var selected = SelectedPart(convo, index, text.Length, out var selFrom, out var selTo);
        var selColor = Theme.U(Theme.A(Theme.Cyan, 0.38f));
        var textColor = Theme.U(color);
        var linkColor = Theme.U(Theme.Cyan);

        for (var li = 0; li < lines.Length; li++)
        {
            var line = lines[li];
            var ox = li == 0 ? x0 : left;
            var oy = y0 + li * lh;
            var lineEnd = line.Start + line.Length;

            if (selected)
            {
                var a = Math.Max(selFrom, line.Start);
                var b = Math.Min(selTo, lineEnd);
                if (a < b || (selFrom <= line.Start && selTo > lineEnd && line.Length == 0))
                {
                    var xa = ox + TextWidth(text, line.Start, a);
                    var xb = ox + TextWidth(text, line.Start, Math.Max(a, b));
                    if (selTo > lineEnd) xb += 4f; // The selection goes on to the next line.
                    dl.AddRectFilled(new Vector2(xa, oy), new Vector2(Math.Max(xb, xa + 3f), oy + lh), selColor);
                }
            }

            if (line.Length == 0) continue;
            var pieceStart = line.Start;
            var linkIndex = 0;
            while (pieceStart < lineEnd)
            {
                while (linkIndex < links.Count && links[linkIndex].End <= pieceStart) linkIndex++;
                var inLink = linkIndex < links.Count && links[linkIndex].Start <= pieceStart;
                var pieceEnd = inLink
                    ? Math.Min(lineEnd, links[linkIndex].End)
                    : linkIndex < links.Count ? Math.Min(lineEnd, links[linkIndex].Start) : lineEnd;
                var px = pieceStart == line.Start ? ox : ox + TextWidth(text, line.Start, pieceStart);
                dl.AddText(new Vector2(px, oy), inLink ? linkColor : textColor, text.Substring(pieceStart, pieceEnd - pieceStart));
                if (inLink)
                {
                    var pw = TextWidth(text, pieceStart, pieceEnd);
                    dl.AddLine(new Vector2(px, oy + lh - 1f), new Vector2(px + pw, oy + lh - 1f), linkColor, 1f);
                }

                pieceStart = pieceEnd;
            }
        }

        // The mouse.
        var s = textSel;
        var lineUnder = Math.Clamp((int)MathF.Floor((mouse.Y - y0) / lh), 0, lines.Length - 1);
        var under = lines[lineUnder];
        var originUnder = lineUnder == 0 ? x0 : left;
        string? hoverLink = null;
        if (over && links.Count > 0)
        {
            var textEnd = originUnder + TextWidth(text, under.Start, under.Start + under.Length);
            if (mouse.X <= textEnd + 1f) hoverLink = LinkAt(text, links, CharAt(text, under, mouse.X - originUnder, true));
        }

        if (hoverLink != null && !s.Dragging) Theme.Tip($"{hoverLink}\nClick to open");
        if (over && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) (s.ContextLink, s.ContextEntry) = (hoverLink, entry);

        if (over && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            var at = CharAt(text, under, mouse.X - originUnder, false);
            s.Convo = convo;
            s.Active = true;
            (s.AIndex, s.AChar, s.AEntry) = (index, at, entry);
            (s.FIndex, s.FChar, s.FEntry) = (index, at, entry);
            s.Dragging = true;
            s.Moved = false;
            s.DownLink = hoverLink;
            s.DownEntry = entry;
            s.HitThisFrame = true;
        }
        else if (s.Dragging && s.Convo == convo && ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            // The mouse is somewhere on this message (or on its name row): the selection reaches there.
            if (mouse.Y >= bandTop && mouse.Y < y0 + height + ImGui.GetStyle().ItemSpacing.Y + 2f)
            {
                var at = mouse.Y < y0 ? 0
                    : mouse.Y >= y0 + height ? text.Length
                    : CharAt(text, under, mouse.X - originUnder, false);
                (s.FIndex, s.FChar, s.FEntry) = (index, at, entry);
            }
        }
    }
}
