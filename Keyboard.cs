using System.Runtime.InteropServices;

namespace GrammarChat;

/// <summary>Types into the focused window, so the game updates its own copy of the chat text.</summary>
internal static class Keyboard
{
    private const uint KeyUp = 2;
    private const uint Unicode = 4;

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
    }

    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);

    public static void Send(TextEdit edit)
    {
        var inputs = new List<Input>();
        for (var i = 0; i < edit.Backspaces; i++)
        {
            inputs.Add(new Input { Type = 1, Key = 0x08 });
            inputs.Add(new Input { Type = 1, Key = 0x08, Flags = KeyUp });
        }

        foreach (var c in edit.Type)
        {
            inputs.Add(new Input { Type = 1, Scan = c, Flags = Unicode });
            inputs.Add(new Input { Type = 1, Scan = c, Flags = Unicode | KeyUp });
        }

        // One call, so your own typing can't land in the middle.
        SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Input>());
    }
}
