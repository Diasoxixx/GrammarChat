using System.Text.RegularExpressions;

namespace GrammarChat;

/// <summary>An AI service that speaks the OpenAI chat format (most of them do).</summary>
/// <param name="Id">Saved in the settings.</param>
/// <param name="BaseUrl">Everything before "/chat/completions". Empty for Custom, which uses the address you type.</param>
/// <param name="NeedsKey">False for models running on your own PC.</param>
/// <param name="OpenRouter">OpenRouter takes a few extra options (thinking level, cost reporting) the others don't.</param>
/// <param name="ExampleModel">Filled in when you first pick the service. Check its model list for the current names.</param>
public sealed record Provider(
    string Id, string Name, string BaseUrl, bool NeedsKey, bool OpenRouter, string ExampleModel, string KeyPage, string Note);

public static class Providers
{
    public const string OpenRouterId = "openrouter";
    public const string CustomId = "custom";

    public static readonly Provider[] All =
    [
        new(OpenRouterId, "OpenRouter", "https://openrouter.ai/api/v1", true, true, AiOptions.DefaultModel,
            "openrouter.ai/keys", "One key for models from every company. Model IDs look like anthropic/claude-haiku-5.5."),
        new("openai", "OpenAI", "https://api.openai.com/v1", true, false, "gpt-5-mini",
            "platform.openai.com/api-keys", ""),
        new("anthropic", "Anthropic (Claude)", "https://api.anthropic.com/v1", true, false, "claude-haiku-5-5",
            "console.anthropic.com/settings/keys", "Uses Anthropic's OpenAI-compatible address."),
        new("google", "Google Gemini", "https://generativelanguage.googleapis.com/v1beta/openai", true, false, "gemini-2.5-flash",
            "aistudio.google.com/apikey", ""),
        new("deepseek", "DeepSeek", "https://api.deepseek.com/v1", true, false, "deepseek-chat",
            "platform.deepseek.com/api_keys", ""),
        new("groq", "Groq", "https://api.groq.com/openai/v1", true, false, "llama-3.3-70b-versatile",
            "console.groq.com/keys", "Very fast."),
        new("mistral", "Mistral", "https://api.mistral.ai/v1", true, false, "mistral-small-latest",
            "console.mistral.ai/api-keys", ""),
        new("xai", "xAI (Grok)", "https://api.x.ai/v1", true, false, "grok-4-fast",
            "console.x.ai", ""),
        new("koboldcpp", "KoboldCpp (on this PC)", "http://localhost:5001/v1", false, false, "koboldcpp",
            "", "Start KoboldCpp with a model loaded first. Free and private: nothing leaves your PC."),
        new("ollama", "Ollama (on this PC)", "http://localhost:11434/v1", false, false, "llama3.2",
            "", "Start Ollama first. The model ID is the name you pulled, like llama3.2."),
        new("lmstudio", "LM Studio (on this PC)", "http://localhost:1234/v1", false, false, "local-model",
            "", "Start LM Studio's local server with a model loaded first."),
        new(CustomId, "Custom (OpenAI-compatible)", "", true, false, "",
            "", "Any service with an OpenAI-compatible chat address. Type the address that ends in /v1. Leave the key empty if it needs none."),
    ];

    public static Provider Get(string id) => All.FirstOrDefault(p => p.Id == id) ?? All[0];

    /// <summary>The full address requests go to.</summary>
    public static string ChatUrl(Provider provider, string customUrl)
    {
        var baseUrl = provider.Id == CustomId ? customUrl.Trim() : provider.BaseUrl;
        baseUrl = baseUrl.TrimEnd('/');
        if (baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) return baseUrl;
        return baseUrl + "/chat/completions";
    }

    /// <summary>
    /// How to ask for no thinking, for models that otherwise think by themselves and use up the room for the answer.
    /// Null when nothing should be sent. A model that refuses it is asked again without (see <see cref="AdjustForError"/>).
    /// </summary>
    public static string? LeastThinking(string provider, string model)
    {
        model = model.Trim().ToLowerInvariant();
        if (provider == "google") return model.Contains("2.5-flash") ? "none" : null;
        if (provider != "openai") return null;
        // The first GPT-5 models can't stop thinking, only do very little of it. Later ones can.
        if (Regex.IsMatch(model, @"^gpt-5(-mini|-nano)?(-\d{4}.*)?$")) return "minimal";
        return Regex.IsMatch(model, @"^gpt-(5\.\d|6)") && !Regex.IsMatch(model, "pro|chat|codex") ? "none" : null;
    }

    /// <summary>
    /// Options that differ between services. When a service refuses one by name, the request is fixed and sent again:
    /// newer OpenAI models want max_completion_tokens, some models only allow their own temperature, and so on.
    /// Returns false when there was nothing to change.
    /// </summary>
    public static bool AdjustForError(Dictionary<string, object> settings, string error)
    {
        bool Mentions(string name) => error.Contains(name, StringComparison.OrdinalIgnoreCase);

        if (settings.ContainsKey("max_tokens") && Mentions("max_tokens"))
        {
            settings["max_completion_tokens"] = settings["max_tokens"];
            settings.Remove("max_tokens");
            return true;
        }

        foreach (var name in new[] { "reasoning_effort", "temperature", "top_p", "frequency_penalty", "presence_penalty" })
        {
            if (!settings.ContainsKey(name) || !Mentions(name)) continue;
            settings.Remove(name);
            return true;
        }

        return false;
    }

    /// <summary>A plain explanation for errors people commonly hit, or null.</summary>
    public static string? Explain(int status, string body, Provider provider)
    {
        if (body.Contains("unauthorized client", StringComparison.OrdinalIgnoreCase))
            return "This service only accepts its own approved apps (such as Claude Code), so it refuses Grammar Chat. Pick another service.";
        if (status == 401 || status == 403) return $"{provider.Name} refused the key. Check the API key in the Connection tab.";
        if (status == 404) return $"{provider.Name} doesn't know that model or address. Check the model ID (and the address, for Custom).";
        if (status == 402) return $"{provider.Name} says the account is out of credit.";
        return null;
    }
}
