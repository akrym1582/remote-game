using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

[SupportedOSPlatform("windows")]
static class PadServer
{
    public static async Task Serve(string user, string pipeName, Func<IGamepadBackend> create, CancellationToken stop = default)
    {
        var sid = new SecurityIdentifier(user);
        if (!sid.IsAccountSid() || sid.Translate(typeof(NTAccount)) is not NTAccount)
            throw new ArgumentException("Operator SID required");
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        acl.AddAccessRule(new(sid, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        using var server = NamedPipeServerStreamAcl.Create(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 256, 16, acl);
        stop.ThrowIfCancellationRequested();
        using var hid = create();
        if (!hid.Ready)
            throw new IOException("HID unavailable");
        while (hid.Ready && !stop.IsCancellationRequested)
        {
            await server.WaitForConnectionAsync(stop);
            try
            {
                hid.Write(PadProtocol.Neutral);
                server.WriteByte(1);
                await PadProtocol.Receive(server, hid, pipeName == PadProtocol.MaestroPipe ? 500 : 160, stop: stop);
            }
            catch (IOException) { }
            finally { server.Disconnect(); }
        }
    }
}
