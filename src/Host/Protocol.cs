using System.Net.WebSockets;
using System.Security.Cryptography;
using static System.Buffers.Binary.BinaryPrimitives;

public record Settings(string Codec, string Mode, int Height, int Fps, int Min, int Target, int Max, bool Auto, bool Audio, int Display,
    bool AdaptiveResolution = false, bool ShortAudio = false)
{
    public static readonly string[] Codecs = ["AV1", "H265", "H264"];
    public bool Valid => Codecs.Contains(Codec) && Mode is "RTC" or "WSS" && Height is 540 or 720 or 1080 && Fps is 30 or 60 or 90 or 120 && Min >= 2 && Min <= Target && Target <= Max && Max <= 30 && Display is >= 0 and < 8;
}
public class Tickets(string mode, bool audio)
{
    public static string New() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    readonly long expires = Environment.TickCount64 + 15000;
    readonly Dictionary<string, string> items = new[] { "control", "video", "audio" }.Take(mode == "RTC" ? 1 : audio ? 3 : 2).ToDictionary(k => k, _ => New());
    public Dictionary<string, string> Snapshot() => new(items);
    public bool Take(string role, string ticket) => Environment.TickCount64 < expires && items.TryGetValue(role, out var t) && t == ticket && items.Remove(role);
}
public static class Wire
{
    public static byte[] Pack(byte type, int generation, uint seq, long pts, int duration, bool key, ReadOnlySpan<byte> data)
    {
        if (data.Length is < 1 or > 4194304 || type is not (1 or 2))
            throw new InvalidDataException();
        byte[] p = new byte[HeaderSize + data.Length];
        WriteHeader(p, type, generation, seq, pts, duration, key);
        data.CopyTo(p.AsSpan(HeaderSize));
        return p;
    }

    public const int HeaderSize = 28;
    public static void WriteHeader(Span<byte> p, byte type, int generation, uint seq, long pts, int duration, bool key)
    {
        int length = p.Length - HeaderSize;
        if (length is < 1 or > 4194304 || type is not (1 or 2))
            throw new InvalidDataException();
        p[0] = 1;
        p[1] = type;
        p[2] = (byte)(key ? 1 : 0);
        p[3] = 0;
        WriteInt32LittleEndian(p[4..], generation);
        WriteUInt32LittleEndian(p[8..], seq);
        WriteInt64LittleEndian(p[12..], pts);
        WriteInt32LittleEndian(p[20..], duration);
        WriteInt32LittleEndian(p[24..], length);
    }
    public static async Task<byte[]> Receive(WebSocket socket, int max, CancellationToken ct)
    {
        var buf = new byte[max];
        int used = await ReceiveInto(socket, buf, ct);
        return buf[..used];
    }

    public static async ValueTask<int> ReceiveInto(WebSocket socket, Memory<byte> buf, CancellationToken ct)
    {
        int used = 0;
        for (int i = 0; i < 64 && used < buf.Length; i++)
        {
            var r = await socket.ReceiveAsync(buf[used..], ct);
            if (r.MessageType == WebSocketMessageType.Close)
                break;
            used += r.Count;
            if (r.EndOfMessage && used > 0)
                return used;
        }
        throw new InvalidDataException();
    }
}

// Feedback is processed by one control reader. Publish the bitrate and size together
// so the encoder never observes a half-updated configuration.
public sealed class Quality
{
    readonly Settings s;
    public Quality(Settings settings) => current = s = settings;
    int good, congested, cooldown, baseline = int.MaxValue;
    volatile Settings current;
    public Settings Current => current;
    public int Mbps => current.Target;

    public void Feedback(int rtt, int queue, int loss, int jitter = 0, int decode = 0, double send = 0)
    {
        if (!s.Auto) return;
        rtt = Math.Clamp(rtt, 0, 60_000);
        if (rtt > 0) baseline = Math.Min(baseline, rtt);
        double budget = 1000d / s.Fps;
        bool overload = queue >= 3 || rtt > 220 || (long)rtt - baseline > 50 ||
            loss > 3 || jitter > 30 || send > Math.Max(35, budget * 2) || decode > budget * 1.5;
        int rate = current.Target, height = current.Height;
        if (cooldown > 0) cooldown--;
        if (overload)
        {
            good = 0;
            congested++;
            rate = Math.Max(s.Min, rate * 3 / 4);
            if (s.AdaptiveResolution && cooldown == 0 && congested >= 3 &&
                (rate <= Math.Max(s.Min, height == 1080 ? 6 : 3) || decode > budget * 1.5))
            {
                height = height == 1080 ? 720 : 540;
                congested = 0;
                cooldown = 8;
            }
        }
        else
        {
            congested = 0;
            if (queue > 1 || jitter > 15 || loss > 1 || send > budget || (long)rtt - baseline > 35)
                good = 0;
            else if (++good % 5 == 0)
            {
                rate = Math.Min(s.Max, rate + Math.Max(1, rate / 8));
                if (height < s.Height && cooldown == 0 && good >= 10 &&
                    rate >= Math.Min(s.Target, height == 540 ? 4 : 8))
                {
                    height = height == 540 ? 720 : 1080;
                    cooldown = 10;
                    good = 0;
                }
            }
        }
        if (rate != current.Target || height != current.Height)
            current = s with { Target = rate, Height = height };
    }
}
