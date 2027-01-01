using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Principal;

// Only this separate local command needs device access. It never starts Kestrel.
[SupportedOSPlatform("windows")]
sealed class PadPipe : IGamepadBackend
{
    const string PipeName = "RemoteGame.Pad.v1";
    readonly NamedPipeClientStream pipe;
    public string Name { get; }
    public bool Ready => pipe.IsConnected;
    public PadPipe(bool maestro = false)
    {
        Name = maestro ? "HIDMaestro" : "HID";
        pipe = new(".", maestro ? PadProtocol.MaestroPipe : PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        try
        {
            pipe.Connect(100);
            using var timeout = new CancellationTokenSource(300);
            var ack = new byte[1];
            pipe.ReadExactlyAsync(ack, timeout.Token).AsTask().GetAwaiter().GetResult();
            if (ack[0] != 1)
                pipe.Dispose();
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or OperationCanceledException) { pipe.Dispose(); }
    }
    public void Write(byte[] report)
    {
        if (!Ready)
            return;
        try
        {
            using var timeout = new CancellationTokenSource(100);
            pipe.WriteAsync(report.AsMemory(), timeout.Token).AsTask().GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or InvalidOperationException) { pipe.Dispose(); }
    }
    public void Dispose() => pipe.Dispose();
    public static Task Serve(string user) => PadServer.Serve(user, PipeName, () => new Hid());
}
