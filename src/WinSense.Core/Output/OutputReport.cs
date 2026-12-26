namespace WinSense.Core.Output;

/// <summary>Builds the reports sent to the DualSense for rumble and the light bar.</summary>
public static class OutputReport
{
    const int BluetoothSize = 78, CrcAt = 74;

    /// <summary>The number of bytes to send, given the output report length Windows gives for the device.</summary>
    public static int Length(int deviceOutputLength, bool bluetooth) => Math.Max(deviceOutputLength, bluetooth ? BluetoothSize : 48);

    /// <summary>Sets both motors and leaves everything else on the controller as it is.</summary>
    /// <param name="sequence">Goes up by one for each Bluetooth report and wraps at 16.</param>
    public static void WriteRumble(Span<byte> report, bool bluetooth, ref int sequence, byte big, byte small)
    {
        Span<byte> body = Begin(report, bluetooth);
        body[0] = 0x03; // standard rumble on
        body[2] = small;
        body[3] = big;
        End(report, bluetooth, ref sequence);
    }

    /// <summary>Stops the controller's own start-up light animation, which otherwise hides a colour set over Bluetooth.</summary>
    public static void WriteLightBarRelease(Span<byte> report, bool bluetooth, ref int sequence)
    {
        Span<byte> body = Begin(report, bluetooth);
        body[38] = 0x02;
        body[41] = 0x02;
        End(report, bluetooth, ref sequence);
    }

    /// <summary>Sets the light bar colour and leaves the motors as they are.</summary>
    public static void WriteLightBar(Span<byte> report, bool bluetooth, ref int sequence, byte red, byte green, byte blue)
    {
        Span<byte> body = Begin(report, bluetooth);
        body[1] = 0x04;
        body[44] = red;
        body[45] = green;
        body[46] = blue;
        End(report, bluetooth, ref sequence);
    }

    // The part that is the same for USB and Bluetooth.
    static Span<byte> Begin(Span<byte> report, bool bluetooth)
    {
        report.Clear();
        report[0] = bluetooth ? (byte)0x31 : (byte)0x02;
        return report[(bluetooth ? 3 : 1)..];
    }

    static void End(Span<byte> report, bool bluetooth, ref int sequence)
    {
        if (!bluetooth) return;
        report[1] = (byte)(sequence << 4);
        report[2] = 0x10;
        sequence = (sequence + 1) & 15;
        BitConverter.TryWriteBytes(report[CrcAt..], Crc(report[..CrcAt]));
    }

    /// <summary>Standard CRC-32 over the 0xA2 Bluetooth output header followed by the report.</summary>
    public static uint Crc(ReadOnlySpan<byte> data)
    {
        uint crc = Step(0xFFFFFFFF, 0xA2);
        foreach (byte value in data) crc = Step(crc, value);
        return ~crc;
    }

    static uint Step(uint crc, byte value)
    {
        crc ^= value;
        for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        return crc;
    }

    /// <summary>Scales a motor or colour value. 100% leaves it unchanged, and a value that was on stays on unless the scale is 0.</summary>
    public static byte Scale(byte value, int percent) => (byte)((value * Math.Clamp(percent, 0, 100) + 99) / 100);
}
