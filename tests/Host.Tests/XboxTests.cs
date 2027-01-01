using System.Runtime.InteropServices;
public class XboxTests
{
    [Theory]
    [InlineData(null, false, true)]
    [InlineData("auto", true, false)]
    [InlineData("hidmaestro", true, true)]
    [InlineData("1", false, false)]
    [InlineData("0", false, false)]
    public void LaunchOnlyWhenNeeded(string? mode, bool bus, bool expected) =>
        Assert.Equal(expected, MaestroLauncher.ShouldLaunch(mode, () => bus));

    [Fact]
    public async Task ParentExitReleasesPad()
    {
        var pipe = new System.IO.Pipelines.Pipe();
        var pad = new FakePad();
        using var stop = new CancellationTokenSource();
        await pipe.Writer.WriteAsync(Convert.FromHexString("01D102640038FFD4FE90018080FFFF01"));
        var session = PadProtocol.Receive(pipe.Reader.AsStream(), pad, 500, stop: stop.Token);
        Assert.NotEqual(Broker.Neutral, pad.Last);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session);
        Assert.Equal(Broker.Neutral, pad.Last);
    }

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
        public string Name => "Test pad";
        public bool Ready { get; init; } = true;
        public bool Disposed { get; private set; }
        public volatile byte[] Last = [];
        public void Write(byte[] value) => Last = value;
        public void Dispose() => Disposed = true;
    }

    [Fact]
    public async Task PipeStallAndDisconnectReleaseHeldButtons()
    {
        var pipe = new System.IO.Pipelines.Pipe();
        var pad = new FakePad();
        var pressed = Convert.FromHexString("01D102640038FFD4FE90018080FFFF01");
        var session = PadProtocol.Receive(pipe.Reader.AsStream(), pad, 500, 100);
        await pipe.Writer.WriteAsync(pressed);
        Assert.True(SpinWait.SpinUntil(() => pad.Last.SequenceEqual(pressed), 2000));
        await pipe.Writer.WriteAsync(pressed.AsMemory(0, 4));
        Assert.True(SpinWait.SpinUntil(() => pad.Last.SequenceEqual(Broker.Neutral), 2000));
        await pipe.Writer.WriteAsync(pressed.AsMemory(4));
        Assert.True(SpinWait.SpinUntil(() => pad.Last.SequenceEqual(pressed), 2000));
        await pipe.Writer.CompleteAsync();
        await session.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(Broker.Neutral, pad.Last);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("auto")]
    public void MissingXboxUsesMaestroBeforeLegacyHid(string? mode)
    {
        var maestro = new FakePad();
        var hid = new FakePad();
        Assert.Same(maestro, WindowsGamepadBackend.Select(mode,
            () => throw new DllNotFoundException(), () => hid, () => maestro));
        var offline = new FakePad { Ready = false };
        Assert.Same(hid, WindowsGamepadBackend.Select(mode,
            () => throw new IOException(), () => hid, () => offline));
        Assert.True(offline.Disposed);
    }

    [Fact]
    public void PreferXboxWhenAvailableAndRespectOverrides()
    {
        var xbox = new FakePad();
        var hid = new FakePad();
        var maestro = new FakePad();
        Assert.Same(maestro, WindowsGamepadBackend.Select("hidmaestro",
            () => throw new Exception(), () => throw new Exception(), () => maestro));
        Assert.Same(xbox, WindowsGamepadBackend.Select(null, () => xbox, () => throw new Exception(), () => throw new Exception()));
        Assert.Same(hid, WindowsGamepadBackend.Select(null, () => throw new IOException(), () => hid, () => throw new Exception()));
        Assert.Same(hid, WindowsGamepadBackend.Select("auto", () => throw new DllNotFoundException(), () => hid, () => throw new Exception()));
        Assert.Same(hid, WindowsGamepadBackend.Select("0", () => throw new Exception(), () => hid, () => throw new Exception()));
        Assert.Throws<IOException>(() => WindowsGamepadBackend.Select("1", () => throw new IOException(), () => hid, () => throw new Exception()));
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
