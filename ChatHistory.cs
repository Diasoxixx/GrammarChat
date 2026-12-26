using System.Text;

namespace GrammarChat;

public sealed record LogEntry(string Time, string Speaker, bool Mine, string Text);

/// <summary>What a log holds, for the history browser. Times are the log's own text, plus the parsed moments for sorting.</summary>
public sealed record LogSummary(
    string Player, string FirstTime, string LastTime, DateTime First, DateTime Last,
    int Messages, int Mine, int Days, long Bytes);

/// <summary>A message found by a search of every log.</summary>
public sealed record SearchHit(string Player, LogEntry Entry);

/// <summary>One plain text log per player. Each line is: time, speaker name (or Me), message, separated by tabs.</summary>
public sealed class ChatHistory(string directory) : IDisposable
{
    private readonly object gate = new();
    private readonly System.Collections.Concurrent.BlockingCollection<(string Path, string Line)> queue = new();
    private Task? writer;
    private int pending;

    /// <summary>Called on the writer thread when a line could not be saved.</summary>
    public Action<Exception>? WriteFailed { get; set; }
    private readonly Dictionary<string, List<string>> cache = new(StringComparer.OrdinalIgnoreCase);

    public string Folder => directory;

    public const string Me = "Me";

    /// <summary>
    /// A moment as the logs write it. Always the same form, whatever calendar and separators the PC uses, because
    /// sorting, searching by day and "last talked" all read it back.
    /// </summary>
    public static string Stamp(DateTime time) => time.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

    public void Add(string player, string speaker, string text)
    {
        var line = $"{Stamp(DateTime.Now)}\t{Clean(speaker)}\t{Clean(text)}";
        string path;
        lock (gate)
        {
            // The log is read before this line joins it, so nothing is counted twice.
            var lines = Load(player);
            lines.Add(line);
            path = PathFor(player);
            writer ??= Task.Factory.StartNew(WriteLoop, TaskCreationOptions.LongRunning);
        }

        // Saved by a background thread, so a slow disk never stalls the game.
        Interlocked.Increment(ref pending);
        queue.Add((path, line));
    }

    private void WriteLoop()
    {
        foreach (var (path, line) in queue.GetConsumingEnumerable())
        {
            try
            {
                Directory.CreateDirectory(directory);
                // Another program, or a second game client, may be writing to it. The line waits instead of getting lost.
                JsonFile.Patiently(() => { File.AppendAllText(path, line + "\n", Encoding.UTF8); return true; });
            }
            catch (Exception e)
            {
                WriteFailed?.Invoke(e);
            }
            finally
            {
                Interlocked.Decrement(ref pending);
            }
        }
    }

    /// <summary>Waits (briefly) until every queued line is on disk.</summary>
    public void Flush(int milliseconds = 2000)
    {
        var until = Environment.TickCount64 + milliseconds;
        while (Volatile.Read(ref pending) > 0 && Environment.TickCount64 < until) Thread.Sleep(5);
    }

    public void Dispose()
    {
        queue.CompleteAdding();
        writer?.Wait(2000);
    }

    public string[] Lines(string player)
    {
        lock (gate) return Load(player).ToArray();
    }

    /// <summary>The newest lines of a log, oldest first. Cheap, so it can be asked every frame.</summary>
    public string[] LastLines(string player, int count)
    {
        lock (gate)
        {
            var lines = Load(player);
            return lines.GetRange(Math.Max(0, lines.Count - count), Math.Min(count, lines.Count)).ToArray();
        }
    }

    /// <summary>How many lines a log has. Cheap, so it can be asked every frame.</summary>
    public int Count(string player)
    {
        lock (gate) return Load(player).Count;
    }

    /// <summary>
    /// Reads a whole log once to find when you first and last talked, and how much. Does not keep it in memory,
    /// so a long list of people stays light. Null if the log is empty or cannot be read.
    /// </summary>
    public LogSummary? Summarize(string player)
    {
        try
        {
            Flush(500); // Include lines still waiting to be saved.
            var path = PathFor(player);
            if (!File.Exists(path)) return null;
            // ReadWrite sharing, so a message being logged right now does not get in the way.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            string? firstTime = null, lastTime = null;
            var (count, mine) = (0, 0);
            var days = new HashSet<string>();
            while (reader.ReadLine() is { } line)
            {
                var firstTab = line.IndexOf('\t');
                var secondTab = firstTab < 0 ? -1 : line.IndexOf('\t', firstTab + 1);
                if (secondTab < 0) continue;
                var time = line[..firstTab];
                firstTime ??= time;
                lastTime = time;
                count++;
                if (line.AsSpan(firstTab + 1, secondTab - firstTab - 1).SequenceEqual(Me)) mine++;
                days.Add(time.Length >= 10 ? time[..10] : time);
            }

            if (firstTime == null || lastTime == null) return null;
            var first = ParseTime(firstTime);
            var last = ParseTime(lastTime);
            return new LogSummary(player, firstTime, lastTime, first, last, count, mine, days.Count, stream.Length);
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Looks through every log for a word or phrase, optionally for one person and between two days (yyyy-MM-dd, either can be empty).
    /// Reads the files one line at a time, so it is meant for a background thread. Newest messages come first.
    /// </summary>
    public List<SearchHit> Search(string word, Func<string, bool> person, string fromDay, string toDay, int limit, out bool cutOff, CancellationToken cancel = default)
    {
        cutOff = false;
        var hits = new List<SearchHit>();
        Flush(500);
        word = word.Trim();
        foreach (var player in Players())
        {
            if (cancel.IsCancellationRequested) break;
            if (!person(player)) continue;
            string[] lines;
            try
            {
                var path = PathFor(player);
                if (!File.Exists(path)) continue;
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                var read = new List<string>();
                while (reader.ReadLine() is { } line) read.Add(line);
                lines = read.ToArray();
            }
            catch (IOException)
            {
                continue;
            }

            foreach (var line in lines)
            {
                if (Parse(line, player) is not { } entry) continue;
                if (!InDays(entry.Time, fromDay, toDay)) continue;
                if (word.Length > 0
                    && !entry.Text.Contains(word, StringComparison.OrdinalIgnoreCase)
                    && !entry.Speaker.Contains(word, StringComparison.OrdinalIgnoreCase)) continue;
                hits.Add(new SearchHit(player, entry));
            }
        }

        // Times are "yyyy-MM-dd HH:mm:ss", so comparing the text sorts by time.
        hits.Sort((a, b) => string.CompareOrdinal(b.Entry.Time, a.Entry.Time));
        if (hits.Count > limit)
        {
            cutOff = true;
            hits.RemoveRange(limit, hits.Count - limit);
        }

        return hits;
    }

    private string[] ReadLogLines(string player)
    {
        var path = PathFor(player);
        if (!File.Exists(path)) return [];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var read = new List<string>();
        while (reader.ReadLine() is { } line) read.Add(line);
        return read.ToArray();
    }

    /// <summary>The newest lines of a log, oldest first, reading only the end of the file: a log of many years stays quick.</summary>
    private List<string> ReadLogEnd(string player, int count)
    {
        var path = PathFor(player);
        if (!File.Exists(path)) return [];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        for (var size = 64L * 1024; ; size *= 4)
        {
            var start = Math.Max(0, stream.Length - size);
            stream.Position = start;
            // The first line is most likely cut in half, maybe in the middle of a letter.
            if (start > 0)
            {
                int next;
                while ((next = stream.ReadByte()) >= 0 && next != '\n') { }
            }

            var lines = new List<string>();
            using (var reader = new StreamReader(stream, Encoding.UTF8, true, 4096, leaveOpen: true))
            {
                while (reader.ReadLine() is { } line) lines.Add(line);
            }

            if (start > 0 && lines.Count < count) continue;
            return lines.GetRange(Math.Max(0, lines.Count - count), Math.Min(count, lines.Count));
        }
    }

    /// <summary>Every message of the logs the filter accepts, oldest first. For a background thread.</summary>
    public List<(string Player, LogEntry Entry)> AllEntries(Func<string, bool> person, CancellationToken cancel = default)
    {
        Flush(500);
        var all = new List<(string Player, LogEntry Entry)>();
        foreach (var player in Players())
        {
            if (cancel.IsCancellationRequested) break;
            if (!person(player)) continue;
            try
            {
                foreach (var line in ReadLogLines(player))
                {
                    if (Parse(line, player) is { } entry) all.Add((player, entry));
                }
            }
            catch (IOException)
            {
                // A log that is busy is skipped this time.
            }
        }

        // Times are "yyyy-MM-dd HH:mm:ss", so comparing the text sorts by time. The sort is stable.
        return all.OrderBy(a => a.Entry.Time, StringComparer.Ordinal).ToList();
    }

    /// <summary>The newest lines of every tell log written to since then, oldest first. For a background thread.</summary>
    public List<(string Player, IReadOnlyList<LogEntry> Lines)> Ends(DateTime since, int count)
    {
        Flush(500);
        var ends = new List<(string Player, IReadOnlyList<LogEntry> Lines)>();
        if (!Directory.Exists(directory)) return ends;
        foreach (var file in new DirectoryInfo(directory).GetFiles("*.log"))
        {
            var player = Path.GetFileNameWithoutExtension(file.Name);
            if (!player.Contains('@') || file.LastWriteTime < since) continue;
            try
            {
                ends.Add((player, ReadLogEnd(player, count).Select(l => Parse(l, player)).OfType<LogEntry>().ToList()));
            }
            catch (IOException)
            {
                // Skipped this time.
            }
        }

        return ends;
    }

    /// <summary>What you wrote yourself, oldest first: up to perLog from each log and total in all.</summary>
    public List<string> MyLines(int perLog, int total)
    {
        Flush(500);
        var mine = new List<(string Time, string Text)>();
        foreach (var player in Players())
        {
            try
            {
                var own = ReadLogLines(player).Select(l => Parse(l, player)).OfType<LogEntry>().Where(e => e.Mine).TakeLast(perLog);
                mine.AddRange(own.Select(e => (e.Time, e.Text)));
            }
            catch (IOException)
            {
                // Skipped this time.
            }
        }

        return mine.OrderBy(m => m.Time, StringComparer.Ordinal).TakeLast(total).Select(m => m.Text).ToList();
    }

    /// <summary>True when the time's day is between the two days. An empty day means no limit on that side.</summary>
    public static bool InDays(string time, string fromDay, string toDay)
    {
        var day = time.Length >= 10 ? time[..10] : time;
        if (fromDay.Length > 0 && string.CompareOrdinal(day, fromDay) < 0) return false;
        return toDay.Length == 0 || string.CompareOrdinal(day, toDay) <= 0;
    }

    /// <summary>Accepts "2026-12-20" or "2026-12-2" style text, and returns it as yyyy-MM-dd. Empty text stays empty. Null if it is not a date.</summary>
    public static string? NormalizeDay(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return "";
        return DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day)
            ? day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
            : null;
    }

    private static DateTime ParseTime(string time) =>
        DateTime.TryParse(time, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsed)
            ? parsed
            : DateTime.MinValue;

    private static string Clean(string value) =>
        new string(value.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();

    /// <summary>Reads one log line, including ones saved as "Them" by older versions.</summary>
    public static LogEntry? Parse(string line, string player)
    {
        var parts = line.Split('\t', 3);
        if (parts.Length != 3) return null;
        var (time, speaker, text) = (parts[0], parts[1], parts[2]);
        if (speaker == "Them")
        {
            speaker = player.Split('@')[0];
            // Older party logs kept the speaker's name at the start of the message.
            var colon = text.IndexOf(": ", StringComparison.Ordinal);
            if (!player.Contains('@') && colon > 0) (speaker, text) = (text[..colon], text[(colon + 2)..]);
        }

        return new LogEntry(time, speaker, speaker == Me, text);
    }

    /// <summary>The last few messages as "Name: ..." and "Me: ..." lines, oldest first.</summary>
    public string Transcript(string player, int count) =>
        string.Join('\n', LastLines(player, count).Select(line => Parse(line, player)).OfType<LogEntry>()
            .Select(e => $"{e.Speaker}: {e.Text}"));

    /// <summary>Players with a log, most recently active first.</summary>
    public string[] Players()
    {
        lock (gate)
        {
            if (!Directory.Exists(directory)) return [];
            return new DirectoryInfo(directory).GetFiles("*.log").OrderByDescending(f => f.LastWriteTimeUtc)
                .Select(f => Path.GetFileNameWithoutExtension(f.Name)).ToArray();
        }
    }

    private string[] recentPlayers = [];
    private long recentPlayersAt = long.MinValue;

    /// <summary>The same list, read from the disk at most every two seconds. For windows that ask on every frame.</summary>
    public string[] RecentPlayers()
    {
        lock (gate)
        {
            var now = Environment.TickCount64;
            if (recentPlayersAt != long.MinValue && now - recentPlayersAt < 2000) return recentPlayers;
            recentPlayersAt = now;
            return recentPlayers = Players();
        }
    }

    public void Delete(string player)
    {
        Flush();
        lock (gate)
        {
            recentPlayersAt = long.MinValue;
            cache.Remove(player);
            File.Delete(PathFor(player));
        }
    }

    private string PathFor(string player) =>
        Path.Combine(directory, string.Concat(player.Split(Path.GetInvalidFileNameChars())) + ".log");

    private List<string> Load(string player)
    {
        if (cache.TryGetValue(player, out var lines)) return lines;
        lines = ReadLogLines(player).ToList(); // Shared, so another program with the log open does not get in the way.
        return cache[player] = lines;
    }
}
