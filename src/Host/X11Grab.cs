using System.Diagnostics;
using static System.Buffers.Binary.BinaryPrimitives;

// One request per available send slot. The helper owns XShm, conversion and
// encoding. Never transfer uncompressed desktop data through the managed host.
sealed class X11Grab : IDisposable
{
    public static readonly string PathName = Path.Combine(AppContext.BaseDirectory, "x11-capture");
    readonly Process process;
    readonly byte[] header = new byte[16];
    byte[] packet = new byte[65536], spare = new byte[65536];
    public double CaptureMs { get; private set; }
    public double EncodeMs { get; private set; }
    public X11Grab()
    {
        var start = new ProcessStartInfo(PathName)
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["DISPLAY"] = LinuxHost.Display;
        process = Process.Start(start) ?? throw new IOException("X11 helper");
        process.BeginErrorReadLine();
    }

    public async ValueTask<(Memory<byte> Packet, bool Key)> Next(Settings s, bool key, bool interactive, CancellationToken token)
    {
        WriteInt32LittleEndian(header, s.Height);
        WriteInt32LittleEndian(header.AsSpan(4), s.Fps);
        WriteInt32LittleEndian(header.AsSpan(8), s.Target);
        WriteInt32LittleEndian(header.AsSpan(12), key ? 1 : interactive ? 2 : 0);
        await process.StandardInput.BaseStream.WriteAsync(header, token);
        var output = process.StandardOutput.BaseStream;
        await output.ReadExactlyAsync(header, token);
        int size = ReadInt32LittleEndian(header), flags = ReadInt32LittleEndian(header.AsSpan(4));
        if (size is < 1 or > 4194304 || flags is not (0 or 1)) throw new InvalidDataException();
        CaptureMs = ReadUInt32LittleEndian(header.AsSpan(8)) / 1000d;
        EncodeMs = ReadUInt32LittleEndian(header.AsSpan(12)) / 1000d;
        (packet, spare) = (spare, packet);
        if (packet.Length < size + Wire.HeaderSize) packet = new byte[size + Wire.HeaderSize];
        await output.ReadExactlyAsync(packet.AsMemory(Wire.HeaderSize, size), token);
        return (packet.AsMemory(0, size + Wire.HeaderSize), flags == 1);
    }

    public void Dispose()
    {
        process.StandardInput.Close();
        if (!process.WaitForExit(250)) process.Kill();
        process.Dispose();
    }
}
