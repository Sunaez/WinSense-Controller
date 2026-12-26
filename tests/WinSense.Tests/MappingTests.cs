using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Output;

namespace WinSense.Tests;

public class MappingTests
{
    static DualSenseState Pressed(params DualSenseButton[] buttons)
    {
        var s = new DualSenseState { LeftX = 128, LeftY = 128, RightX = 128, RightY = 128 };
        foreach (DualSenseButton b in buttons) s.Buttons |= 1u << (int)b;
        return s;
    }

    static Settings Remap(params (DualSenseButton From, XboxButton To)[] changes)
    {
        var buttons = Settings.StandardButtons();
        foreach (var (from, to) in changes) buttons[from] = to;
        return new Settings { Buttons = buttons };
    }

    [Fact]
    public void Every_button_can_become_every_xbox_button()
    {
        foreach (DualSenseButton from in Enum.GetValues<DualSenseButton>())
            foreach (XboxButton to in Enum.GetValues<XboxButton>())
                Assert.Equal(XboxState.BitFor(to), new InputProfile(Remap((from, to))).Map(Pressed(from)).Buttons);
    }

    [Fact]
    public void Swapped_buttons_do_not_affect_the_others()
    {
        var profile = new InputProfile(Remap((DualSenseButton.Cross, XboxButton.B), (DualSenseButton.Circle, XboxButton.A)));
        Assert.Equal(0x2000, profile.Map(Pressed(DualSenseButton.Cross)).Buttons);
        Assert.Equal(0x1000, profile.Map(Pressed(DualSenseButton.Circle)).Buttons);
        Assert.Equal(0x3000 | 0x0100, profile.Map(Pressed(DualSenseButton.Cross, DualSenseButton.Circle, DualSenseButton.L1)).Buttons);
    }

    [Fact]
    public void Xbox_button_bits_are_all_different()
    {
        ushort[] bits = [.. Enum.GetValues<XboxButton>().Where(b => b != XboxButton.None).Select(XboxState.BitFor)];
        Assert.All(bits, b => Assert.Equal(1, System.Numerics.BitOperations.PopCount(b)));
        Assert.Equal(bits.Length, bits.Distinct().Count());
        Assert.Equal(0, XboxState.BitFor(XboxButton.None));
    }

    [Fact]
    public void The_standard_profile_ignores_settings()
    {
        var odd = new InputProfile(Remap((DualSenseButton.Cross, XboxButton.None)) with { LeftStickDeadZone = 50 });
        Assert.Equal(0, odd.Map(Pressed(DualSenseButton.Cross)).Buttons);
        Assert.Equal(0x1000, InputProfile.Standard.Map(Pressed(DualSenseButton.Cross)).Buttons);
    }

    [Theory]
    [InlineData(1), InlineData(10), InlineData(25), InlineData(50)]
    public void Stick_dead_zone_centres_small_movements_and_keeps_full_range(int percent)
    {
        DeadZone.Stick(128, 128, percent, out short x, out short y);
        Assert.Equal((0, 0), (x, y));

        DeadZone.Stick(0, 128, percent, out x, out _);
        Assert.Equal(-32768, x);
        DeadZone.Stick(255, 128, percent, out x, out _);
        Assert.Equal(32767, x);
        DeadZone.Stick(128, 0, percent, out _, out y);
        Assert.Equal(32767, y);
        DeadZone.Stick(128, 255, percent, out _, out y);
        Assert.Equal(-32768, y);

        // Moving outwards never makes the output go backwards.
        short last = 0;
        for (int raw = 128; raw < 256; raw++)
        {
            DeadZone.Stick((byte)raw, 128, percent, out x, out _);
            Assert.True(x >= last);
            last = x;
        }
    }

    [Fact]
    public void Stick_dead_zone_edge_is_where_the_setting_says()
    {
        // 20% of 127.5 is 25.5, so 25 steps from the centre is inside and 27 is outside.
        DeadZone.Stick(127 + 25, 127, 20, out short inside, out _);
        DeadZone.Stick(128 + 27, 127, 20, out short outside, out _);
        Assert.Equal(0, inside);
        Assert.InRange(outside, 1, 1500);
    }

    [Fact]
    public void A_tiny_dead_zone_is_close_to_none_everywhere_including_corners()
    {
        for (int rx = 0; rx < 256; rx += 5)
            for (int ry = 0; ry < 256; ry += 5)
            {
                DeadZone.Stick((byte)rx, (byte)ry, 0, out short x0, out short y0);
                DeadZone.Stick((byte)rx, (byte)ry, 1, out short x1, out short y1);
                Assert.InRange(x1 - x0, -400, 400);
                Assert.InRange(y1 - y0, -400, 400);
            }
    }

    [Fact]
    public void Each_dead_zone_setting_reaches_the_right_control()
    {
        var s = new DualSenseState { LeftX = 140, LeftY = 128, RightX = 140, RightY = 128, LeftTrigger = 20, RightTrigger = 20 };
        XboxState none = new InputProfile(new Settings()).Map(s);

        XboxState x = new InputProfile(new Settings { LeftStickDeadZone = 20 }).Map(s);
        Assert.Equal((0, none.RightX, 20, 20), ((int)x.LeftX, x.RightX, (int)x.LeftTrigger, (int)x.RightTrigger));
        x = new InputProfile(new Settings { RightStickDeadZone = 20 }).Map(s);
        Assert.Equal((none.LeftX, 0, 20, 20), (x.LeftX, (int)x.RightX, (int)x.LeftTrigger, (int)x.RightTrigger));
        x = new InputProfile(new Settings { LeftTriggerDeadZone = 20 }).Map(s);
        Assert.Equal((none.LeftX, none.RightX, 0, 20), (x.LeftX, x.RightX, (int)x.LeftTrigger, (int)x.RightTrigger));
        x = new InputProfile(new Settings { RightTriggerDeadZone = 20 }).Map(s);
        Assert.Equal((none.LeftX, none.RightX, 20, 0), (x.LeftX, x.RightX, (int)x.LeftTrigger, (int)x.RightTrigger));
    }

    [Theory]
    [InlineData(0), InlineData(10), InlineData(50)]
    public void Trigger_dead_zone_keeps_full_range(int percent)
    {
        Assert.Equal(0, DeadZone.Trigger(0, percent));
        Assert.Equal(255, DeadZone.Trigger(255, percent));
        Assert.Equal(percent == 0 ? 25 : 0, DeadZone.Trigger(25, percent));
        for (int raw = 1; raw < 256; raw++)
            Assert.True(DeadZone.Trigger((byte)raw, percent) >= DeadZone.Trigger((byte)(raw - 1), percent));
    }

    [Fact]
    public void Mapping_allocates_nothing()
    {
        byte[] report = Reports.Make(Kind.Bluetooth, a: 0xF1, b: 0xFF, c: 7);
        var profile = new InputProfile(new Settings { LeftStickDeadZone = 10, RightTriggerDeadZone = 5 });
        int sum = 0;
        for (int pass = 0; pass < 2; pass++) // the first pass lets the code compile
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10_000; i++)
            {
                ReportParser.TryParse(report, true, out DualSenseState s, out _);
                sum += profile.Map(s).Buttons;
            }
            if (pass == 1) Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
        }
        Assert.NotEqual(0, sum);
    }

    [Fact]
    public void Sticks_can_be_inverted_and_swapped_without_losing_range()
    {
        var up = new DualSenseState { LeftX = 200, LeftY = 0, RightX = 128, RightY = 255 };
        XboxState normal = InputProfile.Standard.Map(up);
        XboxState inverted = new InputProfile(new Settings { InvertLeftStick = true }).Map(up);
        Assert.Equal((32767, -32768), ((int)normal.LeftY, (int)inverted.LeftY));
        Assert.Equal((normal.LeftX, normal.RightY), (inverted.LeftX, inverted.RightY));
        Assert.Equal(32767, new InputProfile(new Settings { InvertRightStick = true }).Map(up).RightY);
        XboxState swapped = new InputProfile(new Settings { SwapSticks = true }).Map(up);
        Assert.Equal((normal.RightX, normal.RightY, normal.LeftX, normal.LeftY), (swapped.LeftX, swapped.LeftY, swapped.RightX, swapped.RightY));
    }

    [Theory]
    [InlineData(0, 10), InlineData(0, 50), InlineData(20, 50), InlineData(50, 10), InlineData(50, 100)]
    public void A_hair_trigger_is_full_early_and_never_goes_backwards(int zone, int full)
    {
        int reached = (int)Math.Ceiling(Math.Max(full, zone + 5) * 2.55);
        Assert.Equal(255, DeadZone.Trigger((byte)Math.Min(reached, 255), zone, full));
        Assert.Equal(0, DeadZone.Trigger((byte)(zone * 2.55), zone, full));
        for (int raw = 1; raw < 256; raw++)
            Assert.True(DeadZone.Trigger((byte)raw, zone, full) >= DeadZone.Trigger((byte)(raw - 1), zone, full));
    }
}
