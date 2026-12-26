// Copied from prototype/DualSense-Xbox-Setup.bat (lines 345-395 and 535-566), which is known to work on the real
// controller. It is the yardstick for the new code, so don't tidy or "fix" it. The only changes are marked CHANGED.
#nullable disable
namespace WinSense.Tests;

static class Prototype
{
    public struct PadState // CHANGED: public
    {
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short LeftX, LeftY, RightX, RightY;

        static readonly ushort[] Dpad = { 0x1, 0x9, 0x8, 0xA, 0x2, 0x6, 0x4, 0x5 }; // clockwise from up

        public bool Same(PadState o)
        {
            return Buttons == o.Buttons && LeftTrigger == o.LeftTrigger && RightTrigger == o.RightTrigger
                && LeftX == o.LeftX && LeftY == o.LeftY && RightX == o.RightX && RightY == o.RightY;
        }

        public static bool Parse(byte[] r, int count, bool bluetooth, out PadState s)
        {
            s = new PadState();
            int sticks, triggers, buttons;
            if (!bluetooth && r[0] == 0x01 && count >= 11) { sticks = 1; triggers = 5; buttons = 8; }
            else if (bluetooth && r[0] == 0x31 && count >= 12) { sticks = 2; triggers = 6; buttons = 9; }
            else if (bluetooth && r[0] == 0x01 && count >= 10) { sticks = 1; triggers = 8; buttons = 5; } // basic mode
            else return false;

            s.LeftX = Axis(r[sticks]);
            s.LeftY = AxisFlipped(r[sticks + 1]);
            s.RightX = Axis(r[sticks + 2]);
            s.RightY = AxisFlipped(r[sticks + 3]);
            s.LeftTrigger = r[triggers];
            s.RightTrigger = r[triggers + 1];

            int a = r[buttons], b = r[buttons + 1], c = r[buttons + 2], x = 0;
            if ((a & 0x0F) < 8) x |= Dpad[a & 0x0F];
            if ((a & 0x10) != 0) x |= 0x4000; // Square    -> X
            if ((a & 0x20) != 0) x |= 0x1000; // Cross     -> A
            if ((a & 0x40) != 0) x |= 0x2000; // Circle    -> B
            if ((a & 0x80) != 0) x |= 0x8000; // Triangle  -> Y
            if ((b & 0x01) != 0) x |= 0x0100; // L1        -> LB
            if ((b & 0x02) != 0) x |= 0x0200; // R1        -> RB
            if ((b & 0x10) != 0) x |= 0x0020; // Create    -> View
            if ((b & 0x20) != 0) x |= 0x0010; // Options   -> Menu
            if ((b & 0x40) != 0) x |= 0x0040; // L3
            if ((b & 0x80) != 0) x |= 0x0080; // R3
            if ((c & 0x01) != 0) x |= 0x0400; // PS        -> Xbox button
            if ((c & 0x02) != 0) x |= 0x0020; // Touchpad click -> View
            s.Buttons = (ushort)x;
            return true;
        }

        static short Axis(byte v) { return (short)(v * 257 - 32768); }
        static short AxisFlipped(byte v) { return (short)(32767 - v * 257); }
    }

    public static int sequence; // CHANGED: was a field of Session

    public static byte[] SendRumble(bool bluetooth, int outputLength, byte big, byte small)
    {
        byte[] p = new byte[Math.Max(outputLength, bluetooth ? 78 : 48)];
        int start = bluetooth ? 3 : 1;
        p[0] = (byte)(bluetooth ? 0x31 : 0x02);
        p[start] = 0x03;         // standard rumble on
        p[start + 2] = small;
        p[start + 3] = big;
        if (bluetooth)
        {
            p[1] = (byte)(sequence << 4);
            p[2] = 0x10;
            sequence = (sequence + 1) & 15;
            BitConverter.GetBytes(Crc(p, 74)).CopyTo(p, 74);
        }
        return p; // CHANGED: returned instead of written
    }

    // Standard CRC-32 over the 0xA2 Bluetooth output header followed by the report.
    public static uint Crc(byte[] data, int length)
    {
        uint crc = Step(0xFFFFFFFF, 0xA2);
        for (int i = 0; i < length; i++) crc = Step(crc, data[i]);
        return ~crc;
    }

    static uint Step(uint crc, byte value)
    {
        crc ^= value;
        for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        return crc;
    }
}
