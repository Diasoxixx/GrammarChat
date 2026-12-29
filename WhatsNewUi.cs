using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrammarChat;

/// <summary>
/// The What's new page: the latest features, each with its switch and a way to its page. The window opens on it once after
/// an update that brings something new. It never opens by itself.
/// </summary>
public sealed partial class Plugin
{
    private const string WhatsNewPage = "What's new";
    /// <summary>What you had seen when the plugin started, so the marks stay until the next start.</summary>
    private string newsSeen = "";

    /// <param name="newUser">Everything is new to someone who just installed it, so the page would only be in the way.</param>
    private void StartNews(bool newUser)
    {
        if (newUser) config.NewsSeen = WhatsNew.Newest;
        newsSeen = config.NewsSeen;
        if (WhatsNew.AnyNew(newsSeen)) settingsPage = WhatsNewPage;
    }

    private bool? NewsSwitch(string id) => id switch
    {
        "tone" => config.ToneCheck,
        "hello" => config.SayHello,
        "plans" => config.FindPlans,
        "mistakes" => config.TrackMistakes,
        "catchup" => config.CatchUp,
        "aetherlove" => config.ReadAetherLove,
        "wrong" => config.WrongChatWarning,
        _ => null,
    };

    private void SetNewsSwitch(string id, bool on)
    {
        switch (id)
        {
            case "tone": config.ToneCheck = on; break;
            case "hello": config.SayHello = on; quietReadAt = 0; break;
            case "plans": config.FindPlans = on; break;
            case "mistakes": config.TrackMistakes = on; break;
            case "catchup": config.CatchUp = on; break;
            case "aetherlove": config.ReadAetherLove = on; break;
            case "wrong": config.WrongChatWarning = on; break;
        }
    }

    private bool DrawWhatsNewPage()
    {
        var changed = false;
        if (WhatsNew.AnyNew(config.NewsSeen)) { config.NewsSeen = WhatsNew.Newest; changed = true; }
        Theme.Hint("The latest features. Turn them on or off here, or on their own pages.");
        if (WhatsNew.AnyNew(newsSeen)) Heading("New since your last update");
        var earlier = false;
        foreach (var item in WhatsNew.All)
        {
            if (!earlier && !WhatsNew.IsNew(item, newsSeen)) { earlier = true; Heading("Earlier"); }
            changed |= DrawNewsItem(item);
        }

        return changed;
    }

    private bool DrawNewsItem(NewsItem item)
    {
        var changed = false;
        Colored(Theme.Cyan, item.Title);
        ImGui.SameLine();
        Colored(Theme.Dim, item.Version);
        ImGui.TextWrapped(item.Text);
        if (item.At is { } at && Theme.Quiet($"Show me##news{item.Title}")) GoToSetting(at);
        if (item.Switch is { } id && NewsSwitch(id) is { } on)
        {
            ImGui.SameLine();
            if (ImGui.Checkbox($"On##news{item.Title}", ref on)) { SetNewsSwitch(id, on); changed = true; }
        }

        ImGui.Dummy(new Vector2(0f, 6f));
        return changed;
    }
}
