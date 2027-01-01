using System.Diagnostics;

sealed class Wayland : IDesktopInput
{
    readonly Process portal;
    readonly object writeLock = new();
    bool closed;
    public Stream Output => portal.StandardOutput.BaseStream;

    public Wayland(Settings settings)
    {
        var start = new ProcessStartInfo("/usr/bin/python3")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            ArgumentList = { Path.Combine(AppContext.BaseDirectory, "wayland.py"),
                settings.Height.ToString(), settings.Fps.ToString(), settings.Target.ToString() }
        };
        portal = Process.Start(start) ?? throw new IOException("RemoteDesktop portal");
    }

    void Send(string message)
    {
        // Input and the encoder's rate changes share a line-based pipe.
        lock (writeLock)
        {
            if (closed) return;
            try { portal.StandardInput.WriteLine(message); }
            catch (IOException) { /* Permission was revoked. */ }
        }
    }

    public void Button(byte code, bool down)
    {
        int pressed = down ? 1 : 0;
        if (code < 3)
            Send($"button {272 + code} {pressed}");
        else
        {
            uint symbol = LinuxInput.Symbol(code);
            if (symbol != 0) Send($"key {symbol} {pressed}");
        }
    }

    public void Move(int x, int y, bool relative) =>
        Send(relative ? $"move {(short)x} {(short)y}" : $"absolute {x} {y}");

    public void Bitrate(int mbps) => Send($"bitrate {Math.Clamp(mbps, 2, 30)}");

    public void Scroll(bool up) => Send(up ? "scroll -1" : "scroll 1");

    public void Dispose()
    {
        lock (writeLock)
        {
            if (closed) return;
            closed = true;
            try { portal.StandardInput.Close(); }
            catch (IOException) { }
        }
        try
        {
            if (!portal.WaitForExit(500))
            {
                portal.Kill();
                portal.WaitForExit(2000);
            }
        }
        finally { portal.Dispose(); }
    }
}
