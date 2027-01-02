namespace GrammarChat;

/// <summary>One setting, for the search box in the menu.</summary>
/// <param name="Section">The heading (or the part that opens) it is under, to scroll to. Empty: the top of the page.</param>
/// <param name="Words">Other words people may look for it with.</param>
public sealed record SettingEntry(string Page, string Section, string Label, string Words = "");

/// <summary>The settings you can search for, and the search. Pure logic with no game code.</summary>
public static class FindSetting
{
    public static readonly SettingEntry[] All =
    [
        new("Today", "Plans and reminders", "New reminder", "plan event alarm raid time remind"),
        new("Today", "Reminder settings", "Look for plans in my chats", "event raid time detect"),
        new("Today", "Reminder settings", "Minutes before", "reminder early alarm"),
        new("Today", "Reminder settings", "Also show it in the game chat (only you see it)", "reminder"),
        new("Today", "Reminder settings", "Play a sound", "reminder alarm noise mute"),
        new("Today", "Say hello again settings", "Show friends I haven't talked to for a while", "quiet old hello nudge"),
        new("Today", "Say hello again settings", "Days without talking", "friends hello"),
        new("Today", "Say hello again settings", "Add a \"Write with AI\" button", "hello friends"),

        new("Grammar", "Writing style", "Style", "preset tone prompt"),
        new("Grammar", "Edit or add a style", "System prompt", "preset instructions custom delete new"),
        new("Grammar", "Game words", "Keep game words, names and slang as they are", "protect ignore ffxiv dictionary"),
        new("Grammar", "Game words", "Names from the game", "places items npc protect"),
        new("Grammar", "Game words", "Names of the people I chat with, my party and me", "friends protect"),
        new("Grammar", "Game words", "Hide suggestions that change a game word anyway", "protect"),
        new("Grammar", "Game words", "My words", "ignore ignored dictionary slang names custom never change"),
        new("Grammar", "Review changes", "Show the \"Review changes\" button with suggestions", "diff compare word by word"),
        new("Grammar", "Other text boxes", "Text boxes in other plugins (AetherLove, Aetherphone, any plugin)", "external"),
        new("Grammar", "Other text boxes", "Only windows named", "filter plugin"),
        new("Grammar", "Other text boxes", "Skip windows named", "ignore filter plugin exclude"),
        new("Grammar", "Other text boxes", "Line breaks", "enter wrap newline"),
        new("Grammar", "Other text boxes", "The game's own text boxes (party finder, mail, search info...)", "native pf letter"),
        new("Grammar", "Autocorrect", "Capitalize the first letter I type", "capital uppercase"),
        new("Grammar", "Autocorrect", "Fix words as I type (experimental)", "autocorrect spelling typo"),
        new("Grammar", "Autocorrect", "Capitalize the first word of a sentence", "capital uppercase"),
        new("Grammar", "Autocorrect", "Shortcuts: one per line, like  brb=be right back", "abbreviation expand replace text"),
        new("Grammar", "Suggestions", "How many (AI only)", "number options count"),
        new("Grammar", "Suggestions", "Put my choice in the chat bar (off: copy it)", "clipboard apply"),
        new("Grammar", "Suggestions", "Check while I type", "live automatic auto credit"),
        new("Grammar", "Model", "Model ID", "ai llm gpt"),
        new("Grammar", "Advanced", "Temperature", "creative random top p penalty"),
        new("Grammar", "Advanced", "Max output tokens", "length cut off limit"),
        new("Grammar", "Advanced", "Thinking", "reasoning effort slow"),

        new("My mistakes", "", "Count my mistakes", "track statistics learn errors"),

        new("Replies", "", "Draft a reply when a tell arrives", "automatic answer auto"),
        new("Replies", "", "Ask me how to answer first", "instruction"),
        new("Replies", "", "Draft a reply when a party message arrives", "automatic answer auto"),
        new("Replies", "Replies in other plugins", "Show a Reply button when I'm typing in a chat", "aetherlove aetherphone detect mark box"),
        new("Replies", "Replies in other plugins", "Read my open AetherLove chat, so I don't have to copy", "aetherphone copy paste clipboard dating match"),
        new("Replies", "How replies sound", "Reply prompt", "style tone preset"),
        new("Replies", "Edit or add a reply style", "New style name", "reply prompt custom delete"),
        new("Replies", "Model", "Model ID", "reply ai llm gpt"),
        new("Replies", "Advanced", "Temperature", "reply creative tokens thinking"),

        new("Smart", "Wrong chat warning", "Warn me when a message looks meant for someone else", "mistell wrong channel"),
        new("Smart", "Wrong chat warning", "Warn me when a message may sound harsh", "tone check rude caps kind"),
        new("Smart", "Sounds like me", "Replies sound like me", "voice personal my style"),
        new("Smart", "Sounds like me", "Grammar checks keep my own voice", "personal my style"),
        new("Smart", "Sounds like me", "Example messages", "voice learn"),
        new("Smart", "Game-aware replies", "Replies know what I am doing in the game", "job duty zone context"),
        new("Smart", "Game-aware replies", "Include my party's jobs", "context"),
        new("Smart", "Voice typing", "Speech-to-text service", "microphone speak dictation whisper talk"),
        new("Smart", "Voice typing", "Microphone", "voice mic speak input device"),
        new("Smart", "Voice typing", "Check grammar right after", "voice speak"),
        new("Smart", "Friend memory", "Remember what matters to my friends, and remind me", "facts birthday notes"),
        new("Smart", "Friend memory", "Quiet minutes first", "friends learn"),
        new("Smart", "Friend memory", "Forget everything", "delete clear friends memory privacy"),
        new("Smart", "Catch me up", "Offer a short summary when I missed a lot in a messenger window", "catch up recap summarize"),
        new("Smart", "Ask your logs", "Most text to send", "question search history tokens"),

        new("Messenger", "", "Use the messenger", "window im instant tells on off"),
        new("Messenger", "Open a conversation", "Player", "tell new chat channel"),
        new("Messenger", "Behavior", "Put conversations in tabs, in one window", "tabbed"),
        new("Messenger", "Behavior", "Open a window when someone tells me", "incoming popup automatic"),
        new("Messenger", "Behavior", "Open a window when I tell someone from the chat bar", "outgoing"),
        new("Messenger", "Behavior", "Hide tells in the game chat while their window is open", "native"),
        new("Messenger", "Behavior", "Keep my conversation history and show it again next time", "logs save"),
        new("Messenger", "Behavior", "Reopen my conversations when the game starts", "restore remember"),
        new("Messenger", "Behavior", "Flash the title bar for unread messages", "blink notification"),
        new("Messenger", "Behavior", "New message sound", "notification noise mute alert"),
        new("Messenger", "Quick phrases", "Quick phrases", "canned text templates name place job time fill in"),
        new("Messenger", "Look", "XIV Instant Messenger", "style theme appearance window"),
        new("Messenger", "Look", "One line per message", "compact"),
        new("Messenger", "Look", "Show times", "timestamps clock 24-hour 12-hour seconds"),
        new("Messenger", "Look", "Show the date when the day changes", "separator"),
        new("Messenger", "Look", "A color for each speaker in channels", "colour names"),
        new("Messenger", "Look", "Text size", "font bigger smaller scale"),
        new("Messenger", "Look", "Space between lines", "spacing"),
        new("Messenger", "Look", "Show the whole conversation", "all messages shown history"),
        new("Messenger", "Look", "My name in windows", "nickname display"),
        new("Messenger", "Transparency", "Fade windows when I am not using them", "opacity idle see through"),
        new("Messenger", "Transparency", "Background opacity", "transparent see through"),
        new("Messenger", "Colors", "Their messages", "colour text names"),

        new("Chat logs", "", "Save tell and party logs", "history record"),
        new("Chat logs", "", "Messages AI remembers", "history context"),
        new("Chat logs", "Conversations", "Delete this log", "remove history privacy"),
        new("Chat logs", "Conversations", "Copy folder path", "files location"),

        new("Usage", "", "Spend today", "cost money credit tokens price"),
        new("Usage", "Breakdown", "Reset counter", "cost tokens clear"),

        new("Keys", "Shortcuts", "Check grammar", "hotkey keybind keyboard ctrl+g"),
        new("Keys", "Shortcuts", "Draft a reply", "hotkey keybind keyboard ctrl+r"),
        new("Keys", "Shortcuts", "Voice typing (hold)", "hotkey keybind keyboard push to talk"),
        new("Keys", "Shortcuts", "Put all shortcuts back to default", "hotkey keybind reset"),

        new("Connection", "", "Use AI", "turn off disable languagetool"),
        new("Connection", "AI service", "Service", "provider openrouter openai google groq custom local ollama"),
        new("Connection", "AI service", "API key", "token password account"),
        new("Connection", "AI service", "Test the connection", "works error"),
        new("Connection", "Waiting", "Timeout (seconds)", "slow wait"),
        new("Connection", "Waiting", "Try once more if it times out or the server is busy", "retry"),
        new("Connection", "LanguageTool (grammar checks when AI is off)", "Server", "own languagetool address"),
        new("Connection", "LanguageTool (grammar checks when AI is off)", "Language", "languagetool english french"),

        new("Look", "Preset", "Colors", "colour theme neon appearance"),
        new("Look", "Your colors", "Highlight", "colour theme accent"),
        new("Look", "Your colors", "Background", "colour theme dark"),

        new("Backup", "", "Make a backup", "save export settings copy move pc"),
        new("Backup", "Restore a backup", "Restore", "import load settings undo"),

        new("Self-test", "In the game", "Read the chat bar", "works broken check problem"),
        new("Self-test", "Try these", "Copy report", "works broken microphone sound connection problem bug help"),
    ];

    /// <summary>The settings that have every word you typed, best matches first. Words may be cut short: "opac" finds opacity.</summary>
    public static List<SettingEntry> Search(string text, int most = 30)
    {
        var words = text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        return All.Select((entry, index) => (Entry: entry, Index: index, Score: Score(entry, words)))
            .Where(f => f.Score > 0).OrderByDescending(f => f.Score).ThenBy(f => f.Index).Take(most).Select(f => f.Entry).ToList();
    }

    private static int Score(SettingEntry entry, string[] words)
    {
        var total = 0;
        foreach (var word in words)
        {
            var score = StartsAWord(entry.Label, word) ? 4 : StartsAWord(entry.Section, word) || StartsAWord(entry.Page, word) ? 2 : StartsAWord(entry.Words, word) ? 1 : 0;
            if (score == 0) return 0;
            total += score;
        }

        return total;
    }

    private static bool StartsAWord(string text, string word)
    {
        for (var at = text.IndexOf(word, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            if (at == 0 || !char.IsLetterOrDigit(text[at - 1])) return true;
        }

        return false;
    }
}
