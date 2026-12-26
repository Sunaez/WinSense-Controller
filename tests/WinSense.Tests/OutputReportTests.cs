using WinSense.Core.Input;
using WinSense.Core.Output;

namespace WinSense.Tests;

public class OutputReportTests
{
    [Theory]
    [InlineData(false, 48), InlineData(false, 64), InlineData(false, 0)]
    [InlineData(true, 78), InlineData(true, 547), InlineData(true, 0)]
    public void Rumble_reports_are_byte_for_byte_the_prototypes(bool bluetooth, int deviceLength)
    {
        Prototype.sequence = 0;
        int sequence = 0;
        for (int i = 0; i < 300; i++)
        {
            byte big = (byte)(i * 7), small = (byte)(i * 13);
            byte[] expected = Prototype.SendRumble(bluetooth, deviceLength, big, small);
            byte[] actual = new byte[OutputReport.Length(PadModel.DualSense, deviceLength, bluetooth)];
            Array.Fill(actual, (byte)0xEE); // old contents must not leak through
            OutputReport.WriteRumble(actual, PadModel.DualSense, bluetooth, ref sequence, big, small);
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void Crc_matches_the_prototype_and_a_known_value()
    {
        byte[] data = new byte[74];
        new Random(5).NextBytes(data);
        Assert.Equal(Prototype.Crc(data, data.Length), OutputReport.Crc(data));

        // Python: zlib.crc32(b"\xA2123456789")
        Assert.Equal(0x63DA9F12u, OutputReport.Crc("123456789"u8));
    }

    [Fact]
    public void Light_bar_reports_leave_the_motors_alone()
    {
        int sequence = 3;
        byte[] usb = new byte[48], bt = new byte[78];
        OutputReport.WriteLightBar(usb, PadModel.DualSense, false, ref sequence, 10, 20, 30);
        Assert.Equal(3, sequence);
        Assert.Equal((0x02, 0, 0x04), (usb[0], usb[1], usb[2]));
        Assert.Equal([10, 20, 30], usb[45..48]);
        Assert.Equal(5, usb.Count(b => b != 0));

        OutputReport.WriteLightBar(bt, PadModel.DualSense, true, ref sequence, 10, 20, 30);
        Assert.Equal(4, sequence);
        Assert.Equal((0x31, 0x30, 0x10, 0, 0x04), (bt[0], bt[1], bt[2], bt[3], bt[4]));
        Assert.Equal([10, 20, 30], bt[47..50]);
        Assert.Equal(OutputReport.Crc(bt.AsSpan(0, 74)), BitConverter.ToUInt32(bt, 74));

        OutputReport.WriteLightBarRelease(bt, true, ref sequence);
        Assert.Equal((0, 0, 0x02, 0x02), (bt[3], bt[4], bt[3 + 38], bt[3 + 41]));
    }

    [Fact]
    public void Rumble_strength_scales_without_losing_weak_effects()
    {
        for (int v = 0; v < 256; v++)
        {
            Assert.Equal(v, OutputReport.Scale((byte)v, 100));
            Assert.Equal(0, OutputReport.Scale((byte)v, 0));
        }
        Assert.Equal(128, OutputReport.Scale(255, 50));
        Assert.Equal(1, OutputReport.Scale(1, 10));
        Assert.Equal(0, OutputReport.Scale(0, 50));
    }

    [Fact]
    public void Dualshock_4_rumble_and_light_bar_only_touch_their_own_part()
    {
        int sequence = 0;
        Assert.Equal((32, 78, 547), (OutputReport.Length(PadModel.DualShock4, 32, false), OutputReport.Length(PadModel.DualShock4, 0, true), OutputReport.Length(PadModel.DualShock4, 547, true)));
        byte[] usb = new byte[32], bt = new byte[547];
        Array.Fill(usb, (byte)0xEE);
        Array.Fill(bt, (byte)0xEE);

        OutputReport.WriteRumble(usb, PadModel.DualShock4, false, ref sequence, big: 200, small: 100);
        Assert.Equal([0x05, 0x01, 0, 0, 100, 200], usb[..6]);
        Assert.All(usb[6..], b => Assert.Equal(0, b));
        OutputReport.WriteLightBar(usb, PadModel.DualShock4, false, ref sequence, 10, 20, 30);
        Assert.Equal([0x05, 0x02, 0, 0, 0, 0, 10, 20, 30], usb[..9]);
        Assert.All(usb[9..], b => Assert.Equal(0, b));

        OutputReport.WriteRumble(bt, PadModel.DualShock4, true, ref sequence, big: 200, small: 100);
        Assert.Equal([0x11, 0xC0, 0, 0x01, 0, 0, 100, 200, 0], bt[..9]);
        Assert.Equal(Prototype.Crc(bt, 74), BitConverter.ToUInt32(bt, 74));
        OutputReport.WriteLightBar(bt, PadModel.DualShock4, true, ref sequence, 10, 20, 30);
        Assert.Equal([0x11, 0xC0, 0, 0x02, 0, 0, 0, 0, 10, 20, 30, 0], bt[..12]);
        Assert.Equal(Prototype.Crc(bt, 74), BitConverter.ToUInt32(bt, 74));
        Assert.All(bt[78..], b => Assert.Equal(0, b));
        Assert.Equal(0, sequence);
    }

    [Fact]
    public void Each_number_has_its_own_lights()
    {
        int sequence = 0;
        byte[] usb = new byte[48];
        var seen = new List<byte>();
        for (int n = 1; n <= 4; n++)
        {
            OutputReport.WriteNumber(usb, false, ref sequence, n);
            Assert.Equal((0x02, 0, 0x10), (usb[0], usb[1], usb[2]));
            Assert.Equal(3, usb.Count(b => b != 0));
            Assert.Equal(n, System.Numerics.BitOperations.PopCount(usb[1 + 43]));
            seen.Add(usb[1 + 43]);
        }
        Assert.Equal(4, seen.Distinct().Count());
    }
}
