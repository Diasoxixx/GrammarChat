using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace GrammarChat;

/// <summary>What a backup file holds.</summary>
public sealed record BackupContents(Configuration Settings, Dictionary<string, FriendEntry> Friends, ReminderList.Saved Reminders, MistakeData Mistakes);

/// <summary>
/// Turns the settings, notes, reminders and what was learned into one file, and back. API keys never go in.
/// Pure logic with no game code.
/// </summary>
public static class Backup
{
    private const string Kind = "Grammar Chat backup";

    // Filled in place, so the dictionaries keep ignoring capitals and a setting the file doesn't have keeps its default.
    private static readonly JsonSerializerOptions Fill = new() { PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate };
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    public static string Make(Configuration config, Dictionary<string, FriendEntry> friends, ReminderList.Saved reminders, MistakeData mistakes, DateTime now)
    {
        var settings = JsonSerializer.SerializeToNode(config)!.AsObject();
        settings[nameof(Configuration.ApiKey)] = "";
        settings[nameof(Configuration.VoiceApiKey)] = "";
        foreach (var (_, slot) in settings[nameof(Configuration.ProviderSlots)]!.AsObject()) slot![nameof(Configuration.ApiKey)] = "";
        // An address can have a key in it too ("https://name:password@..." or "...?key=...").
        foreach (var name in new[] { nameof(Configuration.CustomUrl), nameof(Configuration.VoiceUrl), nameof(Configuration.Server) })
        {
            if (((string?)settings[name] ?? "").AsSpan().ContainsAny('?', '@')) settings.Remove(name);
        }

        return new JsonObject
        {
            ["Kind"] = Kind,
            ["Made"] = ChatHistory.Stamp(now),
            ["Settings"] = settings,
            ["Friends"] = JsonSerializer.SerializeToNode(friends),
            ["Reminders"] = JsonSerializer.SerializeToNode(reminders),
            ["Mistakes"] = JsonSerializer.SerializeToNode(mistakes),
        }.ToJsonString(Pretty);
    }

    /// <summary>Reads a whole backup before anything is changed. Null when it isn't one, or is damaged.</summary>
    public static BackupContents? Read(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject file || (string?)file["Kind"] != Kind) return null;
            DropNulls(file);
            if (file["Settings"].Deserialize<Configuration>(Fill) is not { } settings) return null;
            return new BackupContents(settings,
                new Dictionary<string, FriendEntry>(file["Friends"].Deserialize<Dictionary<string, FriendEntry>>() ?? [], StringComparer.OrdinalIgnoreCase),
                file["Reminders"].Deserialize<ReminderList.Saved>() ?? new ReminderList.Saved(),
                file["Mistakes"].Deserialize<MistakeData>() ?? new MistakeData());
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or FormatException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>An empty value in an edited file would replace a default that must be there.</summary>
    private static void DropNulls(JsonNode? node)
    {
        if (node is JsonObject map)
        {
            foreach (var name in map.Where(p => p.Value == null).Select(p => p.Key).ToList()) map.Remove(name);
            foreach (var (_, value) in map) DropNulls(value);
        }
        else if (node is JsonArray list)
        {
            for (var i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] == null) list.RemoveAt(i);
                else DropNulls(list[i]);
            }
        }
    }

    /// <summary>
    /// Puts the settings of a backup into the ones in use. Your API keys stay, and each one only ever goes to the service it was
    /// saved for: if the backup has another address for your own server while you have a key for it, your address stays too.
    /// </summary>
    public static void Apply(Configuration from, Configuration to)
    {
        to.ProviderSlots[to.Provider] = new Configuration.ProviderSlot { ApiKey = to.ApiKey, Model = to.Model, ReplyModel = to.Reply.Model };
        var slots = to.ProviderSlots;
        var customUrl = to.CustomUrl;
        var (voiceKey, voiceService, voiceUrl, voiceModel) = (to.VoiceApiKey, to.VoiceService, to.VoiceUrl, to.VoiceModel);
        var seen = to.NewsSeen;

        foreach (var setting in typeof(Configuration).GetProperties().Where(p => p is { CanRead: true, CanWrite: true })) setting.SetValue(to, setting.GetValue(from));

        to.NewsSeen = seen;
        foreach (var (id, old) in slots)
        {
            if (!to.ProviderSlots.TryGetValue(id, out var slot)) to.ProviderSlots[id] = old;
            else slot.ApiKey = old.ApiKey;
        }

        to.ApiKey = slots.GetValueOrDefault(to.Provider)?.ApiKey ?? "";
        if (slots.GetValueOrDefault(Providers.CustomId)?.ApiKey is { Length: > 0 }) to.CustomUrl = customUrl;

        if (voiceKey.Length > 0) (to.VoiceService, to.VoiceUrl, to.VoiceModel) = (voiceService, voiceUrl, voiceModel);
        to.VoiceApiKey = voiceKey;
    }
}
