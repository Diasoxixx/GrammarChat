using System.Text;
using System.Text.Json;

namespace GrammarChat;

/// <summary>Reads and writes the plugin's own small files so that a crash, or something else using the file, never empties one.</summary>
public static class JsonFile
{
    private static readonly object Gate = new();

    /// <summary>What the file holds. Null when there is none, or when it is damaged: that one is kept next to it as ".broken".</summary>
    public static T? Read<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<T>(Patiently(() => File.ReadAllText(path)));
        }
        catch (JsonException)
        {
            try { File.Move(path, path + ".broken", true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        return null;
    }

    /// <summary>Writes the text next to the file and swaps it in, so there is always a whole file. Throws when it can't be saved.</summary>
    public static void Save(string path, string json)
    {
        // One at a time: two saves at once would write the same temporary file.
        lock (Gate)
        {
            if (Path.GetDirectoryName(path) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
            var temp = $"{path}.{Environment.ProcessId}.tmp"; // Another game client may be saving too.
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write))
            {
                stream.Write(Encoding.UTF8.GetBytes(json));
                stream.Flush(true); // Really on the disk before the old file goes.
            }

            Patiently(() => { File.Move(temp, path, true); return true; });
        }
    }

    /// <summary>Another program (a virus scanner, a second game client) may hold the file for a moment.</summary>
    public static T Patiently<T>(Func<T> work)
    {
        for (var tries = 0; ; tries++)
        {
            try { return work(); }
            catch (Exception e) when (tries < 5 && e is (IOException or UnauthorizedAccessException) and not (FileNotFoundException or DirectoryNotFoundException))
            {
                Thread.Sleep(20 << tries);
            }
        }
    }
}
