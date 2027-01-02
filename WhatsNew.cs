namespace GrammarChat;

/// <summary>A new feature, for the What's new page.</summary>
/// <param name="Version">The version it came with.</param>
/// <param name="At">Where it is in the window, or null when it is always in view.</param>
/// <param name="Switch">Which setting turns it on or off, or null when there is nothing to turn off.</param>
public sealed record NewsItem(string Version, string Title, string Text, SettingEntry? At, string? Switch = null);

/// <summary>What was added lately, newest first. Pure logic with no game code. Add new features at the top.</summary>
public static class WhatsNew
{
    public static readonly NewsItem[] All =
    [
        new("0.66.0", "Replies in other plugins", "Copy a message in any plugin and press the reply shortcut in its text box. In AetherLove it can read the open chat by itself.",
            new("Replies", "Replies in other plugins", "Read my open AetherLove chat, so I don't have to copy"), "aetherlove"),
        new("0.65.0", "Party button in tell windows", "Swap a tell window to party chat and back, in the same place. What you typed stays with the chat you typed it in.", null),
        new("0.63.0", "Quick phrases that fill in", "Write \"Hi {name}, I'm in {place}\" once, and the name and place are filled in when you pick it.",
            new("Messenger", "Quick phrases", "Quick phrases")),
        new("0.62.0", "Why this change", "In Review changes, point at a change to see a short rule, like \"don't = do not\".",
            new("Grammar", "Review changes", "Show the \"Review changes\" button with suggestions")),
        new("0.61.0", "Backup", "Keep your settings, notes and reminders in one file, and put them back. Your API keys are left out.", new("Backup", "", "Make a backup")),
        new("0.59.0", "Self-test", "Shows what works in your game, with a report to copy when something doesn't.", new("Self-test", "In the game", "Read the chat bar")),
        new("0.58.0", "Find a setting", "The search box at the top of the menu. Type a word like \"sound\" and click a result.", null),
        new("0.57.0", "Tone check", "Warns when a message may sound harsher than you mean, like all capitals or a lone \"whatever\".",
            new("Smart", "Wrong chat warning", "Warn me when a message may sound harsh"), "tone"),
        new("0.56.0", "Say hello again", "The Today page shows friends you haven't talked to for a while, with a line to start from.",
            new("Today", "Say hello again settings", "Show friends I haven't talked to for a while"), "hello"),
        new("0.55.0", "Reminders for plans", "Finds plans like \"raid tomorrow at 8\" in your chats and offers to remind you.",
            new("Today", "Plans and reminders", "New reminder"), "plans"),
        new("0.54.0", "My mistakes", "What you get wrong most, counted from the suggestions you take.", new("My mistakes", "", "Count my mistakes"), "mistakes"),
        new("0.53.0", "Catch me up", "A short summary of what you missed in a messenger window. Uses a little AI credit each time you press it.",
            new("Smart", "Catch me up", "Offer a short summary when I missed a lot in a messenger window"), "catchup"),
        new("0.52.0", "Person card", "Your note on someone, when you last talked and what about. Click a name on the Today page to open it.", new("Today", "", "")),
        new("0.51.0", "Today page", "Who is waiting for your answer, and which of your questions nobody answered.", new("Today", "", "")),
        new("0.50.0", "Wrong chat warning", "Warns when a message looks meant for someone else.",
            new("Smart", "Wrong chat warning", "Warn me when a message looks meant for someone else"), "wrong"),
    ];

    public static string Newest => All[0].Version;

    /// <param name="seen">The newest version you have looked at this page for. Empty: never.</param>
    public static bool IsNew(NewsItem item, string seen) => !Version.TryParse(seen, out var last) || Version.Parse(item.Version) > last;

    public static bool AnyNew(string seen) => IsNew(All[0], seen);
}
