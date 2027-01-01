using System.Net.WebSockets;
public class ProtocolTests
{
    readonly Settings s = new("AV1", "WSS", 1080, 60, 2, 8, 16, true, true, 0);
    [Fact]
    public void Limits()
    {
        Assert.True(s.Valid);
        foreach (var bad in new[] { s with { Max = 31 }, s with { Target = 1 }, s with { Display = -1 }, s with { Mode = "udp" }, s with { Codec = "x" }, s with { Height = 900 }, s with { Fps = 91 } })
            Assert.False(bad.Valid);
    }
    [Fact]
    public void TicketScope()
    {
        var t = new Tickets("WSS", false);
        string key = t.Snapshot()["control"];
        Assert.False(t.Take("video", key));
        Assert.True(t.Take("control", key));
        Assert.False(t.Take("control", key));
        Assert.False(t.Snapshot().ContainsKey("audio"));
    }
    [Fact]
    public void Golden()
    {
        Assert.Equal("01010100020000000300000004000000000000000500000002000000ABCD", Convert.ToHexString(Wire.Pack(1, 2, 3, 4, 5, true, [171, 205])));
        Assert.Throws<InvalidDataException>(() => Wire.Pack(1, 1, 1, 1, 1, false, new byte[4194305]));
    }
    [Fact]
    public void Congestion()
    {
        var q = new Quality(s);
        q.Feedback(20, 3, 0);
        Assert.Equal(6, q.Mbps);
        for (int i = 0; i < 100; i++)
            q.Feedback(50, 0, 0);
        Assert.Equal(16, q.Mbps);
        for (int i = 0; i < 10; i++)
            q.Feedback(500, 0, 0);
        Assert.Equal(2, q.Mbps);
    }
    class Fake : IGamepadBackend
    {
        public string Name => "Test pad";
        public byte[] State = []; public bool Ready => true;
        public void Write(byte[] p) => State = p;
        public void Dispose()
        {
        }
    }
    [Fact]
    public void Watchdog()
    {
        var h = new Fake();
        using var b = new Broker(h, 0);
        var p = Convert.FromHexString("01030000010000000000000001010000000000000000000000000008");
        b.Handle([1, 1]);
        b.Handle(p);
        Assert.Equal(p[12..], h.State);
        p[13] = 2;
        b.Handle(p);
        Assert.Equal(1, h.State[1]);
        b.Tick();
        Assert.Equal(Broker.Neutral, h.State);
        p[27] = 9;
        Assert.Throws<InvalidDataException>(() => b.Handle(p));
        Assert.Throws<InvalidDataException>(() => b.Handle([1, 5, 9, 1]));
    }
    [Fact]
    public async Task Fragmentation()
    {
        using var pipe = new MemoryStream([0x02, 2, 1, 2, 0x80, 1, 3]);
        using var ws = WebSocket.CreateFromStream(pipe, false, null, Timeout.InfiniteTimeSpan);
        Assert.Equal(new byte[] { 1, 2, 3 }, await Wire.Receive(ws, 3, default));
    }

    [Fact]
    public async Task ConsecutiveCommandsUseOnlyTheReceivedBytes()
    {
        using var pipe = new MemoryStream([0x82, 4, 1, 4, 65, 1, 0x02, 1, 1, 0x80, 1, 0]);
        using var ws = WebSocket.CreateFromStream(pipe, false, null, Timeout.InfiniteTimeSpan);
        byte[] buffer = new byte[512];
        int size = await Wire.ReceiveInto(ws, buffer, default);
        Assert.Equal(new byte[] { 1, 4, 65, 1 }, buffer[..size]);
        size = await Wire.ReceiveInto(ws, buffer, default);
        Assert.Equal(new byte[] { 1, 0 }, buffer[..size]);
    }

    [Fact]
    public async Task RejectOversizedCommand()
    {
        using var pipe = new MemoryStream([0x82, 4, 1, 4, 65, 1]);
        using var ws = WebSocket.CreateFromStream(pipe, false, null, Timeout.InfiniteTimeSpan);
        await Assert.ThrowsAsync<InvalidDataException>(() => Wire.ReceiveInto(ws, new byte[3], default).AsTask());
    }
}
