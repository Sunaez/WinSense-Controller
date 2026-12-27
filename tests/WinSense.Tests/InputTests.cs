using WinSense.Core.Input;
using WinSense.Core.Output;

namespace WinSense.Tests;

public class InputTests
{
    public static TheoryData<Kind> Kinds => [Kind.Usb, Kind.Bluetooth, Kind.BluetoothBasic];

    static XboxState New(byte[] report, bool bluetooth, out bool ok)
    {
        ok = ReportParser.TryParse(report, PadModel.DualSense, bluetooth, out PadState s, out _);
        return ok ? InputProfile.Standard.Map(s) : default;
    }

    static void AssertSameAsPrototype(byte[] report, bool bluetooth)
    {
        bool expectedOk = Prototype.PadState.Parse(report, report.Length, bluetooth, out Prototype.PadState e);
        XboxState actual = New(report, bluetooth, out bool ok);
        Assert.Equal(expectedOk, ok);
        if (!ok) return;
        var expected = new XboxState
        {
            Buttons = e.Buttons, LeftTrigger = e.LeftTrigger, RightTrigger = e.RightTrigger,
            LeftX = e.LeftX, LeftY = e.LeftY, RightX = e.RightX, RightY = e.RightY,
        };
        Assert.Equal(expected, actual);
    }

    [Theory, MemberData(nameof(Kinds))]
    public void Every_combination_of_buttons_matches_the_prototype(Kind kind)
    {
        for (int a = 0; a < 256; a++)
            for (int b = 0; b < 256; b++)
                AssertSameAsPrototype(Reports.Make(kind, a: (byte)a, b: (byte)b, c: (byte)(a ^ b)), Reports.IsBluetooth(kind));
    }

    [Theory, MemberData(nameof(Kinds))]
    public void Random_reports_match_the_prototype(Kind kind)
    {
        var random = new Random(1234);
        for (int i = 0; i < 100_000; i++)
        {
            byte[] report = Reports.Make(kind);
            random.NextBytes(report.AsSpan(1));
            AssertSameAsPrototype(report, Reports.IsBluetooth(kind));
        }
    }

    [Fact]
    public void Short_or_unknown_reports_are_refused_in_the_same_cases_as_the_prototype()
    {
        foreach (bool bluetooth in new[] { false, true })
            foreach (byte id in new byte[] { 0x00, 0x01, 0x02, 0x31, 0xFF })
                for (int length = 1; length <= 78; length++)
                {
                    byte[] report = new byte[length];
                    report[0] = id;
                    AssertSameAsPrototype(report, bluetooth);
                }
        Assert.False(ReportParser.TryParse([], PadModel.DualSense, false, out _, out _));
        Assert.False(ReportParser.TryParse([], PadModel.DualSense, true, out _, out _));
    }

    [Theory, MemberData(nameof(Kinds))]
    public void Each_button_maps_to_the_right_xbox_button(Kind kind)
    {
        (byte A, byte B, byte C, int Xbox)[] cases =
        [
            (0x18, 0, 0, 0x4000), (0x28, 0, 0, 0x1000), (0x48, 0, 0, 0x2000), (0x88, 0, 0, 0x8000), // Square Cross Circle Triangle
            (8, 0x01, 0, 0x0100), (8, 0x02, 0, 0x0200), (8, 0x10, 0, 0x0020), (8, 0x20, 0, 0x0010), // L1 R1 Create Options
            (8, 0x40, 0, 0x0040), (8, 0x80, 0, 0x0080), (8, 0, 0x01, 0x0400), (8, 0, 0x02, 0x0020), // L3 R3 PS Touchpad
            (8, 0x04, 0, 0), (8, 0x08, 0, 0), (8, 0, 0x04, 0),                                      // L2 and R2 clicks, Mic
        ];
        foreach (var (a, b, c, xbox) in cases)
            Assert.Equal(xbox, New(Reports.Make(kind, a: a, b: b, c: c), Reports.IsBluetooth(kind), out _).Buttons);
    }

    [Theory, MemberData(nameof(Kinds))]
    public void Every_dpad_direction_maps_correctly(Kind kind)
    {
        const int up = 1, down = 2, left = 4, right = 8;
        int[] expected = [up, up | right, right, right | down, down, down | left, left, left | up, 0, 0, 0, 0, 0, 0, 0, 0];
        for (byte direction = 0; direction < 16; direction++)
            Assert.Equal(expected[direction], New(Reports.Make(kind, a: direction), Reports.IsBluetooth(kind), out _).Buttons);
    }

    [Theory, MemberData(nameof(Kinds))]
    public void Sticks_reach_both_ends_and_up_is_positive(Kind kind)
    {
        bool bt = Reports.IsBluetooth(kind);
        XboxState topLeft = New(Reports.Make(kind, lx: 0, ly: 0, rx: 0, ry: 0), bt, out _);
        Assert.Equal((-32768, 32767, -32768, 32767), ((int)topLeft.LeftX, (int)topLeft.LeftY, (int)topLeft.RightX, (int)topLeft.RightY));

        XboxState bottomRight = New(Reports.Make(kind, lx: 255, ly: 255, rx: 255, ry: 255), bt, out _);
        Assert.Equal((32767, -32768, 32767, -32768), ((int)bottomRight.LeftX, (int)bottomRight.LeftY, (int)bottomRight.RightX, (int)bottomRight.RightY));

        XboxState centre = New(Reports.Make(kind), bt, out _);
        Assert.InRange(centre.LeftX, -200, 200);
        Assert.InRange(centre.LeftY, -200, 200);
    }

    [Fact]
    public void Mic_button_is_read_from_full_reports_but_the_basic_counter_is_not_mistaken_for_it()
    {
        Assert.True(Reports.Parse(Kind.Usb, Reports.Make(Kind.Usb, c: 0x04)).IsPressed(PadButton.Mic));
        Assert.True(Reports.Parse(Kind.Bluetooth, Reports.Make(Kind.Bluetooth, c: 0x04)).IsPressed(PadButton.Mic));
        Assert.Equal(0u, Reports.Parse(Kind.BluetoothBasic, Reports.Make(Kind.BluetoothBasic, c: 0xFC)).Buttons);
    }

    [Theory]
    [InlineData(0x10, PadButton.FnLeft), InlineData(0x20, PadButton.FnRight), InlineData(0x40, PadButton.BackLeft), InlineData(0x80, PadButton.BackRight)]
    public void The_extra_buttons_of_an_edge_are_read_and_do_nothing_until_they_are_set(byte bit, PadButton button)
    {
        foreach (Kind kind in new[] { Kind.Usb, Kind.Bluetooth })
        {
            byte[] report = Reports.Make(kind, c: bit);
            Assert.True(ReportParser.TryParse(report, PadModel.DualSenseEdge, Reports.IsBluetooth(kind), out PadState edge, out _));
            Assert.Equal(1u << (int)button, edge.Buttons);
            Assert.Equal(InputProfile.Standard.Map(new PadState { LeftX = 128, LeftY = 128, RightX = 128, RightY = 128 }), InputProfile.Standard.Map(edge));
            Assert.Equal(0u, Reports.Parse(kind, report).Buttons); // a plain DualSense doesn't have them
        }
        // The basic report has a counter there.
        Assert.True(ReportParser.TryParse(Reports.Make(Kind.BluetoothBasic, c: 0xFC), PadModel.DualSenseEdge, true, out PadState basic, out _));
        Assert.Equal(0u, basic.Buttons);
    }

    [Fact]
    public void An_edge_is_otherwise_read_like_a_dualsense()
    {
        var random = new Random(8);
        for (int i = 0; i < 20_000; i++)
        {
            byte[] report = Reports.Make(Kind.Usb);
            random.NextBytes(report.AsSpan(1));
            report[10] &= 0x0F;
            Assert.True(ReportParser.TryParse(report, PadModel.DualSenseEdge, false, out PadState edge, out Battery level));
            Assert.Equal(Reports.Parse(Kind.Usb, report, out Battery other), edge);
            Assert.Equal(other, level);
        }
    }

    [Fact]
    public void Every_button_is_on_the_right_kinds_of_controller()
    {
        PadButton[] Missing(PadModel m) => [.. Enum.GetValues<PadButton>().Where(b => !m.Has(b))];
        Assert.Empty(Missing(PadModel.DualSenseEdge));
        Assert.Equal([PadButton.FnLeft, PadButton.FnRight, PadButton.BackLeft, PadButton.BackRight], Missing(PadModel.DualSense));
        Assert.Equal([PadButton.Mic, PadButton.TouchpadRight, PadButton.FnLeft, PadButton.FnRight, PadButton.BackLeft, PadButton.BackRight], Missing(PadModel.DualShock4));
    }

    [Theory]
    [InlineData(0x00, BatteryState.Discharging, 5)]
    [InlineData(0x07, BatteryState.Discharging, 75)]
    [InlineData(0x0A, BatteryState.Discharging, 100)]
    [InlineData(0x14, BatteryState.Charging, 45)]
    [InlineData(0x2A, BatteryState.Full, 100)]
    [InlineData(0xA0, BatteryState.Fault, 0)]
    [InlineData(0xB3, BatteryState.Fault, 0)]
    [InlineData(0xF0, BatteryState.Fault, 0)]
    [InlineData(0x55, BatteryState.Unknown, 0)]
    public void Battery_is_read_from_both_full_reports(byte status, BatteryState state, int percent)
    {
        foreach (Kind kind in new[] { Kind.Usb, Kind.Bluetooth })
        {
            Reports.Parse(kind, Reports.Make(kind, battery: status), out Battery battery);
            Assert.Equal(new Battery(state, percent), battery);
        }
    }

    [Fact]
    public void Battery_is_unknown_when_the_report_does_not_carry_it()
    {
        Reports.Parse(Kind.BluetoothBasic, Reports.Make(Kind.BluetoothBasic), out Battery basic);
        Assert.Equal(Battery.Unknown, basic);
        Assert.True(ReportParser.TryParse(new byte[] { 1, 0, 0, 0, 0, 0, 0, 0, 8, 0, 0 }, PadModel.DualSense, false, out _, out Battery shortReport));
        Assert.Equal(Battery.Unknown, shortReport);
    }

    [Fact]
    public void Idle_tracker_ignores_jitter_but_not_use()
    {
        var idle = new IdleTracker();
        PadState s = Reports.Parse(Kind.Usb, Reports.Make(Kind.Usb));
        idle.Reset(0);
        idle.Update(s, 0);
        s.LeftX += 3;
        idle.Update(s, 50_000);
        Assert.False(idle.IsIdle(1, 59_999));
        Assert.True(idle.IsIdle(1, 60_000));
        Assert.False(idle.IsIdle(0, long.MaxValue)); // 0 means never

        s.LeftX = 255;
        idle.Update(s, 60_000);
        Assert.False(idle.IsIdle(1, 119_999));
        idle.Update(s, 100_000); // held still: a stuck stick doesn't count as use
        Assert.True(idle.IsIdle(1, 120_000));

        s.Buttons = 1;
        idle.Update(s, 130_000);
        idle.Update(s, 200_000); // a held button does
        Assert.False(idle.IsIdle(1, 259_999));
    }

    [Theory]
    [InlineData(Kind.Ds4Usb), InlineData(Kind.Ds4Bluetooth), InlineData(Kind.Ds4Basic)]
    public void A_dualshock_4_gives_the_same_xbox_input_as_a_dualsense(Kind kind)
    {
        var random = new Random(7);
        for (int i = 0; i < 20_000; i++)
        {
            byte R() => (byte)random.Next(256);
            (byte lx, byte ly, byte rx, byte ry, byte l2, byte r2, byte a, byte b, byte c) = (R(), R(), R(), R(), R(), R(), R(), R(), (byte)(R() & ~4));
            PadState expected = Reports.Parse(Kind.Usb, Reports.Make(Kind.Usb, lx, ly, rx, ry, l2, r2, a, b, c));
            // Above the lowest two bits of the last byte is a counter, which must never look like the mic button.
            PadState actual = Reports.Parse(kind, Reports.Make(kind, lx, ly, rx, ry, l2, r2, a, b, (byte)(c | i << 2)));
            Assert.Equal(InputProfile.Standard.Map(expected), InputProfile.Standard.Map(actual)); // the DualSense also knows the touchpad side
            Assert.False(actual.IsPressed(PadButton.Mic));
        }
    }

    [Theory]
    [InlineData(0x00, BatteryState.Discharging, 5)]
    [InlineData(0x07, BatteryState.Discharging, 75)]
    [InlineData(0x0A, BatteryState.Discharging, 100)]
    [InlineData(0x14, BatteryState.Charging, 45)]
    [InlineData(0x1A, BatteryState.Charging, 100)]
    [InlineData(0x1B, BatteryState.Full, 100)]
    [InlineData(0x1E, BatteryState.Fault, 0)]
    [InlineData(0x1F, BatteryState.Fault, 0)]
    [InlineData(0x68, BatteryState.Discharging, 85)] // headphones plugged in
    public void Battery_of_a_dualshock_4(byte status, BatteryState state, int percent)
    {
        foreach (Kind kind in new[] { Kind.Ds4Usb, Kind.Ds4Bluetooth })
        {
            Reports.Parse(kind, Reports.Make(kind, battery: status), out Battery battery);
            Assert.Equal(new Battery(state, percent), battery);
        }
        Reports.Parse(Kind.Ds4Basic, Reports.Make(Kind.Ds4Basic, battery: status), out Battery basic);
        Assert.Equal(Battery.Unknown, basic);
    }

    [Fact]
    public void Reports_of_any_length_and_kind_never_read_too_far()
    {
        foreach (PadModel model in Enum.GetValues<PadModel>())
            foreach (bool bluetooth in new[] { false, true })
                for (int id = 0; id < 256; id++)
                    for (int length = 0; length <= 80; length++)
                    {
                        byte[] report = new byte[length];
                        if (length > 0) report[0] = (byte)id;
                        ReportParser.TryParse(report, model, bluetooth, out _, out _);
                    }
        Assert.False(ReportParser.TryParse(Reports.Make(Kind.Bluetooth), PadModel.DualShock4, true, out _, out _));
        Assert.False(ReportParser.TryParse(Reports.Make(Kind.Ds4Bluetooth), PadModel.DualSense, true, out _, out _));
    }

    [Theory]
    [InlineData(100, -1, PadButton.TouchpadLeft), InlineData(959, -1, PadButton.TouchpadLeft), InlineData(960, -1, PadButton.TouchpadRight), InlineData(1919, -1, PadButton.TouchpadRight)]
    [InlineData(-1, 1500, PadButton.TouchpadRight), InlineData(-1, -1, PadButton.Touchpad)]
    public void The_side_of_a_touchpad_press_is_read(int first, int second, PadButton expected)
    {
        foreach ((Kind kind, int at) in new[] { (Kind.Usb, 33), (Kind.Bluetooth, 34) })
        {
            byte[] report = Touch(Reports.Make(kind, c: 0x02), at, first, second);
            Assert.Equal(1u << (int)expected, Reports.Parse(kind, report).Buttons);
            report = Touch(Reports.Make(kind), at, first, second);
            Assert.Equal(0u, Reports.Parse(kind, report).Buttons); // touching isn't pressing
        }
        Assert.Equal(1u << (int)PadButton.Touchpad, Reports.Parse(Kind.BluetoothBasic, Reports.Make(Kind.BluetoothBasic, c: 0x02)).Buttons);
        Assert.Equal(1u << (int)PadButton.Touchpad, Reports.Parse(Kind.Ds4Usb, Reports.Make(Kind.Ds4Usb, c: 0x02)).Buttons);
    }

    [Fact]
    public void Sliding_during_a_touchpad_press_keeps_the_side()
    {
        PadState Press(PadButton b) => new() { Buttons = 1u << (int)b | 1 };
        PadState now = Press(PadButton.TouchpadRight);
        now.KeepTouchpadSide(Press(PadButton.TouchpadLeft));
        Assert.Equal(Press(PadButton.TouchpadLeft).Buttons, now.Buttons);
        now = Press(PadButton.TouchpadRight);
        now.KeepTouchpadSide(new PadState { Buttons = 1 });
        Assert.Equal(Press(PadButton.TouchpadRight).Buttons, now.Buttons);
        now = new PadState { Buttons = 1 };
        now.KeepTouchpadSide(Press(PadButton.TouchpadLeft));
        Assert.Equal(1u, now.Buttons);
    }

    static byte[] Touch(byte[] report, int at, params int[] fingers)
    {
        foreach (int x in fingers)
        {
            (report[at], report[at + 1], report[at + 2]) = (x < 0 ? (byte)0x80 : (byte)5, (byte)x, (byte)(0xA0 | x >> 8 & 0x0F));
            at += 4;
        }
        return report;
    }
}
