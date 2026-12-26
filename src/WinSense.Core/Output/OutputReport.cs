using WinSense.Core.Input;

namespace WinSense.Core.Output;

/// <summary>
/// Builds the reports sent to the controller for rumble and lights. Each one only names what it changes, so everything
/// else on the controller stays as it is. The layouts are documented by the Linux hid-playstation driver.
/// </summary>
public static class OutputReport
{
    const int BluetoothSize = 78, CrcAt = 74;

    /// <summary>The number of bytes to send, given the output report length Windows gives for the device.</summary>
    public static int Length(PadModel model, int deviceOutputLength, bool bluetooth) =>
        Math.Max(deviceOutputLength, bluetooth ? BluetoothSize : model == PadModel.DualShock4 ? 32 : 48);

    /// <summary>Sets both motors.</summary>
    /// <param name="sequence">Goes up by one for each Bluetooth report and wraps at 16.</param>
    public static void WriteRumble(Span<byte> report, PadModel model, bool bluetooth, ref int sequence, byte big, byte small)
    {
        Span<byte> body = Begin(report, model, bluetooth);
        if (model == PadModel.DualShock4)
        {
            body[0] = 0x01;
            body[3] = small;
            body[4] = big;
        }
        else
        {
            body[0] = 0x03; // standard rumble on
            body[2] = small;
            body[3] = big;
        }
        End(report, model, bluetooth, ref sequence);
    }

    /// <summary>DualSense only: stops its own start-up light animation, which otherwise hides a colour set over Bluetooth.</summary>
    public static void WriteLightBarRelease(Span<byte> report, bool bluetooth, ref int sequence)
    {
        Span<byte> body = Begin(report, PadModel.DualSense, bluetooth);
        body[38] = 0x02;
        body[41] = 0x02;
        End(report, PadModel.DualSense, bluetooth, ref sequence);
    }

    /// <summary>Sets the light bar colour.</summary>
    public static void WriteLightBar(Span<byte> report, PadModel model, bool bluetooth, ref int sequence, byte red, byte green, byte blue)
    {
        Span<byte> body = Begin(report, model, bluetooth);
        int colour = 44;
        if (model == PadModel.DualShock4)
        {
            body[0] = 0x02;
            colour = 5;
        }
        else
        {
            body[1] = 0x04;
        }
        body[colour] = red;
        body[colour + 1] = green;
        body[colour + 2] = blue;
        End(report, model, bluetooth, ref sequence);
    }

    /// <summary>DualSense only: shows a controller number, 1 to 4, on the five small lights below the touchpad.</summary>
    public static void WriteNumber(Span<byte> report, bool bluetooth, ref int sequence, int number)
    {
        Span<byte> body = Begin(report, PadModel.DualSense, bluetooth);
        body[1] = 0x10;
        body[43] = number switch { 1 => 0b00100, 2 => 0b01010, 3 => 0b10101, _ => 0b11011 };
        End(report, PadModel.DualSense, bluetooth, ref sequence);
    }

    // The part that is the same for USB and Bluetooth.
    static Span<byte> Begin(Span<byte> report, PadModel model, bool bluetooth)
    {
        report.Clear();
        bool ds4 = model == PadModel.DualShock4;
        report[0] = bluetooth ? (ds4 ? (byte)0x11 : (byte)0x31) : (ds4 ? (byte)0x05 : (byte)0x02);
        return report[(bluetooth ? 3 : 1)..];
    }

    static void End(Span<byte> report, PadModel model, bool bluetooth, ref int sequence)
    {
        if (!bluetooth) return;
        if (model == PadModel.DualShock4)
        {
            report[1] = 0xC0; // "has data" and "has a checksum"; the rest would change how often it reports
        }
        else
        {
            report[1] = (byte)(sequence << 4);
            report[2] = 0x10;
            sequence = (sequence + 1) & 15;
        }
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
