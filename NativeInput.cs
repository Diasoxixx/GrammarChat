using System.Numerics;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace GrammarChat;

/// <summary>One of the game's own text boxes (party finder comment, mail, search info...), as it was when read.</summary>
public sealed record NativeBox(nint Component, nint Addon, string AddonName, string Text, Vector2 Pos, Vector2 Size, int MaxLength);

/// <summary>
/// Reads and writes the game text box you are typing in, other than the chat bar. Call only on the framework thread.
/// Line breaks are kept. Boxes with auto-translate phrases or item links are left alone.
/// </summary>
public static unsafe class NativeInput
{
    /// <summary>How the game writes a line break inside text.</summary>
    private const string LineBreak = "\u0002\u0010\u0001\u0003";

    /// <summary>True while you are typing in any of the game's text boxes (the chat bar included).</summary>
    public static bool Typing()
    {
        var module = RaptureAtkModule.Instance();
        return module != null && module->AtkModule.IsTextInputActive();
    }

    /// <summary>The game text box that has focus while you type in it, or null.</summary>
    public static NativeBox? Focused()
    {
        var module = RaptureAtkModule.Instance();
        if (module == null || !module->AtkModule.IsTextInputActive()) return null;
        var stage = AtkStage.Instance();
        if (stage == null) return null;

        // The focus is on a node inside the text box component. Walk up to the component itself.
        AtkComponentTextInput* input = null;
        var depth = 0;
        for (var node = stage->GetFocus(); node != null && input == null && depth < 16; node = node->ParentNode, depth++)
        {
            if ((int)node->Type < 1000) continue;
            var component = ((AtkComponentNode*)node)->Component;
            if (component != null && component->GetComponentType() == ComponentType.TextInput) input = (AtkComponentTextInput*)component;
        }

        if (input == null) return null;
        var text = ToPlain(input->RawString.ToString());
        if (text == null) return null;

        var addon = input->OwnerAddon;
        var name = addon != null ? addon->NameString : "";
        var owner = input->GetOwnerNode();
        var scale = addon != null && addon->Scale > 0 ? addon->Scale : 1f;
        var pos = owner != null ? new Vector2(owner->ScreenX, owner->ScreenY) : Vector2.Zero;
        var size = owner != null ? new Vector2(owner->Width * scale, owner->Height * scale) : Vector2.Zero;
        return new NativeBox((nint)input, (nint)addon, name, text, pos, size, (int)input->GetInputMaxLength());
    }

    /// <summary>True while the window that owns the box is still open and visible.</summary>
    public static bool StillThere(NativeBox box, IGameGui gameGui)
    {
        if (box.Addon == 0 || box.AddonName.Length == 0) return false;
        var addon = gameGui.GetAddonByName(box.AddonName).Address;
        return addon == box.Addon && ((AtkUnitBase*)addon)->IsVisible;
    }

    /// <summary>The box's text now, or null when it can't be read. Check <see cref="StillThere"/> first.</summary>
    public static string? ReadText(NativeBox box) => ToPlain(((AtkComponentTextInput*)box.Component)->RawString.ToString());

    /// <summary>Replaces the box's text. Check <see cref="StillThere"/> first, and drop the focus a frame or two before.</summary>
    public static void Write(NativeBox box, string text) => ((AtkComponentTextInput*)box.Component)->SetText(FromPlain(text));

    /// <summary>Game text as plain text with '\n' line breaks. Null when it holds anything else that is not plain text.</summary>
    public static string? ToPlain(string raw)
    {
        var text = raw.Replace(LineBreak, "\n");
        foreach (var c in text)
        {
            if (c < ' ' && c != '\n') return null;
        }

        return text;
    }

    public static string FromPlain(string text) => text.Replace("\r\n", "\n").Replace("\n", LineBreak);
}
