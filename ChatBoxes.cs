namespace GrammarChat;

/// <summary>A text box in another plugin that you marked as a chat.</summary>
public sealed class ChatBox
{
    /// <summary>The window's name, without the part that changes (see <see cref="ChatBoxes.WindowKey"/>).</summary>
    public string Window { get; set; } = "";
    /// <summary>The number ImGui gives the box. It comes from the box's name, so it stays the same after a restart.</summary>
    public uint Id { get; set; }
    /// <summary>How much text it holds. Some plugins number the box differently in each conversation; this still matches then.</summary>
    public int Room { get; set; }
    public bool Lines { get; set; }
}

/// <summary>Knows the chat boxes you marked. Pure logic with no game code.</summary>
public static class ChatBoxes
{
    private const int Most = 50;

    /// <summary>ImGui tells windows apart by what follows "###", so a title that counts unread messages stays the same window.</summary>
    public static string WindowKey(string window)
    {
        var cut = window.IndexOf("###", StringComparison.Ordinal);
        return cut >= 0 ? window[cut..] : window;
    }

    /// <summary>The same box, or one in the same window that takes several lines and holds just as much: another conversation's box.</summary>
    public static ChatBox? Find(IEnumerable<ChatBox> marked, ChatBox box) =>
        marked.FirstOrDefault(m => m.Window == box.Window && (m.Id == box.Id || (m.Lines && box.Lines && m.Room == box.Room)));

    public static void Mark(List<ChatBox> marked, ChatBox box, bool chat)
    {
        while (Find(marked, box) is { } known) marked.Remove(known);
        if (!chat) return;
        marked.Add(box);
        if (marked.Count > Most) marked.RemoveAt(0);
    }
}
