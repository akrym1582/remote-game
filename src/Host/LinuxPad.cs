using System.Runtime.InteropServices;
using static System.Buffers.Binary.BinaryPrimitives;

public sealed class LinuxPad : IGamepadBackend
{
    const string Library = "libevdev.so.2";
    [DllImport(Library)] static extern nint libevdev_new();
    [DllImport(Library)] static extern void libevdev_free(nint dev);
    [DllImport(Library)] static extern void libevdev_set_name(nint dev, string name);
    [DllImport(Library)] static extern int libevdev_enable_event_code(nint dev, uint type, uint code, nint data);
    [DllImport(Library)] static extern int libevdev_uinput_create_from_device(nint dev, int fd, out nint pad);
    [DllImport(Library)] static extern int libevdev_uinput_write_event(nint pad, uint type, uint code, int value);
    [DllImport(Library)] static extern void libevdev_uinput_destroy(nint pad);

    // Linux input-event-codes.h: south/east/west/north, shoulders, triggers, select/start, sticks.
    static readonly uint[] Buttons = [304, 305, 308, 307, 310, 311, 312, 313, 314, 315, 317, 318];
    static readonly uint[] Axes = [0, 1, 3, 4, 2, 5, 16, 17];
    const uint Key = 1, Abs = 3;
    nint handle;
    readonly int[] previous = new int[20];
    readonly int[] values = new int[20];
    public string Name => "uinput";
    public bool Ready => handle != 0;

    public LinuxPad()
    {
        if (Environment.GetEnvironmentVariable("RemoteGamePad") != "1") return;
        var dev = libevdev_new();
        if (dev == 0) throw new IOException("libevdev");
        try
        {
            libevdev_set_name(dev, "Remote Game Virtual Controller");
            foreach (uint button in Buttons)
                Check(libevdev_enable_event_code(dev, Key, button, 0));
            foreach (uint axis in Axes)
            {
                var (min, max) = axis switch { 2 or 5 => (0, 65535), 16 or 17 => (-1, 1), _ => (-32768, 32767) };
                // struct input_absinfo: value, min, max, fuzz, flat, resolution.
                var info = GCHandle.Alloc(new int[] { 0, min, max, 0, 0, 0 }, GCHandleType.Pinned);
                try { Check(libevdev_enable_event_code(dev, Abs, axis, info.AddrOfPinnedObject())); }
                finally { info.Free(); }
            }
            Check(libevdev_uinput_create_from_device(dev, -2, out handle));
        }
        finally { libevdev_free(dev); }
    }

    static void Check(int result)
    {
        if (result < 0) throw new IOException("Virtual controller requires writable /dev/uinput");
    }

    public static void Decode(ReadOnlySpan<byte> report, Span<int> state)
    {
        if (report.Length != 16 || report[0] != 1 || report[15] > 8)
            throw new InvalidDataException();
        int mask = ReadUInt16LittleEndian(report[1..]);
        for (int i = 0; i < 12; i++) state[i] = (mask >> i) & 1;
        for (int i = 0; i < 4; i++) state[12 + i] = ReadInt16LittleEndian(report[(3 + i * 2)..]);
        state[16] = ReadUInt16LittleEndian(report[11..]);
        state[17] = ReadUInt16LittleEndian(report[13..]);
        state[18] = report[15] switch { 1 or 2 or 3 => 1, 5 or 6 or 7 => -1, _ => 0 };
        state[19] = report[15] switch { 7 or 0 or 1 => -1, 3 or 4 or 5 => 1, _ => 0 };
    }

    public void Write(byte[] report)
    {
        if (!Ready) return;
        Decode(report, values);
        if (values.AsSpan().SequenceEqual(previous)) return;
        for (int i = 0; i < values.Length; i++)
        {
            if (values[i] == previous[i]) continue;
            bool button = i < Buttons.Length;
            if (libevdev_uinput_write_event(handle, button ? Key : Abs,
                button ? Buttons[i] : Axes[i - Buttons.Length], values[i]) < 0)
            {
                Dispose();
                return;
            }
        }
        if (libevdev_uinput_write_event(handle, 0, 0, 0) < 0)
            Dispose();
        values.CopyTo(previous, 0);
    }

    public void Dispose()
    {
        if (Ready) libevdev_uinput_destroy(handle);
        handle = 0;
    }
}
