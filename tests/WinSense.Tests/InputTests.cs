using WinSense.Core.Input;
using WinSense.Core.Output;

namespace WinSense.Tests;

public class InputTests
{
    public static TheoryData<Kind> Kinds => [Kind.Usb, Kind.Bluetooth, Kind.BluetoothBasic];

    static XboxState New(byte[] report, bool bluetooth, out bool ok)
    {
        ok = ReportParser.TryParse(report, bluetooth, out DualSenseState s, out _);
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
        Assert.False(ReportParser.TryParse([], false, out _, out _));
        Assert.False(ReportParser.TryParse([], true, out _, out _));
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
        Assert.True(Reports.Parse(Kind.Usb, Reports.Make(Kind.Usb, c: 0x04)).IsPressed(DualSenseButton.Mic));
        Assert.True(Reports.Parse(Kind.Bluetooth, Reports.Make(Kind.Bluetooth, c: 0x04)).IsPressed(DualSenseButton.Mic));
        Assert.Equal(0u, Reports.Parse(Kind.BluetoothBasic, Reports.Make(Kind.BluetoothBasic, c: 0xFC)).Buttons);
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
        Assert.True(ReportParser.TryParse(new byte[] { 1, 0, 0, 0, 0, 0, 0, 0, 8, 0, 0 }, false, out _, out Battery shortReport));
        Assert.Equal(Battery.Unknown, shortReport);
    }

    [Fact]
    public void Idle_tracker_ignores_jitter_but_not_use()
    {
        var idle = new IdleTracker();
        DualSenseState s = Reports.Parse(Kind.Usb, Reports.Make(Kind.Usb));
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
}
