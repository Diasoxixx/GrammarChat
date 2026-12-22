using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GrammarChat;

/// <summary>
/// The Windows clipboard, used directly instead of through Dalamud. Another program (Windows clipboard history, a
/// clipboard manager) can hold the clipboard for a moment; Dalamud then shows "Some other application is using the
/// clipboard". These calls just report "busy" instead, so the caller tries again a frame later, silently.
/// </summary>
internal static class WinClipboard
{
    private const uint UnicodeText = 13;
    private const uint Moveable = 0x0002;

    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetClipboardData(uint format, nint memory);
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalUnlock(nint memory);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GlobalFree(nint memory);

    private static nint owner = -1;

    /// <summary>The game's window, which owns what we put on the clipboard.</summary>
    private static nint Owner
    {
        get
        {
            if (owner == -1)
            {
                try { owner = Process.GetCurrentProcess().MainWindowHandle; }
                catch { owner = 0; }
            }

            return owner;
        }
    }

    /// <summary>Goes up by one every time anything is put on the clipboard, so a copy can be noticed without reading it.</summary>
    public static uint Sequence => GetClipboardSequenceNumber();

    /// <summary>One try at reading text. False when the clipboard is busy. Text is null when it holds no text (an image, say).</summary>
    public static bool TryGetText(out string? text)
    {
        text = null;
        if (!OpenClipboard(Owner)) return false;
        try
        {
            if (!IsClipboardFormatAvailable(UnicodeText)) return true;
            var handle = GetClipboardData(UnicodeText);
            if (handle == 0) return true;
            var pointer = GlobalLock(handle);
            if (pointer == 0) return true;
            try { text = Marshal.PtrToStringUni(pointer); }
            finally { GlobalUnlock(handle); }
            return true;
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>One try at putting text on the clipboard. False when the clipboard is busy.</summary>
    public static bool TrySetText(string text)
    {
        if (!OpenClipboard(Owner)) return false;
        try
        {
            if (!EmptyClipboard()) return false;
            var memory = GlobalAlloc(Moveable, (nuint)((text.Length + 1) * 2));
            if (memory == 0) return false;
            var pointer = GlobalLock(memory);
            if (pointer == 0)
            {
                GlobalFree(memory);
                return false;
            }

            try
            {
                Marshal.Copy(text.ToCharArray(), 0, pointer, text.Length);
                Marshal.WriteInt16(pointer, text.Length * 2, 0);
            }
            finally
            {
                GlobalUnlock(memory);
            }

            if (SetClipboardData(UnicodeText, memory) != 0) return true; // Windows owns the memory now.
            GlobalFree(memory);
            return false;
        }
        finally
        {
            CloseClipboard();
        }
    }
}
