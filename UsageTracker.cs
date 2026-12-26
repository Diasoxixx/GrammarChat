using System.Text.Json;

namespace GrammarChat;

public sealed class Usage
{
    public long Requests { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public double Cost { get; set; }

    public void Add(Usage other)
    {
        Requests += other.Requests;
        InputTokens += other.InputTokens;
        OutputTokens += other.OutputTokens;
        Cost += other.Cost;
    }
}

public sealed class UsageData
{
    public Usage Total { get; set; } = new();
    public Usage Today { get; set; } = new();
    public string Date { get; set; } = "";
}

/// <summary>Adds up the token counts (and the cost, which only OpenRouter reports) from each response.</summary>
public sealed class UsageTracker
{
    private readonly string path;
    private readonly object gate = new();
    private UsageData data = new();

    public Usage Session { get; } = new();
    public Usage Last { get; private set; } = new();
    public Usage Total => data.Total;
    public Usage Today => data.Date == Day() ? data.Today : new Usage();

    public UsageTracker(string path)
    {
        this.path = path;
        data = JsonFile.Read<UsageData>(path) ?? new UsageData();
        data.Total ??= new Usage();
        data.Today ??= new Usage();
    }

    public void Record(string responseJson)
    {
        Usage used;
        try
        {
            using var doc = JsonDocument.Parse(responseJson);
            if (!doc.RootElement.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object) return;
            used = new Usage
            {
                Requests = 1,
                InputTokens = (long)Number(usage, "prompt_tokens"),
                OutputTokens = (long)Number(usage, "completion_tokens"),
                Cost = Number(usage, "cost"),
            };
        }
        catch (JsonException) { return; }

        lock (gate)
        {
            if (data.Date != Day()) { data.Date = Day(); data.Today = new Usage(); }
            Last = used;
            Session.Add(used);
            data.Today.Add(used);
            data.Total.Add(used);
            Save();
        }
    }

    public void Reset()
    {
        lock (gate)
        {
            data = new UsageData();
            Last = new Usage();
            Session.Requests = Session.InputTokens = Session.OutputTokens = 0;
            Session.Cost = 0;
            Save();
        }
    }

    private void Save()
    {
        try
        {
            JsonFile.Save(path, JsonSerializer.Serialize(data));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Counting is not worth losing the answer over. It is saved with the next one.
        }
    }

    private static string Day() => DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static double Number(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : 0;
}
