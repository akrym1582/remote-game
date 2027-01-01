public interface IGamepadBackend : IDisposable
{
    bool Ready { get; }
    string Name { get; }
    bool SupportsRumble => false;
    void Write(byte[] report);
}

static class PadProtocol
{
    public const string MaestroPipe = "RemoteGame.HIDMaestro.v1";
    public static byte[] Neutral => [1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 8];

    public static async Task Receive(Stream stream, IGamepadBackend pad, int limit, int idleMs = 1000, CancellationToken stop = default)
    {
        var report = new byte[16];
        int count = 0, offset = 0;
        long start = Environment.TickCount64;
        bool active = false;
        try
        {
            while (pad.Ready && !stop.IsCancellationRequested)
            {
                // Keep partial frames intact when the host stalls.
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                if (active) timeout.CancelAfter(idleMs);
                do
                {
                    int n;
                    try { n = await stream.ReadAsync(report.AsMemory(offset), timeout.Token); }
                    catch (OperationCanceledException) when (timeout.IsCancellationRequested && !stop.IsCancellationRequested)
                    {
                        pad.Write(Neutral);
                        active = false;
                        break;
                    }
                    if (n == 0) return;
                    offset += n;
                } while (offset < report.Length);
                if (offset < report.Length) continue;
                offset = 0;
                if (Environment.TickCount64 - start >= 1000)
                {
                    start = Environment.TickCount64;
                    count = 0;
                }
                if (++count > limit || report[0] != 1 || report[15] > 8) return;
                pad.Write(report);
                active = !report.AsSpan().SequenceEqual(Neutral);
            }
        }
        finally { pad.Write(Neutral); }
    }
}
