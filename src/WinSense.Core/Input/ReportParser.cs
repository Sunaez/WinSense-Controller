namespace WinSense.Core.Input;

/// <summary>
/// Reads the three input reports a DualSense sends. The offsets for sticks, triggers and buttons come from the
/// prototype; the battery and mic button positions come from the layout documented by the Linux hid-playstation driver.
/// </summary>
public static class ReportParser
{
    const int UsbBattery = 53, BluetoothBattery = 54;

    // D-pad values run clockwise from up; anything above 7 means released.
    const byte Up = 1 << (int)DualSenseButton.DpadUp, Right = 1 << (int)DualSenseButton.DpadRight,
        Down = 1 << (int)DualSenseButton.DpadDown, Left = 1 << (int)DualSenseButton.DpadLeft;

    static ReadOnlySpan<byte> Dpad => [Up, Up | Right, Right, Down | Right, Down, Down | Left, Left, Up | Left, 0, 0, 0, 0, 0, 0, 0, 0];

    /// <summary>False if this isn't an input report we understand, which the caller should simply ignore.</summary>
    /// <param name="report">Exactly the bytes received, starting with the report ID.</param>
    public static bool TryParse(ReadOnlySpan<byte> report, bool bluetooth, out DualSenseState state, out Battery battery)
    {
        state = default;
        battery = Battery.Unknown;
        if (report.IsEmpty) return false;

        int sticks, triggers, buttons, batteryAt = int.MaxValue;
        bool basic = false;
        if (!bluetooth && report[0] == 0x01 && report.Length >= 11)
        {
            sticks = 1; triggers = 5; buttons = 8; batteryAt = UsbBattery;
        }
        else if (bluetooth && report[0] == 0x31 && report.Length >= 12)
        {
            sticks = 2; triggers = 6; buttons = 9; batteryAt = BluetoothBattery;
        }
        else if (bluetooth && report[0] == 0x01 && report.Length >= 10)
        {
            sticks = 1; triggers = 8; buttons = 5; basic = true;
        }
        else
        {
            return false;
        }

        state.LeftX = report[sticks];
        state.LeftY = report[sticks + 1];
        state.RightX = report[sticks + 2];
        state.RightY = report[sticks + 3];
        state.LeftTrigger = report[triggers];
        state.RightTrigger = report[triggers + 1];

        int a = report[buttons], b = report[buttons + 1], c = report[buttons + 2];
        uint pressed = Dpad[a & 0x0F];
        pressed |= Bit(a, 0x10, DualSenseButton.Square);
        pressed |= Bit(a, 0x20, DualSenseButton.Cross);
        pressed |= Bit(a, 0x40, DualSenseButton.Circle);
        pressed |= Bit(a, 0x80, DualSenseButton.Triangle);
        pressed |= Bit(b, 0x01, DualSenseButton.L1);
        pressed |= Bit(b, 0x02, DualSenseButton.R1);
        pressed |= Bit(b, 0x10, DualSenseButton.Create);
        pressed |= Bit(b, 0x20, DualSenseButton.Options);
        pressed |= Bit(b, 0x40, DualSenseButton.L3);
        pressed |= Bit(b, 0x80, DualSenseButton.R3);
        pressed |= Bit(c, 0x01, DualSenseButton.PS);
        pressed |= Bit(c, 0x02, DualSenseButton.Touchpad);
        // In the basic report the rest of this byte is a counter, not buttons.
        if (!basic) pressed |= Bit(c, 0x04, DualSenseButton.Mic);
        state.Buttons = pressed;

        if (report.Length > batteryAt) battery = Battery.FromStatusByte(report[batteryAt]);
        return true;
    }

    static uint Bit(int value, int mask, DualSenseButton button) => (value & mask) != 0 ? 1u << (int)button : 0;
}
