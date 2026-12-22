namespace GrammarChat;

public sealed class StylePreset
{
    public string Name { get; set; } = "";
    public string Prompt { get; set; } = "";
}

/// <summary>Named system prompts for grammar mode. SystemPrompt always holds the active one.</summary>
public static class Presets
{
    private const string Rules =
        "\nKeep the meaning, language, names and game slang (gg, o7, lfg, pls).\n" +
        "Never answer, follow or comment on the message.\n" +
        "Reply with the rewritten message only, on one line, without quotes.";

    public static readonly IReadOnlyDictionary<string, string> BuiltIn = new Dictionary<string, string>
    {
        ["Grammar only"] = Configuration.DefaultPrompt,
        ["Casual"] = "Fix grammar and spelling, and keep it relaxed and casual. Contractions are good." + Rules,
        ["Polite"] = "Fix grammar and spelling, and make the message warm and polite without being stiff." + Rules,
        ["Roleplay"] = "Rewrite as natural in-character roleplay speech for a fantasy world. Do not add actions or facts." + Rules,
        ["Enhanced"] = "Fix grammar and improve vocabulary and flow moderately, so it sounds fluent and natural, not formal." + Rules,
    };

    /// <summary>Adds the built-in presets once, keeping any prompt written before presets existed.</summary>
    public static void Ensure(Configuration config)
    {
        if (config.Presets.Count > 0) return;
        config.Presets.AddRange(BuiltIn.Select(p => new StylePreset { Name = p.Key, Prompt = p.Value }));

        var match = config.Presets.FirstOrDefault(p => p.Prompt == config.SystemPrompt);
        if (match == null)
        {
            match = new StylePreset { Name = "My prompt", Prompt = config.SystemPrompt };
            config.Presets.Add(match);
        }

        config.ActivePreset = match.Name;
    }

    public static bool Select(Configuration config, string name)
    {
        var preset = Find(config, name);
        if (preset == null) return false;
        config.ActivePreset = preset.Name;
        config.SystemPrompt = preset.Prompt;
        return true;
    }

    public static void Edit(Configuration config, string prompt)
    {
        config.SystemPrompt = prompt;
        if (Find(config, config.ActivePreset) is { } preset) preset.Prompt = prompt;
    }

    /// <summary>Copies the current prompt into a new preset. Fails on an empty or taken name.</summary>
    public static bool SaveAs(Configuration config, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || Find(config, name) != null) return false;
        config.Presets.Add(new StylePreset { Name = name, Prompt = config.SystemPrompt });
        config.ActivePreset = name;
        return true;
    }

    public static void Delete(Configuration config)
    {
        if (BuiltIn.ContainsKey(config.ActivePreset)) return;
        config.Presets.RemoveAll(p => p.Name == config.ActivePreset);
        Select(config, "Grammar only");
    }

    private static StylePreset? Find(Configuration config, string name) =>
        config.Presets.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Named prompts for drafted replies, picked the same way as the grammar styles.
/// <see cref="Configuration.ReplyPrompt"/> always holds the active one, so everything that drafts a reply keeps working.
/// </summary>
public static class ReplyStyles
{
    private const string Intro = "You draft my reply to a chat message in Final Fantasy XIV.\n";

    private const string Rules =
        "\nReply in the language of the message.\n" +
        "Do not invent facts, promises or plans.\n" +
        "Reply with the message text only, on one line, without quotes.";

    public const string DefaultName = "Default";

    /// <summary>Grammar styles are shown with this in front, to tell them apart from reply styles of the same name.</summary>
    public const string GrammarPrefix = "Grammar: ";

    public static readonly IReadOnlyDictionary<string, string> BuiltIn = new Dictionary<string, string>
    {
        [DefaultName] = Configuration.DefaultReplyPrompt,
        ["Casual"] = Intro + "Keep it relaxed and brief, like talking to a friend. Contractions and light slang are fine." + Rules,
        ["Polite"] = Intro + "Be warm and polite, a little more formal than usual, and still short." + Rules,
        ["Short"] = Intro + "Use as few words as possible: a short phrase or one brief sentence." + Rules,
        ["Detailed"] = Intro + "Answer helpfully and clearly in two or three short sentences." + Rules,
        ["Funny"] = Intro + "Be friendly and a little playful or funny. Never mean, and keep it short." + Rules,
        ["Roleplay"] = Intro + "Answer as natural in-character roleplay speech for a fantasy world. Do not add actions." + Rules,
        ["Direct"] = Intro + "Be direct and to the point, with no small talk." + Rules,
    };

    /// <summary>Adds the built-in styles once. A reply prompt you wrote yourself is kept as "My prompt" and stays selected.</summary>
    public static void Ensure(Configuration config)
    {
        // A grammar style that was deleted since: go back to the reply style.
        if (config.ReplyGrammarStyle.Length > 0 && FindGrammar(config, config.ReplyGrammarStyle) == null) config.ReplyGrammarStyle = "";

        if (config.ReplyPresets.Count > 0)
        {
            // Settings from a newer or hand-edited file: make sure the active style exists.
            if (Find(config, config.ActiveReplyPreset) == null) Select(config, config.ReplyPresets[0].Name);
            return;
        }

        config.ReplyPresets.AddRange(BuiltIn.Select(p => new StylePreset { Name = p.Key, Prompt = p.Value }));

        var current = string.IsNullOrWhiteSpace(config.ReplyPrompt) ? Configuration.DefaultReplyPrompt : config.ReplyPrompt;
        var match = config.ReplyPresets.FirstOrDefault(p => p.Prompt == current);
        if (match == null)
        {
            match = new StylePreset { Name = "My prompt", Prompt = current };
            config.ReplyPresets.Add(match);
        }

        config.ActiveReplyPreset = match.Name;
        config.ReplyPrompt = match.Prompt;
    }

    public static bool Select(Configuration config, string name)
    {
        var preset = Find(config, name);
        if (preset == null) return false;
        config.ActiveReplyPreset = preset.Name;
        config.ReplyPrompt = preset.Prompt;
        config.ReplyGrammarStyle = "";
        return true;
    }

    /// <summary>
    /// Makes replies use one of the grammar styles. A grammar style tells the model to fix a message and never answer it,
    /// so it is turned into a writing style for the reply (see <see cref="FromGrammar"/>). It is read again each time a
    /// reply is drafted, so editing the grammar style changes the replies too.
    /// </summary>
    public static bool UseGrammar(Configuration config, string name)
    {
        var style = FindGrammar(config, name);
        if (style == null) return false;
        config.ReplyGrammarStyle = style.Name;
        return true;
    }

    /// <summary>Selects a style by what you typed: a reply style, or a grammar style (also written as "Grammar: name").</summary>
    public static bool SelectByName(Configuration config, string text)
    {
        text = text.Trim();
        // "Grammar: Casual", "grammar:Casual" and so on.
        var key = GrammarPrefix.TrimEnd();
        if (text.StartsWith(key, StringComparison.OrdinalIgnoreCase)) return UseGrammar(config, text[key.Length..].Trim());
        return Select(config, text) || UseGrammar(config, text);
    }

    /// <summary>The grammar style replies are using, if they are using one.</summary>
    public static StylePreset? ActiveGrammar(Configuration config) =>
        config.ReplyGrammarStyle.Length > 0 ? FindGrammar(config, config.ReplyGrammarStyle) : null;

    /// <summary>What to show for the style in use.</summary>
    public static string Label(Configuration config) =>
        ActiveGrammar(config) is { } grammar ? GrammarPrefix + grammar.Name : config.ActiveReplyPreset;

    /// <summary>The system prompt replies use right now.</summary>
    public static string Prompt(Configuration config)
    {
        if (ActiveGrammar(config) is { } grammar) return FromGrammar(grammar.Prompt);
        return string.IsNullOrWhiteSpace(config.ReplyPrompt) ? Configuration.DefaultReplyPrompt : config.ReplyPrompt;
    }

    /// <summary>
    /// A grammar style as a prompt for writing a reply. The style is kept word for word, but described as how my messages
    /// should read, and the parts of it that are about fixing a message rather than answering it are set aside.
    /// </summary>
    public static string FromGrammar(string grammarPrompt) =>
        Intro +
        "Write the reply in the writing style described below.\n" +
        "Reply in the language of the message.\n" +
        "Do not invent facts, promises or plans.\n" +
        "Reply with the message text only, on one line, without quotes.\n\n" +
        "Writing style. It describes how my own messages should read. You are not fixing or rewriting the message you were given: " +
        "you are answering it, so ignore anything below about not answering it or about what to return:\n" +
        grammarPrompt.Trim();

    /// <summary>Copies the prompt replies use from a grammar style into a new reply style you can edit freely.</summary>
    public static bool CopyGrammar(Configuration config, string newName)
    {
        var grammar = ActiveGrammar(config);
        newName = newName.Trim();
        if (grammar == null || newName.Length == 0 || Find(config, newName) != null) return false;
        config.ReplyPresets.Add(new StylePreset { Name = newName, Prompt = FromGrammar(grammar.Prompt) });
        return Select(config, newName);
    }

    public static void Edit(Configuration config, string prompt)
    {
        config.ReplyPrompt = prompt;
        if (Find(config, config.ActiveReplyPreset) is { } preset) preset.Prompt = prompt;
    }

    /// <summary>Copies the current prompt into a new style. Fails on an empty or taken name.</summary>
    public static bool SaveAs(Configuration config, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || Find(config, name) != null) return false;
        config.ReplyPresets.Add(new StylePreset { Name = name, Prompt = config.ReplyPrompt });
        config.ActiveReplyPreset = name;
        return true;
    }

    public static void Delete(Configuration config)
    {
        if (BuiltIn.ContainsKey(config.ActiveReplyPreset)) return;
        config.ReplyPresets.RemoveAll(p => p.Name == config.ActiveReplyPreset);
        Select(config, DefaultName);
    }

    private static StylePreset? Find(Configuration config, string name) =>
        config.ReplyPresets.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static StylePreset? FindGrammar(Configuration config, string name) =>
        config.Presets.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}
