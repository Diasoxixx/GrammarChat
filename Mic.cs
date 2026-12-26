using System.Runtime.InteropServices;

namespace GrammarChat;

/// <summary>
/// Records from a microphone through Windows' own sound input (no extra libraries): 16 kHz, mono, 16-bit, which is what
/// speech-to-text services want. Recording runs on its own thread; <see cref="Stop"/> gives back a WAV file.
/// </summary>
internal sealed class Mic : IDisposable
{
    public const int Rate = 16000;
    private const int BufferMs = 100;
    private const int BufferCount = 10;
    private const int BufferBytes = Rate * 2 * BufferMs / 1000;
    private const uint WaveMapper = 0xFFFFFFFF;
    private const int Done = 1;

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct WaveHeader
    {
        public nint Data;
        public uint BufferLength;
        public uint BytesRecorded;
        public nint User;
        public uint Flags;
        public uint Loops;
        public nint Next;
        public nint Reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WaveInCaps
    {
        public ushort Mid;
        public ushort Pid;
        public uint DriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public uint Formats;
        public ushort Channels;
        public ushort Reserved;
    }

    [DllImport("winmm.dll")] private static extern int waveInOpen(out nint handle, uint device, ref WaveFormat format, nint callback, nint instance, uint flags);
    [DllImport("winmm.dll")] private static extern int waveInPrepareHeader(nint handle, nint header, uint size);
    [DllImport("winmm.dll")] private static extern int waveInUnprepareHeader(nint handle, nint header, uint size);
    [DllImport("winmm.dll")] private static extern int waveInAddBuffer(nint handle, nint header, uint size);
    [DllImport("winmm.dll")] private static extern int waveInStart(nint handle);
    [DllImport("winmm.dll")] private static extern int waveInStop(nint handle);
    [DllImport("winmm.dll")] private static extern int waveInReset(nint handle);
    [DllImport("winmm.dll")] private static extern int waveInClose(nint handle);
    [DllImport("winmm.dll")] private static extern uint waveInGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern int waveInGetDevCaps(nint device, ref WaveInCaps caps, uint size);

    private static readonly uint HeaderSize = (uint)Marshal.SizeOf<WaveHeader>();
    private static readonly int FlagsOffset = (int)Marshal.OffsetOf<WaveHeader>(nameof(WaveHeader.Flags));
    private static readonly int RecordedOffset = (int)Marshal.OffsetOf<WaveHeader>(nameof(WaveHeader.BytesRecorded));

    private readonly object gate = new();
    private readonly MemoryStream pcm = new();
    private readonly Queue<int> queued = new();
    private nint handle;
    private nint[] headers = [];
    private nint[] buffers = [];
    private Thread? thread;
    private volatile bool running;

    /// <summary>How loud the last bit was, 0 to 1, for a level meter.</summary>
    public volatile float Level;

    /// <summary>The loudest it has been since recording started, to tell speech from silence.</summary>
    public volatile float Peak;

    public TimeSpan Length
    {
        get
        {
            lock (gate) return TimeSpan.FromSeconds(pcm.Length / (Rate * 2.0));
        }
    }

    /// <summary>The microphones Windows knows, in its own order. Index -1 means the Windows default.</summary>
    public static List<string> Devices()
    {
        var list = new List<string>();
        try
        {
            var count = waveInGetNumDevs();
            for (var i = 0; i < count; i++)
            {
                var caps = new WaveInCaps();
                list.Add(waveInGetDevCaps(i, ref caps, (uint)Marshal.SizeOf<WaveInCaps>()) == 0 ? caps.Name : $"Microphone {i + 1}");
            }
        }
        catch (Exception)
        {
            // No sound input at all.
        }

        return list;
    }

    /// <summary>Starts recording. Returns an error message, or null when it started.</summary>
    public string? Start(int device)
    {
        var format = new WaveFormat
        {
            FormatTag = 1, Channels = 1, SamplesPerSec = Rate, AvgBytesPerSec = Rate * 2, BlockAlign = 2, BitsPerSample = 16, Size = 0,
        };
        var result = waveInOpen(out handle, device < 0 ? WaveMapper : (uint)device, ref format, 0, 0, 0);
        if (result != 0) return result == 2 ? "No microphone found." : $"The microphone could not be opened (error {result}).";

        headers = new nint[BufferCount];
        buffers = new nint[BufferCount];
        for (var i = 0; i < BufferCount; i++)
        {
            buffers[i] = Marshal.AllocHGlobal(BufferBytes);
            headers[i] = Marshal.AllocHGlobal((int)HeaderSize);
            Marshal.StructureToPtr(new WaveHeader { Data = buffers[i], BufferLength = BufferBytes }, headers[i], false);
            waveInPrepareHeader(handle, headers[i], HeaderSize);
            waveInAddBuffer(handle, headers[i], HeaderSize);
            queued.Enqueue(i);
        }

        running = true;
        waveInStart(handle);
        thread = new Thread(Loop) { IsBackground = true, Name = "Grammar Chat microphone" };
        thread.Start();
        return null;
    }

    private void Loop()
    {
        while (running)
        {
            Collect(true);
            Thread.Sleep(15);
        }
    }

    /// <summary>Takes the finished buffers, in the order they were queued, and gives them back to Windows to fill again.</summary>
    private void Collect(bool reuse)
    {
        while (queued.Count > 0)
        {
            var index = queued.Peek();
            var header = headers[index];
            if ((Marshal.ReadInt32(header, FlagsOffset) & Done) == 0) return;
            queued.Dequeue();

            var bytes = Marshal.ReadInt32(header, RecordedOffset);
            if (bytes > 0)
            {
                var chunk = new byte[bytes];
                Marshal.Copy(buffers[index], chunk, 0, bytes);
                lock (gate) pcm.Write(chunk, 0, bytes);
                Measure(chunk);
            }

            if (!reuse) continue;
            waveInAddBuffer(handle, header, HeaderSize);
            queued.Enqueue(index);
        }
    }

    private void Measure(byte[] chunk)
    {
        var loudest = 0;
        for (var i = 0; i + 1 < chunk.Length; i += 2) loudest = Math.Max(loudest, Math.Abs((int)BitConverter.ToInt16(chunk, i)));
        var level = loudest / 32768f;
        Level = level;
        if (level > Peak) Peak = level;
    }

    /// <summary>Stops recording and gives back what was heard as a WAV file.</summary>
    public byte[] Stop()
    {
        if (!running) return Wav.Build(Array.Empty<byte>(), Rate);
        running = false;
        if (thread?.Join(2000) == false) return Wav.Build(Array.Empty<byte>(), Rate);

        // Stopping marks the buffer being filled as finished, with what it holds so far.
        waveInStop(handle);
        Collect(false);
        Dispose();
        lock (gate) return Wav.Build(pcm.ToArray(), Rate);
    }

    public void Dispose()
    {
        running = false;
        // The recording thread uses these buffers, so it has to be out of them before they are freed.
        // One stuck in a sound driver keeps them: a few lost kilobytes are better than a crash.
        if (thread?.Join(2000) == false) return;
        thread = null;
        if (handle == 0) return;
        waveInReset(handle);
        for (var i = 0; i < headers.Length; i++)
        {
            waveInUnprepareHeader(handle, headers[i], HeaderSize);
            Marshal.FreeHGlobal(headers[i]);
            Marshal.FreeHGlobal(buffers[i]);
        }

        headers = [];
        buffers = [];
        queued.Clear();
        waveInClose(handle);
        handle = 0;
    }
}

/// <summary>Wraps raw 16-bit mono sound in a WAV file.</summary>
public static class Wav
{
    public static byte[] Build(byte[] pcm, int rate)
    {
        using var stream = new MemoryStream(44 + pcm.Length);
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8.ToArray());
        writer.Write(36 + pcm.Length);
        writer.Write("WAVE"u8.ToArray());
        writer.Write("fmt "u8.ToArray());
        writer.Write(16);
        writer.Write((short)1); // Plain sound samples.
        writer.Write((short)1); // One channel.
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8.ToArray());
        writer.Write(pcm.Length);
        writer.Write(pcm);
        writer.Flush();
        return stream.ToArray();
    }
}
