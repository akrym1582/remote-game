using System.Runtime.InteropServices;
using NAudio.Wave;
using NAudio.CoreAudioApi;
using Concentus;
using Concentus.Enums;

public sealed class Capture : IDisposable
{
    [DllImport("RemoteMedia")] static extern int CheckFfmpeg();
    public static bool HasFfmpegCapture() => CheckFfmpeg() != 0;
    [DllImport("RemoteMedia")] static extern nint Open(int codec, int height, int fps, int mbps, int display);
    [DllImport("RemoteMedia")] static extern int Read(nint handle, ref byte dst, int cap, int force, int rate, out int key);
    [DllImport("RemoteMedia")] static extern void Close(nint handle);
    [DllImport("RemoteMedia")] static extern nint Description(nint handle);
    public string Device => Marshal.PtrToStringUni(Description(handle)) ?? "N/A";
    readonly nint handle;
    byte[] buffer = new byte[Wire.HeaderSize + 4194304], spare = new byte[Wire.HeaderSize + 4194304];
    [DllImport("RemoteMedia")] static extern void Timing(nint handle, out double grab, out double encode);
    public double CaptureMs { get; private set; }
    public double EncodeMs { get; private set; }
    public bool Key
    {
        get; private set;
    }
    public Capture(Settings s)
    {
        if (!OperatingSystem.IsWindows() || !Environment.UserInteractive || System.Diagnostics.Process.GetCurrentProcess().SessionId == 0)
            throw new PlatformNotSupportedException();
        handle = Open(Array.IndexOf(Settings.Codecs, s.Codec), s.Height, s.Fps, s.Target, s.Display);
        if (handle == 0)
            throw new InvalidOperationException("capture");
    }
    public byte[] Next(bool force, int rate) => NextPacket(force, rate)[Wire.HeaderSize..].ToArray();

    // Alternate slots. One packet can still be in transit during the next read.
    internal Memory<byte> NextPacket(bool force, int rate, bool interactive = false)
    {
        (buffer, spare) = (spare, buffer);
        int size = Read(handle, ref buffer[Wire.HeaderSize], buffer.Length - Wire.HeaderSize, force ? 1 : interactive ? 2 : 0, rate, out int key);
        if (size < 0)
            throw new IOException("desktop");
        Timing(handle, out var grab, out var encode);
        CaptureMs = grab;
        EncodeMs = encode;
        Key = key != 0;
        return buffer.AsMemory(0, Wire.HeaderSize + size);
    }
    public void Dispose() => Close(handle);
}
static class Audio
{
    sealed class FastLoopback(MMDevice device) : WasapiCapture(device, true, 20)
    {
        protected override AudioClientStreamFlags GetAudioClientStreamFlags() =>
            base.GetAudioClientStreamFlags() | AudioClientStreamFlags.Loopback;
    }

    public static async Task Pump(Func<Memory<byte>, Task> send, int duration, CancellationToken ct)
    {
        using var device = WasapiLoopbackCapture.GetDefaultLoopbackCaptureDevice();
        using WasapiCapture source = duration == 10 ? new FastLoopback(device) : new WasapiLoopbackCapture(device);
        var ring = new BufferedWaveProvider(source.WaveFormat) { BufferDuration = TimeSpan.FromMilliseconds(150), DiscardOnBufferOverflow = true };
        source.DataAvailable += (_, e) =>
        {
            if (ring.BufferedDuration.TotalMilliseconds > 4 * duration) ring.ClearBuffer();
            ring.AddSamples(e.Buffer, 0, e.BytesRecorded);
        };
        var input = ring.ToSampleProvider();
        if (input.WaveFormat.Channels == 1)
            input = input.ToStereo();
        if (input.WaveFormat.Channels != 2)
            throw new NotSupportedException();
        var samples = input.WaveFormat.SampleRate == 48000 ? input :
            new NAudio.Wave.SampleProviders.WdlResamplingSampleProvider(input, 48000);
        using var encoder = OpusCodecFactory.CreateEncoder(48000, 2, OpusApplication.OPUS_APPLICATION_RESTRICTED_LOWDELAY);
        encoder.Bitrate = 96000;
        var pcm = new float[duration * 96];
        var dst = new byte[Wire.HeaderSize + 4000];
        source.StartRecording();
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(duration));
        while (await timer.WaitForNextTickAsync(ct))
        {
            if (source.CaptureState == NAudio.CoreAudioApi.CaptureState.Stopped)
                throw new IOException();
            samples.Read(pcm, 0, pcm.Length);
            int n = encoder.Encode(pcm, duration * 48, dst.AsSpan(Wire.HeaderSize), 4000);
            await send(dst.AsMemory(0, Wire.HeaderSize + n));
        }
    }
}
