using System.Net.WebSockets;
using System.Security.Cryptography;
using static System.Buffers.Binary.BinaryPrimitives;

public record Settings(string Codec, string Mode, int Height, int Fps, int Min, int Target, int Max, bool Auto, bool Audio, int Display)
{
    public static readonly string[] Codecs = ["AV1", "H265", "H264"];
    public bool Valid => Codecs.Contains(Codec) && Mode is "RTC" or "WSS" && Height is 720 or 1080 && Fps is 30 or 60 && Min >= 2 && Min <= Target && Target <= Max && Max <= 30 && Display is >= 0 and < 8;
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
public class Quality(Settings s)
{
    int good;
    public volatile int Mbps = s.Target;
    public void Feedback(int rtt, int queue, int loss)
    {
        if (queue >= 3 || rtt > 220 || loss > 3)
        {
            Mbps = Math.Max(s.Min, Mbps * 3 / 4);
            good = 0;
        }
        else if (++good >= 5)
        {
            Mbps = Math.Min(s.Auto ? s.Max : s.Target, Mbps + 1);
            good = 0;
        }
    }
}
