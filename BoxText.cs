namespace GrammarChat;

/// <summary>
/// Turns what a plugin's text box holds into the text you actually typed. Pure logic with no game code.
/// <para>
/// Plugins that wrap long text inside their box do it by putting line breaks in the box's own copy of the text,
/// breaks you never typed. Aetherphone adds a break after the space where a line wraps. AetherLove swaps that space
/// for a break, and sends every break in its message box as a space. Copying such a box gives those breaks too,
/// so they are taken out here before the text is checked.
/// </para>
/// </summary>
public static class BoxText
{
    public const int Auto = 0;
    public const int Keep = 1;
    public const int Join = 2;

    /// <summary>Windows whose boxes use every line break for wrapping only, so all of them are spaces (in Auto).</summary>
    private static readonly string[] JoinWindows = ["AetherLove"];

    public static string FromBox(string raw, string window, int mode)
    {
        var text = raw.Replace("\r\n", "\n").Replace('\r', '\n');
        if (mode == Keep) return text;

        // A break right after a space was added for wrapping: the space is already there, so the break goes.
        var chars = new System.Text.StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n' && i > 0 && text[i - 1] is ' ' or '\t') continue;
            chars.Append(text[i]);
        }

        text = chars.ToString();
        var join = mode == Join || JoinWindows.Any(w => window.StartsWith(w, StringComparison.OrdinalIgnoreCase));
        return join ? text.Replace('\n', ' ') : text;
    }

    /// <summary>The text without any spaces or line breaks, to compare two copies that may be wrapped differently.</summary>
    public static string Squash(string text) => new(text.Where(c => !char.IsWhiteSpace(c)).ToArray());
}
