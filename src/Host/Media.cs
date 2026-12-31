using System.Runtime.InteropServices;
using NAudio.Wave;
using Concentus;
using Concentus.Enums;

public sealed class Capture : IDisposable
{
    [DllImport("RemoteMedia")] static extern nint Open(int codec, int height, int fps, int mbps, int display);
    [DllImport("RemoteMedia")] static extern int Read(nint handle, byte[] dst, int cap, int force, int rate, out int key);
    [DllImport("RemoteMedia")] static extern void Close(nint handle);
    [DllImport("RemoteMedia")] static extern nint Description(nint handle);
    public string Device => Marshal.PtrToStringUni(Description(handle)) ?? "N/A";
    readonly nint handle;
    readonly byte[] buffer = new byte[4194304];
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
    public byte[] Next(bool force, int rate) => NextView(force, rate).ToArray();

    // This view is valid until the next native read.
    internal ReadOnlyMemory<byte> NextView(bool force, int rate)
    {
        int size = Read(handle, buffer, buffer.Length, force ? 1 : 0, rate, out int key);
        if (size < 0)
            throw new IOException("desktop");
        Key = key != 0;
        return buffer.AsMemory(0, size);
    }
    public void Dispose() => Close(handle);
}
static class Audio
{
    public static async Task Pump(Func<Memory<byte>, Task> send, CancellationToken ct)
    {
        using var source = new WasapiLoopbackCapture();
        var ring = new BufferedWaveProvider(source.WaveFormat) { BufferDuration = TimeSpan.FromMilliseconds(150), DiscardOnBufferOverflow = true };
        source.DataAvailable += (_, e) => ring.AddSamples(e.Buffer, 0, e.BytesRecorded);
        var input = ring.ToSampleProvider();
        if (input.WaveFormat.Channels == 1)
            input = input.ToStereo();
        if (input.WaveFormat.Channels != 2)
            throw new NotSupportedException();
        var samples = new NAudio.Wave.SampleProviders.WdlResamplingSampleProvider(input, 48000);
        using var encoder = OpusCodecFactory.CreateEncoder(48000, 2, OpusApplication.OPUS_APPLICATION_RESTRICTED_LOWDELAY);
        encoder.Bitrate = 96000;
        var pcm = new float[1920];
        var dst = new byte[Wire.HeaderSize + 4000];
        source.StartRecording();
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
        while (await timer.WaitForNextTickAsync(ct))
        {
            if (source.CaptureState == NAudio.CoreAudioApi.CaptureState.Stopped)
                throw new IOException();
            samples.Read(pcm, 0, pcm.Length);
            int n = encoder.Encode(pcm, 960, dst.AsSpan(Wire.HeaderSize), 4000);
            await send(dst.AsMemory(0, Wire.HeaderSize + n));
        }
    }
}
