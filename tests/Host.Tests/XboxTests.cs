using System.Runtime.InteropServices;
public class XboxTests
{
    [Fact]
    public void GoldenControllerReport()
    {
        var state = new XboxReport { Buttons = 0x1119, LT = 128, RT = 255,
            LX = 100, LY = 200, RX = -300, RY = -400 };
        var report = new byte[16];
        state.Encode(report);
        Assert.Equal("01D102640038FFD4FE90018080FFFF01", Convert.ToHexString(report));
        Assert.Equal(12, Marshal.SizeOf<XboxReport>());
        Assert.Equal(state, XboxReport.Decode(report));
        Assert.Equal(default, XboxReport.Decode(Broker.Neutral));
    }

    sealed class FakePad : IGamepadBackend
    {
        public bool Ready => true;
        public byte[] Last = [];
        public void Write(byte[] value) => Last = value;
        public void Dispose() {}
    }

    [Fact]
    public void PreferXboxWhenAvailableAndRespectOverrides()
    {
        var xbox = new FakePad();
        var hid = new FakePad();
        Assert.Same(xbox, XboxPad.Select(null, () => xbox, () => throw new Exception()));
        Assert.Same(hid, XboxPad.Select(null, () => throw new IOException(), () => hid));
        Assert.Same(hid, XboxPad.Select("auto", () => throw new DllNotFoundException(), () => hid));
        Assert.Same(hid, XboxPad.Select("0", () => throw new Exception(), () => hid));
        Assert.Throws<IOException>(() => XboxPad.Select("1", () => throw new IOException(), () => hid));
    }

    [Fact]
    public void PadTimeoutSurvivesControlHeartbeat()
    {
        var pad = new FakePad();
        using var broker = new Broker(pad, 100);
        broker.Handle([1,1]);
        broker.Handle(Convert.FromHexString("01030000010000000000000001D102640038FFD4FE90018080FFFF01"));
        Assert.True(broker.PadActive);
        long deadline = Environment.TickCount64 + 100;
        Thread.Sleep(15);
        broker.Handle([1,1]);
        broker.Tick(deadline);
        Assert.False(broker.PadActive);
        Assert.Equal(Broker.Neutral, pad.Last);
    }

    [Fact]
    public void DisconnectAndDisarmNeutralizeEvenWithLatePackets()
    {
        var pad = new FakePad();
        using var broker = new Broker(pad);
        byte[] packet = Convert.FromHexString("01030000010000000000000001D102640038FFD4FE90018080FFFF01");
        broker.Handle([1,1]);
        broker.Handle(packet);
        Assert.Equal(packet[12..], pad.Last);
        broker.Handle([1,0]);
        packet[4]++;
        broker.Handle(packet, true);
        Assert.Equal(Broker.Neutral, pad.Last);
        broker.Handle([1,1]);
        broker.Handle(packet);
        broker.Dispose();
        Assert.Equal(Broker.Neutral, pad.Last);
    }
}
