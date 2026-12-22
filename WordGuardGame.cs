using Lumina.Excel.Sheets;

namespace GrammarChat;

/// <summary>Feeds the word guard: the game's own names, the people you chat with, and your own words.</summary>
public sealed partial class Plugin
{
    private volatile bool guardLoading;
    private volatile string[]? gameNames;
    private volatile HashSet<string>? commonWords;
    private string guardSignature = "";
    private long guardCheckedAt;
    private long guardBuiltAt;
    /// <summary>You and your party right now, also used to help voice typing spell names.</summary>
    private volatile List<string> guardPeople = [];

    /// <summary>Every couple of seconds on the game thread: rebuilds the guard when its words changed, and every few minutes for new contacts.</summary>
    private void GuardStep()
    {
        var now = Environment.TickCount64;
        if (now - guardCheckedAt < 2000) return;
        guardCheckedAt = now;

        var people = new List<string>();
        if (ClientState.IsLoggedIn)
        {
            try
            {
                if (PlayerState.CharacterName is { Length: > 0 } me) people.Add(me);
                for (var i = 0; i < PartyList.Length; i++)
                {
                    if (PartyList[i]?.Name.TextValue is { Length: > 0 } name) people.Add(name);
                }
            }
            catch (Exception e)
            {
                Log.Debug(e, "Could not read the party for the word guard");
            }
        }

        guardPeople = people;
        if (!config.ProtectGameWords) return;
        var signature = $"{config.ProtectGameData}|{config.ProtectContacts}|{config.IgnoredWords}|{string.Join(",", people)}";
        if (guardLoading || (signature == guardSignature && now - guardBuiltAt < 300_000)) return;
        guardSignature = signature;
        RebuildGuard(people);
    }

    private void RebuildGuard(List<string> people)
    {
        guardLoading = true;
        var myWords = config.IgnoredWords.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        var useGame = config.ProtectGameData;
        var useContacts = config.ProtectContacts;
        _ = Task.Run(() =>
        {
            try
            {
                commonWords ??= LoadCommonWords();
                var common = commonWords;
                var contacts = useContacts ? ContactNames().Concat(people).ToList() : [];

                // Without the game's names first, so slang, your words and people work straight away.
                WordGuard.Current = new WordGuard(myWords, contacts, common.Contains);
                if (!useGame) return;
                gameNames ??= LoadGameNames();
                WordGuard.Current = new WordGuard(myWords, gameNames.Concat(contacts), common.Contains);
            }
            catch (Exception e)
            {
                Log.Warning(e, "Could not load the words to protect");
            }
            finally
            {
                guardBuiltAt = Environment.TickCount64;
                guardLoading = false;
            }
        });
    }

    /// <summary>First and last names of everyone in your chat logs, with the full name too.</summary>
    private IEnumerable<string> ContactNames()
    {
        foreach (var key in history.Players())
        {
            if (ChatChannel.ByKey(key) != null) continue;
            var name = key.Split('@')[0].Trim();
            if (name.Length == 0) continue;
            yield return name;
            foreach (var part in name.Split(' ', StringSplitOptions.RemoveEmptyEntries)) yield return part;
        }
    }

    /// <summary>Everyday English words (from the word list built into the plugin), so names like "Rose" only count with a capital.</summary>
    private static HashSet<string> LoadCommonWords()
    {
        var common = new HashSet<string>(StringComparer.Ordinal);
        using var stream = typeof(Plugin).Assembly.GetManifestResourceStream("words.txt");
        if (stream == null) return common;
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            var space = line.IndexOf(' ');
            if (space > 0 && long.TryParse(line.AsSpan(space + 1), out var count) && count >= 3_000_000) common.Add(line[..space]);
        }

        return common;
    }

    /// <summary>Names from the game's own data: places, duties, jobs, peoples, mounts, minions, items, NPCs and enemies.</summary>
    private static string[] LoadGameNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void From<T>(Func<T, IEnumerable<string>> pick) where T : struct, Lumina.Excel.IExcelRow<T>
        {
            try
            {
                foreach (var row in DataManager.GetExcelSheet<T>())
                {
                    foreach (var name in pick(row))
                    {
                        if (name.Length is >= 3 and <= 60) names.Add(name);
                    }
                }
            }
            catch (Exception e)
            {
                Log.Debug(e, $"Could not read {typeof(T).Name} names");
            }
        }

        From<PlaceName>(r => [r.Name.ExtractText()]);
        From<ContentFinderCondition>(r => [r.Name.ExtractText()]);
        From<ClassJob>(r => [r.Name.ExtractText(), r.Abbreviation.ExtractText()]);
        From<Race>(r => [r.Masculine.ExtractText(), r.Feminine.ExtractText()]);
        From<Tribe>(r => [r.Masculine.ExtractText(), r.Feminine.ExtractText()]);
        From<Mount>(r => [r.Singular.ExtractText()]);
        From<Companion>(r => [r.Singular.ExtractText()]);
        From<Item>(r => [r.Name.ExtractText()]);
        From<ENpcResident>(r => [r.Singular.ExtractText()]);
        From<BNpcName>(r => [r.Singular.ExtractText()]);
        return names.ToArray();
    }
}
