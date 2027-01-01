using System.Buffers.Binary;
using System.Diagnostics;
using Concentus;
using Concentus.Enums;

static class LinuxHost
{
    public static bool Enabled => OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("RemoteGameLinux") == "1";
    public static bool UsesPortal => Enabled && Environment.GetEnvironmentVariable("RemoteGameWayland") == "1";
    public static string Display => Environment.GetEnvironmentVariable("DISPLAY") is { } display &&
        System.Text.RegularExpressions.Regex.IsMatch(display, @"\A:[0-9]+(?:\.[0-9]+)?\z")
        ? display : throw new InvalidOperationException("Local X11 DISPLAY required.");
    public static string? Monitor { get; } = Environment.GetEnvironmentVariable("RemoteGamePulseMonitor") is { } monitor &&
        monitor.EndsWith(".monitor", StringComparison.Ordinal) ? monitor : null;
    public static string Encoder => Environment.GetEnvironmentVariable("RemoteGameEncoder") ?? "auto";
    public static bool Supports(Settings s) => s.Mode is "WSS" or "RTC" && s.Codec == "H264" && s.Display == 0 && (!s.Audio || Monitor != null);
}

sealed class Ffmpeg : IDisposable
{
    readonly Process process;
    public Stream Output => process.StandardOutput.BaseStream;

    public Ffmpeg(params string[] args)
    {
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "-nostdin", "-loglevel", "error" }.Concat(args))
            info.ArgumentList.Add(arg);
        process = Process.Start(info) ?? throw new IOException("FFmpeg failed to start.");
        process.BeginErrorReadLine();
    }

    public void Dispose()
    {
        try
        {
            if (!process.HasExited)
                process.Kill();
            process.WaitForExit(2000);
        }
        finally { process.Dispose(); }
    }
}

sealed class LinuxCapture : IDisposable
{
    readonly Ffmpeg? ffmpeg;
    readonly Stream stream;
    readonly byte[] tag = new byte[11];
    byte[] payload = new byte[65536], spare = new byte[65536];
    MemoryStream frame = new(65536), other = new(65536);
    byte[] parameters = [];
    bool header;
    int lengthSize;

    internal LinuxCapture(Stream input) => stream = input;

    public LinuxCapture(Settings s, IDesktopInput desktop)
    {
        if (desktop is Wayland portal)
        {
            stream = portal.Output;
            return;
        }
        var input = (LinuxInput)desktop;
        ffmpeg = new(VideoArguments(s, input.Width, input.Height, LinuxHost.Display, LinuxHost.Encoder));
        stream = ffmpeg.Output;
    }

    internal static string[] VideoArguments(Settings s, int width, int height, string display, string encoder)
    {
        string scale = $"scale={s.Height * 16 / 9}:{s.Height}:flags=fast_bilinear,setsar=1";
        string[] device = encoder == "vaapi" ? ["-vaapi_device", "/dev/dri/renderD128"] : [];
        string[] codec = encoder switch
        {
            "nvenc" => ["-vf", scale, "-pix_fmt", "nv12", "-c:v", "h264_nvenc", "-preset", "p2",
                "-profile:v", "baseline", "-tune", "ull", "-zerolatency", "1", "-rc-lookahead", "0", "-delay", "0", "-rc", "cbr"],
            "vaapi" => ["-vf",
                $"format=nv12,hwupload,scale_vaapi=w={s.Height * 16 / 9}:h={s.Height},setsar=1",
                "-c:v", "h264_vaapi", "-profile:v", "constrained_baseline", "-async_depth", "1", "-rc_mode", "CBR"],
            "auto" or "x264" => ["-vf", scale, "-pix_fmt", "yuv420p", "-c:v", "libx264",
                "-preset", "ultrafast", "-tune", "zerolatency", "-threads", "3"],
            _ => throw new ArgumentException("Unsupported encoder")
        };
        return [..device, "-filter_threads", "2", "-thread_queue_size", "1", "-f", "x11grab",
            "-framerate", s.Fps.ToString(), "-video_size", $"{width}x{height}", "-i", display, "-an",
            ..codec, "-bf", "0", "-b:v", $"{s.Target}M", "-maxrate", $"{s.Target}M",
            "-bufsize", $"{s.Target * 250}k", "-g", (s.Fps / 2).ToString(), "-fps_mode", "passthrough",
            "-flush_packets", "1", "-f", "flv", "-flvflags", "no_duration_filesize", "pipe:1"];
    }

    internal void SwapSlots()
    {
        (payload, spare) = (spare, payload);
        (frame, other) = (other, frame);
    }

    // Two independent slots for capture and the single outstanding send.
    public async Task<(Memory<byte> Packet, bool Key)> Next(CancellationToken token)
    {
        SwapSlots();
        if (!header)
        {
            var file = new byte[13];
            await stream.ReadExactlyAsync(file, token);
            if (!file.AsSpan(0, 3).SequenceEqual("FLV"u8) || BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(5)) != 9)
                throw new InvalidDataException("FLV header");
            header = true;
        }
        while (true)
        {
            await stream.ReadExactlyAsync(tag, token);
            int size = (tag[1] << 16) | (tag[2] << 8) | tag[3];
            if (size > 4 * 1024 * 1024)
                throw new InvalidDataException("FLV tag size");
            // Reserve header and SPS/PPS space before the compressed NAL units.
            int prefix = Wire.HeaderSize + parameters.Length - 5;
            int required = prefix + size + 4;
            if (payload.Length < required)
                payload = new byte[Math.Max(required, payload.Length * 2)];
            await stream.ReadExactlyAsync(payload.AsMemory(prefix, size + 4), token);
            var body = payload.AsSpan(prefix, size);
            if (tag[0] != 9 || size < 5 || (body[0] & 15) != 7)
                continue;
            if (body[1] == 0)
            {
                using var config = new MemoryStream();
                ReadConfig(body[5..], config);
                parameters = config.ToArray();
            }
            else if (body[1] == 1 && lengthSize != 0)
            {
                bool key = body[0] >> 4 == 1;
                if (lengthSize == 4)
                {
                    AnnexB(body[5..]);
                    int offset = key ? 0 : parameters.Length;
                    if (key) parameters.CopyTo(payload, Wire.HeaderSize);
                    return (payload.AsMemory(offset, prefix + size - offset), key);
                }
                frame.SetLength(Wire.HeaderSize);
                frame.Position = Wire.HeaderSize;
                if (key)
                    frame.Write(parameters);
                WriteUnits(body[5..], frame, lengthSize, int.MaxValue);
                return (frame.GetBuffer().AsMemory(0, (int)frame.Length), key);
            }
        }
    }

    // Four-byte AVC lengths occupy exactly the space of Annex B start codes.
    static void AnnexB(Span<byte> units)
    {
        while (!units.IsEmpty)
        {
            if (units.Length < 4) throw new InvalidDataException("AVC length");
            uint length = BinaryPrimitives.ReadUInt32BigEndian(units);
            if (length == 0 || length > units.Length - 4) throw new InvalidDataException("AVC unit");
            BinaryPrimitives.WriteUInt32BigEndian(units, 1);
            units = units[(4 + (int)length)..];
        }
    }

    void ReadConfig(ReadOnlySpan<byte> data, Stream output)
    {
        if (data.Length < 7 || data[0] != 1)
            throw new InvalidDataException("AVC configuration");
        lengthSize = (data[4] & 3) + 1;
        var rest = WriteUnits(data[6..], output, 2, data[5] & 31);
        if (rest.IsEmpty)
            throw new InvalidDataException("AVC PPS");
        WriteUnits(rest[1..], output, 2, rest[0]);
    }

    static ReadOnlySpan<byte> WriteUnits(ReadOnlySpan<byte> data, Stream output, int lengthBytes, int count)
    {
        for (int i = 0; i < count && (count != int.MaxValue || !data.IsEmpty); i++)
        {
            if (data.Length < lengthBytes)
                throw new InvalidDataException("AVC length");
            uint length = 0;
            foreach (var b in data[..lengthBytes])
                length = (length << 8) | b;
            data = data[lengthBytes..];
            if (length == 0 || length > data.Length)
                throw new InvalidDataException("AVC unit");
            output.Write([0, 0, 0, 1]);
            output.Write(data[..(int)length]);
            data = data[(int)length..];
        }
        return data;
    }

    public void Dispose() => ffmpeg?.Dispose();

    public static async Task Sound(Func<Memory<byte>, Task> send, int duration, CancellationToken token)
    {
        using var source = new Ffmpeg("-f", "pulse", "-fragment_size", (duration * 192).ToString(), "-i", LinuxHost.Monitor ?? throw new InvalidOperationException("PulseAudio monitor required."),
            "-ac", "2", "-ar", "48000", "-f", "s16le", "-flush_packets", "1", "pipe:1");
        using var encoder = OpusCodecFactory.CreateEncoder(48000, 2, OpusApplication.OPUS_APPLICATION_RESTRICTED_LOWDELAY);
        encoder.Bitrate = 96000;
        var bytes = new byte[duration * 192];
        var dst = new byte[Wire.HeaderSize + 4000];
        while (true)
        {
            await source.Output.ReadExactlyAsync(bytes, token);
            var pcm = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(bytes);
            int size = encoder.Encode(pcm, duration * 48, dst.AsSpan(Wire.HeaderSize), 4000);
            await send(dst.AsMemory(0, Wire.HeaderSize + size));
        }
    }
}
