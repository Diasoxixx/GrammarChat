using System.Numerics;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace GrammarChat;

/// <summary>Reads and writes the native chat input. Call only on the framework thread.</summary>
public sealed unsafe class ChatBar(IGameGui gameGui)
{
    private AddonChatLog* Addon => (AddonChatLog*)gameGui.GetAddonByName("ChatLog").Address;

    /// <summary>Null if unavailable or if the text holds auto-translate or item-link data.</summary>
    public string? Read()
    {
        var addon = Addon;
        if (addon == null || addon->TextInput == null) return null;
        var raw = addon->TextInput->RawString;
        var text = raw.ToString();
        foreach (var c in text)
        {
            if (c < ' ') return null;
        }

        return text;
    }

    /// <summary>The chat text while you are typing in it with the cursor at the end, otherwise null.</summary>
    public string? ReadTyping()
    {
        var module = RaptureAtkModule.Instance();
        if (module == null || !module->AtkModule.IsTextInputActive()) return null;
        var input = AtkStage.Instance()->AtkInputManager->TextInput;
        if (input == null || input->CursorPos != input->TextLength || input->SelectionStart != input->SelectionEnd) return null;
        // The active input must be the chat bar, not a search box or macro editor.
        var text = Read();
        return text != null && input->RawInputString.ToString() == text ? text : null;
    }

    /// <summary>Screen position of the chat input's top left corner.</summary>
    public Vector2? Position()
    {
        var addon = Addon;
        if (addon == null || addon->TextInput == null || addon->TextInput->OwnerNode == null) return null;
        var node = addon->TextInput->OwnerNode;
        return new Vector2(node->ScreenX, node->ScreenY);
    }

    /// <summary>
    /// While focused, the game keeps its own copy of the typed text and restores it on the next key press.
    /// Dropping focus before writing makes it reload from the new text.
    /// </summary>
    public void Unfocus() => AtkStage.Instance()->ClearFocus();

    public bool Write(string text)
    {
        var addon = Addon;
        if (addon == null || addon->TextInput == null) return false;
        addon->TextInput->SetText(text);
        return true;
    }
}
