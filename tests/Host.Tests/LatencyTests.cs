public class LatencyTests
{
    readonly Settings s = new("H264", "WSS", 1080, 120, 2, 8, 16, true, true, 0, true, true);
    [Fact]
    public void HighRatesAndBoundedRecovery()
    {
        Assert.True(s.Valid);
        Assert.True((s with { Height = 540, Fps = 90 }).Valid);
        Assert.False((s with { Height = 540, Fps = 121 }).Valid);
        var q = new Quality(s);
        q.Feedback(20, 0, 0);
        q.Feedback(80, 0, 0);
        Assert.Equal(6, q.Mbps);
        Assert.Equal(1080, q.Current.Height);
        for (int i = 0; i < 2; i++) q.Feedback(50, 0, 0, 40);
        Assert.Equal(720, q.Current.Height);
        for (int i = 0; i < 8; i++) q.Feedback(20, 0, 0, send: 75);
        Assert.Equal(540, q.Current.Height);
        Assert.Equal(2, q.Mbps);
        Assert.Equal(120, q.Current.Fps);
        for (int i = 0; i < 9; i++) q.Feedback(20, 0, 0);
        Assert.Equal(540, q.Current.Height);
        for (int i = 0; i < 100; i++) q.Feedback(20, 0, 0);
        Assert.Equal(1080, q.Current.Height);
        Assert.Equal(16, q.Mbps);
    }

    [Fact]
    public void FixedProfileAndLegacySizeArePreserved()
    {
        var fixedProfile = new Quality(s with { Auto = false });
        var legacy = new Quality(s with { AdaptiveResolution = false });
        for (int i = 0; i < 30; i++)
        {
            fixedProfile.Feedback(300, 6, 4);
            legacy.Feedback(300, 6, 4);
        }
        Assert.Equal(1080, legacy.Current.Height);
        Assert.Equal(2, legacy.Mbps);
        Assert.Equal(8, fixedProfile.Mbps);
        Assert.Equal(1080, fixedProfile.Current.Height);
    }

    [Fact]
    public void RollingStageTimes()
    {
        var t = new Timings();
        Assert.Null(t.Snapshot());
        t.Record(double.NaN);
        for (int i = 1; i <= 300; i++) t.Record(i);
        Assert.Equal(new Timings.Summary(240, 180, 288, 298), t.Snapshot());
    }
}
