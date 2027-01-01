// SDL gamepads remain on the SDL event thread. XInput polling can run while
// the video driver is blocked in Present. Serialize rumble, polling and release.
sealed class PadSampler : IDisposable
{
    readonly Controller controller;
    readonly ControlWriter output;
    readonly object gate = new();
    readonly Thread? thread;
    bool armed, closed;

    public PadSampler(bool xinput, ControlWriter output)
    {
        this.output = output;
        controller = new Controller(xinput);
        if (!xinput) return;
        thread = new Thread(Run) { IsBackground = true, Name = "Xbox controller" };
        thread.Start();
    }

    void Run()
    {
        lock (gate)
        {
            while (!closed)
            {
                if (armed)
                {
                    try { Poll(Environment.TickCount64); }
                    catch (IOException) { return; } // The socket was aborted.
                }
                Monitor.Wait(gate, armed ? 4 : Timeout.Infinite);
            }
        }
    }
    void Poll(long now)
    {
        if (controller.Poll(now) is byte[] packet) output.Send(packet.ToArray());
    }
    public void Pump(long now)
    {
        if (thread == null && armed) Poll(now);
    }
    public void Rumble(int value)
    {
        lock (gate) if (armed) controller.Rumble(value);
    }
    public void Arm(bool value)
    {
        lock (gate)
        {
            armed = value;
            if (!armed) controller.Release();
            Monitor.PulseAll(gate);
        }
    }
    public void Dispose()
    {
        lock (gate) { closed = true; Monitor.PulseAll(gate); }
        thread?.Join();
        controller.Dispose();
    }
}
