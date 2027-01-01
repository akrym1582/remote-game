using System.Runtime.InteropServices;
using static System.Buffers.Binary.BinaryPrimitives;

// XINPUT_GAMEPAD and ViGEm XUSB_REPORT have the same 12-byte layout.
[StructLayout(LayoutKind.Sequential)]
internal struct XboxReport
{
    public ushort Buttons;
    public byte LT, RT;
    public short LX, LY, RX, RY;

    static readonly ushort[] Masks = [4096,8192,16384,32768,256,512,0,0,32,16,64,128];
    static readonly ushort[] Hats = [1,9,8,10,2,6,4,5,0];
    static short Flip(short value) => value == short.MinValue ? short.MaxValue : (short)-value;

    public static XboxReport Decode(ReadOnlySpan<byte> r)
    {
        if (r.Length != 16 || r[0] != 1 || r[15] > 8) throw new InvalidDataException();
        ushort bits = ReadUInt16LittleEndian(r[1..]), buttons = Hats[r[15]];
        for (int i = 0; i < Masks.Length; i++)
            if ((bits & (1 << i)) != 0) buttons |= Masks[i];
        return new XboxReport {
            Buttons = buttons, LT = r[12], RT = r[14],
            LX = ReadInt16LittleEndian(r[3..]), LY = Flip(ReadInt16LittleEndian(r[5..])),
            RX = ReadInt16LittleEndian(r[7..]), RY = Flip(ReadInt16LittleEndian(r[9..]))
        };
    }

    public readonly void Encode(Span<byte> r)
    {
        r[0] = 1;
        ushort bits = 0;
        for (int i = 0; i < Masks.Length; i++)
            if ((Buttons & Masks[i]) != 0) bits |= (ushort)(1 << i);
        if (LT > 127) bits |= 64;
        if (RT > 127) bits |= 128;
        WriteUInt16LittleEndian(r[1..], bits);
        WriteInt16LittleEndian(r[3..], LX);
        WriteInt16LittleEndian(r[5..], Flip(LY));
        WriteInt16LittleEndian(r[7..], RX);
        WriteInt16LittleEndian(r[9..], Flip(RY));
        WriteUInt16LittleEndian(r[11..], (ushort)(LT * 257));
        WriteUInt16LittleEndian(r[13..], (ushort)(RT * 257));
        int hat = Array.IndexOf(Hats, (ushort)(Buttons & 15));
        r[15] = (byte)(hat < 0 ? 8 : hat);
    }
}
