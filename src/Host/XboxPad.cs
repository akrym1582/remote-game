using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

// The managed client talks to an existing bus. Never install a driver here.
sealed class XboxPad : IGamepadBackend
{
    readonly ViGEmClient client;
    readonly IXbox360Controller target;
    readonly Action<int> rumble;
    public bool Ready { get; private set; }

    public static IGamepadBackend Select(string? mode, Func<IGamepadBackend> xbox, Func<IGamepadBackend> hid)
    {
        if (mode == "1") return xbox();
        if (mode is not (null or "" or "auto")) return hid();
        try { return xbox(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return hid(); }
    }

    public XboxPad(Action<int> rumble)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            throw new PlatformNotSupportedException();
        this.rumble = rumble;
        client = new ViGEmClient();
        try
        {
            target = client.CreateXbox360Controller();
            target.AutoSubmitReport = false;
            target.FeedbackReceived += Feedback;
            target.Connect();
            Ready = true;
        }
        catch { client.Dispose(); throw; }
    }

    void Feedback(object sender, Xbox360FeedbackReceivedEventArgs e) =>
        rumble(e.LargeMotor | (e.SmallMotor << 8));

    public void Write(byte[] report)
    {
        var state = XboxReport.Decode(report);
        target.SetButtonsFull(state.Buttons);
        target.LeftTrigger = state.LT;
        target.RightTrigger = state.RT;
        target.LeftThumbX = state.LX;
        target.LeftThumbY = state.LY;
        target.RightThumbX = state.RX;
        target.RightThumbY = state.RY;
        try { target.SubmitReport(); }
        catch (Exception ex) { throw new IOException("Virtual Xbox disconnected", ex); }
    }

    public void Dispose()
    {
        if (!Ready) return;
        Ready = false;
        try
        {
            target.FeedbackReceived -= Feedback;
            target.Disconnect();
        }
        catch (Exception ex) { throw new IOException("Virtual Xbox disconnect failed", ex); }
        finally { client.Dispose(); }
    }
}
