using HIDMaestro;
using System.Runtime.InteropServices;
using System.Security.Principal;
using static System.Buffers.Binary.BinaryPrimitives;
[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0.26100")]

if (args is ["--self-test"])
{
    MaestroPad.TestMapping();
    return 0;
}
if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100) || RuntimeInformation.ProcessArchitecture != Architecture.X64 ||
    args.Length is not (2 or 3) || args[1] != "--allow-driver-changes" ||
    !new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
{
    Console.Error.WriteLine("Windows build 26100+ x64 administrator required. MaestroBroker <operator SID> --allow-driver-changes (SDK may sign, install or update drivers)");
    return 1;
}
using var lifetime = new CancellationTokenSource();
using var host = args.Length == 3 ? System.Diagnostics.Process.GetProcessById(int.Parse(args[2])) : null;
if (host != null)
{
    host.Exited += (_, _) => lifetime.Cancel();
    host.EnableRaisingEvents = true;
    if (host.HasExited) return 1;
}
try { await PadServer.Serve(args[0], PadProtocol.MaestroPipe, () => new MaestroPad(), lifetime.Token); }
catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
return 0;

sealed class MaestroPad : IGamepadBackend
{
    readonly HMContext context = new(HMBackend.Umdf2);
    readonly HMController pad;
    HMGamepadState state = new() { Axes = new() };
    public string Name => "HIDMaestro";
    public bool Ready { get; private set; }

    public MaestroPad()
    {
        try
        {
            var profile = context.GetProfile("xbox-360-wired") ?? throw new IOException("Missing Xbox profile");
            pad = context.CreateController(profile, null, HMBackend.Umdf2);
            Ready = true;
        }
        catch { context.Dispose(); throw; }
    }

    static float Axis(ReadOnlySpan<byte> bytes) => (ReadInt16LittleEndian(bytes) + 32768) / 65536f;

    static void Map(ReadOnlySpan<byte> report, ref HMGamepadState value)
    {
        if (report.Length != 16 || report[0] != 1 || report[15] > 8) throw new InvalidDataException();
        int bits = ReadUInt16LittleEndian(report[1..]);
        // Bits 6 and 7 are digital trigger copies. Use the analog fields instead.
        value.Buttons = (HMButton)((bits & 63) | ((bits & 0xf00) >> 2));
        value.Hat = report[15] == 8 ? HMHat.None : (HMHat)(report[15] + 1);
        var axes = value.Axes!;
        axes[HMAxis.X] = Axis(report[3..]);
        axes[HMAxis.Y] = Axis(report[5..]);
        axes[HMAxis.Rx] = Axis(report[7..]);
        axes[HMAxis.Ry] = Axis(report[9..]);
        axes[HMAxis.Vx] = ReadUInt16LittleEndian(report[11..]) / 65535f;
        axes[HMAxis.Vy] = ReadUInt16LittleEndian(report[13..]) / 65535f;
    }

    public void Write(byte[] report)
    {
        Map(report, ref state);
        pad.SubmitState(in state);
    }

    public void Dispose()
    {
        Ready = false;
        try { pad.Dispose(); }
        finally { context.Dispose(); }
    }

    public static void TestMapping()
    {
        var value = new HMGamepadState { Axes = new() };
        Map(Convert.FromHexString("01D102640038FFD4FE90018080FFFF01"), ref value);
        if (value.Buttons != (HMButton.A | HMButton.LeftBumper | HMButton.Start) ||
            value.Hat != HMHat.NorthEast || value.Axes![HMAxis.X] <= .5f || value.Axes![HMAxis.Y] >= .5f ||
            value.Axes![HMAxis.Rx] >= .5f || value.Axes![HMAxis.Ry] <= .5f ||
            value.Axes![HMAxis.Vx] != 128 / 255f || value.Axes![HMAxis.Vy] != 1) throw new InvalidDataException();
        Map(PadProtocol.Neutral, ref value);
        if (value.Buttons != HMButton.None || value.Hat != HMHat.None ||
            value.Axes!.Any(pair => pair.Value != (pair.Key is HMAxis.Vx or HMAxis.Vy ? 0 : .5f)))
            throw new InvalidDataException();
    }
}
