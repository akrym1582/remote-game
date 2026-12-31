public class LinuxPadTests
{
    [Fact]
    public void ReportMapsButtonsAxesTriggersHatAndNeutral()
    {
        int[] state = new int[20];
        LinuxPad.Decode([1, 5, 8, 0, 128, 255, 127, 1, 0, 255, 255, 255, 255, 0, 128, 7], state);
        Assert.Equal(new[] { 1,0,1,0,0,0,0,0,0,0,0,1,-32768,32767,1,-1,65535,32768,-1,-1 }, state);
        LinuxPad.Decode(Broker.Neutral, state);
        Assert.All(state, value => Assert.Equal(0, value));
    }
}
