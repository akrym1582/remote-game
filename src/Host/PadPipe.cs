using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

// Only this separate local command needs device access. It never starts Kestrel.
[SupportedOSPlatform("windows")]
sealed class PadPipe : IGamepadBackend
{
    const string Name = "RemoteGame.Pad.v1";
    readonly NamedPipeClientStream pipe = new(".", Name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
    public bool Ready => pipe.IsConnected;
    public PadPipe()
    {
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
    public static async Task Serve(string user)
    {
        var sid = new SecurityIdentifier(user);
        if (!sid.IsAccountSid() || sid.Translate(typeof(NTAccount)) is not NTAccount)
            throw new ArgumentException("Operator SID required");
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        acl.AddAccessRule(new(sid, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        using var hid = new Hid();
        if (!hid.Ready)
            throw new IOException("HID unavailable");
        using var server = NamedPipeServerStreamAcl.Create(Name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 256, 16, acl);
        while (hid.Ready)
        {
            await server.WaitForConnectionAsync();
            try
            {
                hid.Write(Broker.Neutral);
                server.WriteByte(1);
                var p = new byte[16];
                int count = 0;
                long start = Environment.TickCount64;
                while (hid.Ready)
                {
                    await server.ReadExactlyAsync(p);
                    if (Environment.TickCount64 - start >= 1000)
                    {
                        start = Environment.TickCount64;
                        count = 0;
                    }
                    if (++count > 160 || p[0] != 1 || p[15] > 8)
                        break;
                    hid.Write(p);
                }
            }
            catch (IOException) { }
            finally { hid.Write(Broker.Neutral); server.Disconnect(); }
        }
    }
}
