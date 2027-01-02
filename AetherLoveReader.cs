using System.Collections;
using System.Reflection;

namespace GrammarChat;

/// <summary>
/// Reads the chat that is open in AetherLove: its match chat and its Messenger app. AetherLove has no official way to ask for
/// this, so it looks at the messages AetherLove already shows you, inside the running game. It only reads: nothing in AetherLove
/// is changed or called to send, no keys are touched, and nothing is kept. An AetherLove update can break it; then it gives null, and
/// replies from a copied message still work. Call only while drawing, which is when AetherLove uses these too.
/// </summary>
public static class AetherLoveReader
{
    public const string PluginName = "AetherLovePlugin";
    private const string Window = "AetherLove##MainWindow";
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    public static bool IsWindow(string window) => window.StartsWith(Window, StringComparison.Ordinal);

    /// <param name="boxText">What the box you are typing in holds, to be sure it is that chat's message box and not a search box.</param>
    /// <param name="problem">Why it could not be read, for the log. Never holds any chat text.</param>
    public static OtherChat? Read(Assembly dalamud, string boxText, out string problem) => Look(dalamud, boxText, true, out problem, out _);

    /// <summary>Whether you are typing in a chat, and who it is with. The messages are not looked at, so its list is empty.</summary>
    /// <param name="broken">AetherLove is not what this was made for any more, so trying again soon won't help.</param>
    public static OtherChat? Peek(Assembly dalamud, string boxText, out string problem, out bool broken) => Look(dalamud, boxText, false, out problem, out broken);

    private static OtherChat? Look(Assembly dalamud, string boxText, bool messages, out string problem, out bool broken)
    {
        broken = false;
        try
        {
            if (FindPlugin(dalamud) is not { } plugin) { problem = "AetherLove is not loaded"; return null; }
            return ReadFrom(plugin, boxText, out problem, messages);
        }
        catch (Exception e)
        {
            // Whatever an update changed, it must not get in the way of drawing.
            broken = true;
            problem = $"{e.GetType().Name}: {e.Message}";
            return null;
        }
    }

    /// <summary>AetherLove's own object, from Dalamud's list of loaded plugins.</summary>
    private static object? FindPlugin(Assembly dalamud)
    {
        var manager = dalamud.GetType("Dalamud.Plugin.Internal.PluginManager", true)!;
        var service = dalamud.GetType("Dalamud.Service`1", true)!.MakeGenericType(manager);
        var running = service.GetMethod("Get", Any, [])!.Invoke(null, null)!;
        foreach (var entry in (IEnumerable)Get(running, "InstalledPlugins")!)
        {
            if ((string?)Get(entry, "InternalName") == PluginName && Get(entry, "IsLoaded") is true) return Get(entry, "instance");
        }

        return null;
    }

    /// <summary>The open chat of a running AetherLove.</summary>
    public static OtherChat? ReadFrom(object plugin, string boxText, out string problem, bool messages = true)
    {
        var services = (IServiceProvider)Get(Get(plugin, "_host")!, "Services")!;
        var shellType = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => a.GetName().Name == "AetherOS.Shell")
            .Select(a => a.GetType("AetherLove.Os.OsShell"))
            .LastOrDefault(t => t != null && services.GetService(t) != null);
        if (shellType == null) { problem = "AetherLove's phone was not found"; return null; }

        var app = Get(services.GetService(shellType)!, "ActiveSurfaceApp");
        var id = app == null ? "" : (string)Get(app, "Id")!;
        switch (id)
        {
            case "aetherlove" when Get(Get(app!, "_router")!, "Current")?.ToString() == "Chat":
                return MatchChat(Get(app!, "_chat")!, boxText, messages, out problem);
            case "messenger" when Get(app!, "_view")?.ToString() == "Chat":
                return MessengerChat(app!, boxText, messages, out problem);
            default:
                problem = $"no chat that can be read is open (app \"{id}\")";
                return null;
        }
    }

    private static OtherChat? MatchChat(object screen, string boxText, bool messages, out string problem)
    {
        if (!SameBox(screen, boxText, out problem)) return null;
        var name = Name((string)Get(screen, "_peerName")!);
        if (!messages) return new OtherChat(name, false, []);
        var lines = new List<OtherLine>();
        // AetherLove adds messages from other threads, so its own lock is needed. Never wait long for it while drawing.
        var gate = Get(screen, "_messagesLock")!;
        if (!Monitor.TryEnter(gate, 50)) { problem = "AetherLove was busy"; return null; }
        try
        {
            foreach (var message in (IEnumerable)Get(screen, "_messages")!)
            {
                if (Get(message, "IsDeleted") is true) continue;
                Add(lines, message, (string?)Get(message, "Text"), Get(message, "IsOwn") is true, name);
            }
        }
        finally
        {
            Monitor.Exit(gate);
        }

        return new OtherChat(name, false, lines);
    }

    private static OtherChat? MessengerChat(object app, string boxText, bool messages, out string problem)
    {
        if (!SameBox(app, boxText, out problem)) return null;
        var store = Get(app, "_store")!;
        var chatId = (Guid)Get(app, "_chatId")!;
        var me = (Guid)Get(store, "MyAccountId")!;
        var group = Get(app, "_chatKind")?.ToString() == "Group";
        if (Ask(store, group ? "Group" : "Contact", chatId) is not { } open) { problem = "the open chat was not found"; return null; }

        var title = Name((string)Get(open, group ? "Name" : "PeerName")!);
        if (!messages) return new OtherChat(title, group, []);
        var names = new Dictionary<Guid, string>();
        if (group)
        {
            foreach (var member in (IEnumerable)Get(open, "Members")!) names[(Guid)Get(member, "AccountId")!] = Name((string)Get(member, "Name")!);
        }

        // Only messages AetherLove has already opened to show you.
        var shown = (IDictionary)Get(app, "_plain")!;
        var lines = new List<OtherLine>();
        foreach (var message in (IEnumerable)Ask(store, "Conversation", chatId)!)
        {
            if (Get(message, "DeletedAtUtc") != null) continue;
            var sender = (Guid)Get(message, "SenderAccountId")!;
            Add(lines, message, shown[Get(message, "Id")!] as string, sender == me, group ? names.GetValueOrDefault(sender, "Someone") : title);
        }

        return new OtherChat(title, group, lines);
    }

    private static void Add(List<OtherLine> lines, object message, string? text, bool mine, string speaker)
    {
        text = OtherReply.Clean(text ?? "");
        if (Get(message, "Image") != null) text = text.Length == 0 ? "(sent a picture)" : $"(sent a picture) {text}";
        else if (Get(message, "Gif") != null) text = text.Length == 0 ? "(sent a GIF)" : $"(sent a GIF) {text}";
        if (text.Length > 0) lines.Add(new OtherLine(speaker, mine, text));
    }

    /// <summary>True when the box you are typing in is this chat's message box.</summary>
    private static bool SameBox(object screen, string boxText, out string problem)
    {
        var same = BoxText.Squash((string)Get(screen, "_inputText")!) == BoxText.Squash(boxText);
        problem = same ? "" : "the box is not the chat's message box";
        return same;
    }

    private static string Name(string name) => OtherReply.Clean(name) is { Length: > 0 } clean ? clean : "Them";

    /// <summary>A field or property by name, also a private one. Throws when there is none, which means AetherLove changed.</summary>
    private static object? Get(object from, string name)
    {
        for (var type = from.GetType(); type != null; type = type.BaseType)
        {
            if (type.GetProperty(name, Any | BindingFlags.DeclaredOnly) is { } property) return property.GetValue(from);
            if (type.GetField(name, Any | BindingFlags.DeclaredOnly) is { } field) return field.GetValue(from);
        }

        throw new MissingMemberException(from.GetType().Name, name);
    }

    /// <summary>Looks something up in AetherLove's store by its id.</summary>
    private static object? Ask(object store, string what, Guid id) =>
        (store.GetType().GetMethod(what, Any, [typeof(Guid)]) ?? throw new MissingMemberException(store.GetType().Name, what)).Invoke(store, [id]);
}
