using System.Runtime.InteropServices;
using static System.Buffers.Binary.BinaryPrimitives;

sealed class Controller : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct State { public uint Sequence; public XboxReport Pad; }
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("xinput1_4.dll")] static extern uint XInputGetState(uint index, out State state);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("xinput1_4.dll")] static extern uint XInputSetState(uint index, ref uint motors);
    [DllImport("SDL2")] static extern int SDL_InitSubSystem(uint flags);
    [DllImport("SDL2")] static extern int SDL_NumJoysticks();
    [DllImport("SDL2")] static extern int SDL_IsGameController(int index);
    [DllImport("SDL2")] static extern nint SDL_GameControllerOpen(int index);
    [DllImport("SDL2")] static extern void SDL_GameControllerClose(nint pad);
    [DllImport("SDL2")] static extern int SDL_GameControllerGetAttached(nint pad);
    [DllImport("SDL2")] static extern byte SDL_GameControllerGetButton(nint pad, int button);
    [DllImport("SDL2")] static extern short SDL_GameControllerGetAxis(nint pad, int axis);
    [DllImport("SDL2")] static extern int SDL_GameControllerRumble(nint pad, ushort low, ushort high, uint duration);
    readonly bool xinput;
    nint pad;
    uint index = 4, seq;
    long scan, poll, refresh, stopMotors;
    bool active;
    readonly byte[] packet = new byte[28];
    readonly byte[] previous = new byte[16];
    static readonly ushort[] Buttons = [4096,8192,16384,32768,32,0,16,64,128,256,512,1,2,4,8];

    public Controller(bool useXInput)
    {
        xinput = useXInput;
        if (xinput && !OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Use --pad on Linux");
        // Fail on the caller's error path before starting the sampler thread.
        // Do not read button state until the player explicitly arms input.
        if (xinput)
            NativeLibrary.Free(NativeLibrary.Load("xinput1_4.dll", typeof(Controller).Assembly, DllImportSearchPath.System32));
        if (!xinput && SDL_InitSubSystem(0x2000) != 0) throw new IOException("SDL controller init");
        packet[0] = 1;
        packet[1] = 3;
    }

    bool Read(long now, out XboxReport report)
    {
        report = default;
        if (xinput)
        {
            if (index == 4 && now >= scan)
            {
                scan = now + 500;
                for (uint i = 0; i < 4; i++)
                    if (XInputGetState(i, out _) == 0) { index = i; break; }
            }
            if (index == 4) return false;
            if (XInputGetState(index, out var state) != 0) { index = 4; return false; }
            report = state.Pad;
            return true;
        }
        if (pad != 0 && SDL_GameControllerGetAttached(pad) == 0)
        {
            SDL_GameControllerClose(pad);
            pad = 0;
            return false;
        }
        if (pad == 0 && now >= scan)
        {
            scan = now + 500;
            for (int i = 0; i < SDL_NumJoysticks() && pad == 0; i++)
                if (SDL_IsGameController(i) != 0) pad = SDL_GameControllerOpen(i);
        }
        if (pad == 0) return false;
        for (int i = 0; i < Buttons.Length; i++)
            if (SDL_GameControllerGetButton(pad, i) != 0) report.Buttons |= Buttons[i];
        short Axis(int i) => SDL_GameControllerGetAxis(pad, i);
        report.LX = Axis(0); report.LY = (short)Math.Min(32767, -Axis(1));
        report.RX = Axis(2); report.RY = (short)Math.Min(32767, -Axis(3));
        report.LT = (byte)(Math.Max(0,(int)Axis(4)) >> 7);
        report.RT = (byte)(Math.Max(0,(int)Axis(5)) >> 7);
        return true;
    }

    public byte[]? Poll(long now)
    {
        if (stopMotors != 0 && now >= stopMotors) Rumble(0);
        if (now < poll) return null;
        poll = now + 5;
        bool found = Read(now, out var report);
        if (!found && !active) return null;
        active = found;
        var data = packet.AsSpan(12);
        report.Encode(data);
        if (found && now < refresh && data.SequenceEqual(previous)) return null;
        data.CopyTo(previous);
        refresh = now + 50;
        WriteUInt32LittleEndian(packet.AsSpan(4), ++seq);
        WriteUInt32LittleEndian(packet.AsSpan(8), (uint)now);
        return packet; // The sampler snapshots this before queuing a send.
    }

    public void Rumble(int value)
    {
        if (!active && value != 0) return;
        ushort low = (ushort)((value & 255) * 257), high = (ushort)(((value >> 8) & 255) * 257);
        stopMotors = value == 0 ? 0 : Environment.TickCount64 + 300;
        if (index < 4)
        {
            uint motors = low | ((uint)high << 16);
            XInputSetState(index, ref motors);
        }
        if (pad != 0) SDL_GameControllerRumble(pad, low, high, 300);
    }

    public void Release() { Rumble(0); active = false; refresh = 0; }
    public void Dispose()
    {
        Release();
        if (pad != 0) SDL_GameControllerClose(pad);
    }
}
