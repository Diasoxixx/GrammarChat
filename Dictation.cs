using System.Net.Http.Headers;
using System.Text.Json;

namespace GrammarChat;

/// <summary>A speech-to-text service that takes OpenAI-style requests (an /audio/transcriptions address).</summary>
public sealed record SpeechService(string Id, string Name, string BaseUrl, string Model, string KeyPage, string Note);

/// <summary>Turns recorded speech into text through a speech-to-text service. Nothing is sent to chat.</summary>
public static class Dictation
{
    public const string CustomId = "custom";

    public static readonly SpeechService[] All =
    [
        new("groq", "Groq (free tier, very fast)", "https://api.groq.com/openai/v1", "whisper-large-v3-turbo", "console.groq.com/keys",
            "Free plan: about 2,000 clips a day."),
        new("openai", "OpenAI", "https://api.openai.com/v1", "gpt-4o-mini-transcribe", "platform.openai.com/api-keys",
            "Paid per minute of speech."),
        new(CustomId, "Custom (your own Whisper server)", "", "whisper-1", "",
            "Any address that takes OpenAI-style speech-to-text, such as LocalAI or another Whisper server on your PC. Type the address that ends in /v1."),
    ];

    public static SpeechService Get(string id) => All.FirstOrDefault(s => s.Id == id) ?? All[0];

    public static string Url(SpeechService service, string customUrl)
    {
        var baseUrl = (service.Id == CustomId ? customUrl.Trim() : service.BaseUrl).TrimEnd('/');
        return baseUrl.EndsWith("/audio/transcriptions", StringComparison.OrdinalIgnoreCase) ? baseUrl : baseUrl + "/audio/transcriptions";
    }

    /// <summary>
    /// The key to use: the one typed for voice typing, or else the key saved for the same service in the Connection tab.
    /// </summary>
    public static string Key(Configuration config)
    {
        if (config.VoiceApiKey.Trim().Length > 0) return config.VoiceApiKey.Trim();
        // "Custom" can be two different servers. A key only goes to the one it was saved for.
        if (config.VoiceService == CustomId && !SameServer(config.VoiceUrl, config.CustomUrl)) return "";
        if (config.Provider == config.VoiceService) return config.ApiKey;
        return config.ProviderSlots.TryGetValue(config.VoiceService, out var slot) ? slot.ApiKey : "";
    }

    private static bool SameServer(string one, string other) =>
        Uri.TryCreate(one.Trim(), UriKind.Absolute, out var a) && Uri.TryCreate(other.Trim(), UriKind.Absolute, out var b)
        && a.Scheme == b.Scheme && a.Host.Equals(b.Host, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Words that help the service spell game names right. Speech-to-text reads this as earlier text, so it is kept short.
    /// </summary>
    public static string Hint(IEnumerable<string> names)
    {
        var words = new List<string> { "Final Fantasy XIV chat", "Eorzea", "Limsa Lominsa", "Ul'dah", "Gridania", "Ishgard", "aetheryte", "gil", "glamour", "MSQ", "o7" };
        words.AddRange(names.Where(n => n.Length is > 1 and < 30).Distinct(StringComparer.OrdinalIgnoreCase).Take(30));
        return string.Join(", ", words.Distinct(StringComparer.OrdinalIgnoreCase)) + ".";
    }

    public static async Task<string> TranscribeAsync(HttpClient http, Configuration config, byte[] wav, string hint, CancellationToken token)
    {
        var service = Get(config.VoiceService);
        if (service.Id == CustomId && config.VoiceUrl.Trim().Length == 0)
            throw new InvalidOperationException("Type your speech-to-text address in the Smart tab.");
        var key = Key(config);
        if (service.Id != CustomId && key.Length == 0)
            throw new InvalidOperationException($"Add your {service.Name.Split(' ')[0]} key for voice typing in the Smart tab.");

        var url = Url(service, config.VoiceUrl);
        var model = config.VoiceModel.Trim().Length > 0 ? config.VoiceModel.Trim() : service.Model;
        var json = await Net.WithTimeoutAsync(config, "Speech to text", token, async cancel =>
        {
            using var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(wav);
            file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            form.Add(file, "file", "voice.wav");
            form.Add(new StringContent(model), "model");
            form.Add(new StringContent("json"), "response_format");
            if (config.VoiceLanguage.Trim().Length > 0) form.Add(new StringContent(config.VoiceLanguage.Trim()), "language");
            if (hint.Length > 0) form.Add(new StringContent(hint), "prompt");

            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = form };
            if (key.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            using var response = await http.SendAsync(request, cancel).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            if (status is 429 or 502 or 503 or 504) throw new TransientException($"{service.Name} is busy ({status}).");
            if (status is 401 or 403) throw new HttpRequestException($"{service.Name} refused the key.");
            if (status is < 200 or > 299) throw new HttpRequestException($"{service.Name} returned {status}: {body[..Math.Min(body.Length, 200)]}");
            return body;
        }).ConfigureAwait(false);

        return TextOf(json);
    }

    /// <summary>The text from the service's answer, on one line. Some services answer with plain text instead of JSON.</summary>
    public static string TextOf(string body)
    {
        var text = body.Trim();
        if (text.StartsWith('{'))
        {
            using var doc = JsonDocument.Parse(text);
            text = doc.RootElement.TryGetProperty("text", out var value) ? value.GetString() ?? "" : "";
        }

        return string.Join(' ', text.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim())).Trim();
    }

    /// <summary>What the speech-to-text models often "hear" in silence. Thrown away instead of typed.</summary>
    /// <param name="peak">The loudest moment, 0 to 1. "Thank you" said out loud is louder than the silence they hear it in.</param>
    public static bool IsNoise(string text, float peak)
    {
        var plain = new string(text.Where(c => char.IsLetterOrDigit(c) || c == ' ').ToArray()).Trim().ToLowerInvariant();
        return plain.Length == 0 || plain is "thanks for watching" or "thank you for watching"
               || (peak < 0.12f && plain is "thank you" or "you" or "bye");
    }

    /// <summary>Adds spoken text after what is already there, with one space between.</summary>
    public static string JoinAfter(string existing, string spoken) =>
        existing.Length == 0 || existing.EndsWith(' ') ? spoken : " " + spoken;
}
