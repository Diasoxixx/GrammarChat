using System.Runtime.InteropServices;

namespace GrammarChat;

/// <summary>
/// Presses keys for real through Windows, exactly as if you pressed them, so they reach whatever box you are typing in,
/// whichever plugin drew it. Only used right after you press one of Grammar Chat's own shortcuts in that box.
/// </summary>
internal static class Keys
{
    public const ushort Control = 0x11;
    public const ushort A = 0x41;
    public const ushort C = 0x43;
    public const ushort V = 0x56;
    public const ushort End = 0x23;

    private const uint InputKeyboard = 1;
    private const uint KeyUp = 0x0002;
    private const uint ExtendedKey = 0x0001;

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    // The union must be as big as its largest member (mouse input), or Windows rejects the whole call.
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X;
        public int Y;
        public uint Data;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint code, uint mapType);

    private static Input Key(ushort key, bool down)
    {
        var flags = down ? 0u : KeyUp;
        if (key == End) flags |= ExtendedKey; // End sits on the extended part of the keyboard.
        return new Input
        {
            Type = InputKeyboard,
            Data = new InputUnion
            {
                Keyboard = new KeyboardInput { VirtualKey = key, ScanCode = (ushort)MapVirtualKey(key, 0), Flags = flags },
            },
        };
    }

    /// <summary>Holds Ctrl, taps each key in turn, then lets go of Ctrl. True when Windows took all of them.</summary>
    public static bool CtrlPress(params ushort[] keys)
    {
        var inputs = new List<Input> { Key(Control, true) };
        foreach (var key in keys)
        {
            inputs.Add(Key(key, true));
            inputs.Add(Key(key, false));
        }

        inputs.Add(Key(Control, false));
        var array = inputs.ToArray();
        return SendInput((uint)array.Length, array, Marshal.SizeOf<Input>()) == array.Length;
    }
}
