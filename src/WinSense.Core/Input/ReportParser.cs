namespace WinSense.Core.Input;

/// <summary>
/// Reads the input reports a DualSense or DualShock 4 sends. For the DualSense, the offsets for sticks, triggers and
/// buttons come from the prototype. Everything else comes from the layouts documented by the Linux hid-playstation driver, and
/// for the extra buttons of the Edge from SDL.
/// </summary>
public static class ReportParser
{
    // D-pad values run clockwise from up; anything above 7 means released.
    const byte Up = 1 << (int)PadButton.DpadUp, Right = 1 << (int)PadButton.DpadRight,
        Down = 1 << (int)PadButton.DpadDown, Left = 1 << (int)PadButton.DpadLeft;

    static ReadOnlySpan<byte> Dpad => [Up, Up | Right, Right, Down | Right, Down, Down | Left, Left, Up | Left, 0, 0, 0, 0, 0, 0, 0, 0];

    /// <summary>False if this isn't an input report we understand, which the caller should simply ignore.</summary>
    /// <param name="report">Exactly the bytes received, starting with the report ID.</param>
    public static bool TryParse(ReadOnlySpan<byte> report, PadModel model, bool bluetooth, out PadState state, out Battery battery)
    {
        state = default;
        battery = Battery.Unknown;
        if (report.IsEmpty) return false;

        bool ds4 = model == PadModel.DualShock4, basic = bluetooth && report[0] == 0x01;
        int sticks, buttons, triggers, batteryAt, needed;
        switch (report[0], bluetooth, ds4)
        {
            case (0x01, false, false): (sticks, triggers, buttons, batteryAt, needed) = (1, 5, 8, 53, 11); break;
            case (0x31, true, false): (sticks, triggers, buttons, batteryAt, needed) = (2, 6, 9, 54, 12); break;
            case (0x01, false, true): (sticks, buttons, triggers, batteryAt, needed) = (1, 5, 8, 30, 10); break;
            case (0x11, true, true): (sticks, buttons, triggers, batteryAt, needed) = (3, 7, 10, 32, 12); break;
            // The basic Bluetooth report, which is the same for both and has no battery level.
            case (0x01, true, _): (sticks, buttons, triggers, batteryAt, needed) = (1, 5, 8, int.MaxValue, 10); break;
            default: return false;
        }
        if (report.Length < needed) return false;

        state.LeftX = report[sticks];
        state.LeftY = report[sticks + 1];
        state.RightX = report[sticks + 2];
        state.RightY = report[sticks + 3];
        state.LeftTrigger = report[triggers];
        state.RightTrigger = report[triggers + 1];

        int a = report[buttons], b = report[buttons + 1], c = report[buttons + 2];
        uint pressed = Dpad[a & 0x0F];
        pressed |= Bit(a, 0x10, PadButton.Square);
        pressed |= Bit(a, 0x20, PadButton.Cross);
        pressed |= Bit(a, 0x40, PadButton.Circle);
        pressed |= Bit(a, 0x80, PadButton.Triangle);
        pressed |= Bit(b, 0x01, PadButton.L1);
        pressed |= Bit(b, 0x02, PadButton.R1);
        pressed |= Bit(b, 0x10, PadButton.Create);
        pressed |= Bit(b, 0x20, PadButton.Options);
        pressed |= Bit(b, 0x40, PadButton.L3);
        pressed |= Bit(b, 0x80, PadButton.R3);
        pressed |= Bit(c, 0x01, PadButton.PS);
        if ((c & 0x02) != 0) pressed |= ds4 || basic ? 1u << (int)PadButton.Touchpad : TouchpadSide(report, sticks + 32);
        // In the basic report and on a DualShock 4 the rest of this byte is a counter, not buttons.
        if (!ds4 && !basic) pressed |= Bit(c, 0x04, PadButton.Mic);
        if (model == PadModel.DualSenseEdge && !basic)
        {
            pressed |= Bit(c, 0x10, PadButton.FnLeft);
            pressed |= Bit(c, 0x20, PadButton.FnRight);
            pressed |= Bit(c, 0x40, PadButton.BackLeft);
            pressed |= Bit(c, 0x80, PadButton.BackRight);
        }
        state.Buttons = pressed;

        if (report.Length > batteryAt) battery = ds4 ? Battery.FromDualShock4(report[batteryAt]) : Battery.FromDualSense(report[batteryAt]);
        return true;
    }

    // Two fingers, 4 bytes each: the top bit of the first byte is set when it isn't touching, then comes the position
    // from the left in 12 bits, up to 1919.
    static uint TouchpadSide(ReadOnlySpan<byte> report, int at)
    {
        const int middle = 1920 / 2;
        uint sides = 0;
        for (int i = at; i <= at + 4 && i + 4 <= report.Length; i += 4)
        {
            if ((report[i] & 0x80) != 0) continue;
            int x = report[i + 1] | (report[i + 2] & 0x0F) << 8;
            sides |= 1u << (int)(x < middle ? PadButton.TouchpadLeft : PadButton.TouchpadRight);
        }
        return sides != 0 ? sides : 1u << (int)PadButton.Touchpad;
    }

    static uint Bit(int value, int mask, PadButton button) => (value & mask) != 0 ? 1u << (int)button : 0;
}
