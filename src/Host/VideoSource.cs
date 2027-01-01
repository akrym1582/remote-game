// Each backend guarantees two alternating packet slots. The first remains valid
// until the caller starts a third read. No uncompressed frames cross this boundary.
sealed class VideoSource(IDesktopInput? desktop) : IDisposable
{
    Capture? windows;
    X11Grab? native;
    LinuxCapture? pipe;
    Settings? active;
    bool fallback;
    public bool Pull => pipe == null;
    public string Device { get; private set; } = "N/A";
    public double? CaptureMs => windows?.CaptureMs ?? native?.CaptureMs;
    public double? EncodeMs => windows?.EncodeMs ?? native?.EncodeMs;

    public async ValueTask<(Memory<byte> Packet, bool Key)> Read(Settings plan, bool key, bool interactive, CancellationToken token)
    {
        if (desktop == null)
        {
            if (windows == null || active?.Height != plan.Height)
            {
                windows?.Dispose();
                windows = null;
                windows = new Capture(plan);
                Device = windows.Device;
                key = true;
            }
            active = plan;
            return (windows.NextPacket(key, plan.Target, interactive), windows.Key);
        }
        if (desktop is LinuxInput && !fallback && LinuxHost.Encoder == "auto" && File.Exists(X11Grab.PathName))
        {
            try
            {
                native ??= new X11Grab();
                Device = "X11 XDamage / libx264";
                var frame = await native.Next(plan, key, interactive, token);
                active = plan;
                return frame;
            }
            catch (Exception e) when (active == null && (e is IOException or System.ComponentModel.Win32Exception))
            {
                native?.Dispose();
                native = null;
                fallback = true; // Older FFmpeg ABI or display without XDamage / MIT-SHM.
            }
        }
        if (desktop is Wayland portal)
        {
            if (active != null && active.Target != plan.Target) portal.Bitrate(plan.Target);
            Device = "Wayland / x264enc";
        }
        else if (active != plan)
        {
            pipe?.Dispose();
            pipe = null;
            Device = LinuxHost.Encoder switch
            {
                "nvenc" => "X11 / NVENC", "vaapi" => "X11 / VAAPI", _ => "X11 / libx264"
            };
        }
        pipe ??= new LinuxCapture(plan, desktop);
        active = plan;
        return await pipe.Next(token);
    }

    // Reuse the discarded packet's slot, leaving the in-flight slot untouched.
    public void RecycleDropped() => pipe!.SwapSlots();

    public void Dispose()
    {
        windows?.Dispose();
        native?.Dispose();
        pipe?.Dispose();
    }
}
