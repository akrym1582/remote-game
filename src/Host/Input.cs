using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using static System.Buffers.Binary.BinaryPrimitives;

public interface IGamepadBackend : IDisposable
{
    bool Ready
    {
        get;
    }
    void Write(byte[] report);
}
public sealed class Hid : IGamepadBackend
{
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateFile(string name, uint access, int share, nint attr, int disposition, int flags, nint template);
    [DllImport("kernel32")] static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] data, int size, nint output, int len, out int result, nint asyncPtr);
    readonly SafeFileHandle h = CreateFile(@"\\.\RemoteGame", 0x40000000, 0, 0, 3, 0, 0);
    public bool Ready => !h.IsInvalid && !h.IsClosed;
    public void Write(byte[] report)
    {
        if (Ready && !DeviceIoControl(h, 0x22a000, report, 16, 0, 0, out _, 0))
            h.Dispose();
    }
    public void Dispose() => h.Dispose();
}
public sealed class Broker : IDisposable
{
    readonly IGamepadBackend pad;
    readonly int timeout;
    readonly IDesktopInput? desktop;
    public Broker(IGamepadBackend pad, int timeout = 250) : this(pad, timeout, null) { }
    internal Broker(IGamepadBackend pad, int timeout, IDesktopInput? desktop)
    {
        this.pad = pad;
        this.timeout = timeout;
        this.desktop = desktop;
    }
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct Input
    {
        [FieldOffset(0)] public uint type;
        [FieldOffset(8)] public ushort key;
        [FieldOffset(8)] public int x;
        [FieldOffset(12)] public int y;
        [FieldOffset(12)] public uint keyFlags;
        [FieldOffset(16)] public int wheel;
        [FieldOffset(20)] public uint flags;
    }
    [DllImport("user32")] static extern uint SendInput(uint count, ref Input value, int size);
    static void Inject(Input i) => SendInput(1, ref i, 40);
    readonly HashSet<byte> held = [];
    readonly object gate = new();
    uint last;
    long seen, padSeen;
    bool padActive;
    internal bool PadActive { get { lock (gate) return padActive; } }
    bool closed, armed;
    int rate;
    long window;
    public bool Ready => pad.Ready;
    internal string Backend => !Ready ? "none" : pad is XboxPad ? "Xbox 360" : "HID";
    public static byte[] Neutral => [1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 8];
    public void Handle(ReadOnlySpan<byte> p, bool padOnly = false)
    {
        lock (gate)
        {
            if (closed)
                return;
            long now = Environment.TickCount64;
            if (now - window >= 1000)
            {
                window = now;
                rate = 0;
            }
            if (++rate > 500 || p.Length < 2 || p[0] != 1 || padOnly && p[1] != 3)
                throw new InvalidDataException();
            switch (p[1])
            {
                case 0 when p.Length == 2:
                    Release();
                    return;
                case 1 when p.Length == 2:
                    armed = true;
                    break;
                case 3 when p.Length == 28 && p[2] == 0 && p[3] == 0 && p[12] == 1 && p[27] <= 8:
                    uint seq = ReadUInt32LittleEndian(p[4..]);
                    if (!armed || unchecked((int)(seq - last)) <= 0)
                        return;
                    last = seq;
                    padSeen = now;
                    padActive = true;
                    pad.Write(p[12..].ToArray());
                    break;
                case 4 when p.Length == 4 && p[2] is >= 8 and <= 222 && p[3] <= 1:
                    if (!armed)
                        return;
                    if (p[3] == 1 ? held.Add(p[2]) : held.Remove(p[2]))
                        Button(p[2], p[3] == 1);
                    break;
                case 5 when p.Length == 4 && p[2] < 3 && p[3] <= 1:
                    if (!armed)
                        return;
                    if (p[3] == 1 ? held.Add(p[2]) : held.Remove(p[2]))
                        Button(p[2], p[3] == 1);
                    break;
                case 6 when p.Length == 7 && p[2] <= 1:
                    if (!armed)
                        return;
                    int x = ReadUInt16LittleEndian(p[3..]), y = ReadUInt16LittleEndian(p[5..]);
                    if (desktop != null)
                    {
                        desktop.Move(x, y, p[2] != 0);
                        break;
                    }
                    Inject(p[2] == 0 ? new()
                    {
                        x = x,
                        y = y,
                        flags = 0x8001
                    } : new()
                    {
                        x = (short)x,
                        y = (short)y,
                        flags = 1
                    });
                    break;
                case 7 when p.Length == 3 && p[2] <= 1:
                    if (armed && desktop != null)
                        desktop.Scroll(p[2] == 1);
                    else if (armed)
                        Inject(new()
                        {
                            flags = 2048,
                            wheel = p[2] == 1 ? 120 : -120
                        });
                    break;
                default:
                    throw new InvalidDataException();
            }
            seen = now;
        }
    }
    void Button(byte b, bool down)
    {
        if (desktop != null)
            desktop.Button(b, down);
        else if (b < 3)
            Inject(new()
            {
                flags = (down ? 2u : 4u) << (b == 1 ? 4 : b == 2 ? 2 : 0)
            });
        else
            Inject(new()
            {
                type = 1,
                key = b,
                keyFlags = (down ? 0u : 2u) | (b is >= 33 and <= 46 ? 1u : 0u)
            });
    }
    public void Tick() => Tick(Environment.TickCount64);
    internal void Tick(long now)
    {
        lock (gate)
        {
            if (armed && now - seen >= timeout) Release();
            else if (padActive && now - padSeen >= timeout)
            {
                padActive = false;
                pad.Write(Neutral);
            }
        }
    }
    void Release()
    {
        armed = false;
        padActive = false;
        foreach (var b in held)
            Button(b, false);
        held.Clear();
        pad.Write(Neutral);
    }
    public void Dispose()
    {
        lock (gate)
        {
            if (closed)
                return;
            closed = true;
            try { Release(); }
            finally
            {
                pad.Dispose();
                desktop?.Dispose();
            }
        }
    }
}
