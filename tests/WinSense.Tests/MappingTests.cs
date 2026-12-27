using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Output;

namespace WinSense.Tests;

public class MappingTests
{
    static PadState Pressed(params PadButton[] buttons)
    {
        var s = new PadState { LeftX = 128, LeftY = 128, RightX = 128, RightY = 128 };
        foreach (PadButton b in buttons)
        {
            if (b == PadButton.L2) s.LeftTrigger = 255;
            else if (b == PadButton.R2) s.RightTrigger = 255;
            else s.Buttons |= 1u << (int)b;
        }
        return s;
    }

    static Settings Remap(params (PadButton From, XboxButton To)[] changes)
    {
        var buttons = Settings.StandardButtons();
        foreach (var (from, to) in changes) buttons[from] = to;
        return new Settings { Buttons = buttons };
    }

    [Fact]
    public void Every_button_can_become_every_xbox_button()
    {
        foreach (PadButton from in Enum.GetValues<PadButton>())
            foreach (XboxButton to in Enum.GetValues<XboxButton>())
            {
                XboxState x = new InputProfile(Remap((from, to))).Map(Pressed(from));
                Assert.Equal((XboxState.BitFor(to), to == XboxButton.LeftTrigger ? 255 : 0, to == XboxButton.RightTrigger ? 255 : 0), (x.Buttons, x.LeftTrigger, x.RightTrigger));
            }
    }

    [Fact]
    public void Triggers_can_be_swapped_and_stay_gradual()
    {
        var swapped = new InputProfile(Remap((PadButton.L2, XboxButton.RightTrigger), (PadButton.R2, XboxButton.LeftTrigger)) with { LeftTriggerDeadZone = 20 });
        XboxState x = swapped.Map(new PadState { LeftTrigger = 40, RightTrigger = 77 });
        Assert.Equal((77, 0), (x.LeftTrigger, x.RightTrigger)); // the dead zone stays with L2
        for (int raw = 0; raw < 256; raw++) Assert.Equal(DeadZone.Trigger((byte)raw, 20), swapped.Map(new PadState { LeftTrigger = (byte)raw }).RightTrigger);
    }

    [Fact]
    public void A_button_and_a_trigger_for_the_same_thing_do_not_cancel_each_other()
    {
        var profile = new InputProfile(Remap((PadButton.L1, XboxButton.LeftTrigger), (PadButton.R2, XboxButton.LeftTrigger)));
        Assert.Equal(90, profile.Map(new PadState { LeftTrigger = 30, RightTrigger = 90 }).LeftTrigger);
        PadState both = Pressed(PadButton.L1);
        both.LeftTrigger = 30;
        Assert.Equal((255, 0, 0), (profile.Map(both).LeftTrigger, profile.Map(both).RightTrigger, profile.Map(both).Buttons));
        // Two buttons for the same one also work together.
        var twice = new InputProfile(Remap((PadButton.BackLeft, XboxButton.A), (PadButton.R2, XboxButton.A)));
        Assert.Equal(0x1000, twice.Map(Pressed(PadButton.Cross, PadButton.BackLeft, PadButton.R2)).Buttons);
    }

    [Theory]
    [InlineData(0, 100), InlineData(20, 100), InlineData(0, 40)]
    public void A_trigger_that_acts_as_a_button_is_pressed_half_way_and_does_not_flutter(int zone, int full)
    {
        var profile = new InputProfile(Remap((PadButton.R2, XboxButton.B)) with { RightTriggerDeadZone = zone, TriggerFullPress = full });
        uint held = 0;
        bool Down(int raw) => profile.Map(new PadState { RightTrigger = (byte)raw }, ref held).Buttons == 0x2000;
        int first = Enumerable.Range(0, 256).First(Down);
        double half = (zone + full) / 2.0 * 2.55;
        Assert.InRange(first, half - 2, half + 2);
        for (int i = 0; i < 50; i++) Assert.True(Down(first - i % 3)); // a finger that isn't quite still
        Assert.False(Down((int)(zone * 2.55)));
        for (int raw = 0; raw < first; raw++) Assert.False(Down(raw));
        Assert.Equal(0, profile.Map(new PadState { RightTrigger = 255 }).RightTrigger);
    }

    [Fact]
    public void Swapped_buttons_do_not_affect_the_others()
    {
        var profile = new InputProfile(Remap((PadButton.Cross, XboxButton.B), (PadButton.Circle, XboxButton.A)));
        Assert.Equal(0x2000, profile.Map(Pressed(PadButton.Cross)).Buttons);
        Assert.Equal(0x1000, profile.Map(Pressed(PadButton.Circle)).Buttons);
        Assert.Equal(0x3000 | 0x0100, profile.Map(Pressed(PadButton.Cross, PadButton.Circle, PadButton.L1)).Buttons);
    }

    [Fact]
    public void Xbox_button_bits_are_all_different()
    {
        ushort[] bits = [.. Enum.GetValues<XboxButton>().Where(b => b is not (XboxButton.None or XboxButton.LeftTrigger or XboxButton.RightTrigger)).Select(XboxState.BitFor)];
        Assert.All(bits, b => Assert.Equal(1, System.Numerics.BitOperations.PopCount(b)));
        Assert.Equal(bits.Length, bits.Distinct().Count());
        Assert.Equal(0, XboxState.BitFor(XboxButton.None));
    }

    [Fact]
    public void The_standard_profile_ignores_settings()
    {
        var odd = new InputProfile(Remap((PadButton.Cross, XboxButton.None)) with { LeftStickDeadZone = 50 });
        Assert.Equal(0, odd.Map(Pressed(PadButton.Cross)).Buttons);
        Assert.Equal(0x1000, InputProfile.Standard.Map(Pressed(PadButton.Cross)).Buttons);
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
        var s = new PadState { LeftX = 140, LeftY = 128, RightX = 140, RightY = 128, LeftTrigger = 20, RightTrigger = 20 };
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
        byte[] report = Reports.Make(Kind.Bluetooth, r2: 255, a: 0xF1, b: 0xFF, c: 0xF7);
        var profile = new InputProfile(Remap((PadButton.R2, XboxButton.A), (PadButton.BackLeft, XboxButton.LeftTrigger)) with { LeftStickDeadZone = 10, RightTriggerDeadZone = 5 });
        int sum = 0;
        for (int pass = 0; pass < 2; pass++) // the first pass lets the code compile
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10_000; i++)
            {
                ReportParser.TryParse(report, PadModel.DualSenseEdge, true, out PadState s, out _);
                sum += profile.Map(s).Buttons;
            }
            if (pass == 1) Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
        }
        Assert.NotEqual(0, sum);
    }

    [Fact]
    public void Sticks_can_be_inverted_and_swapped_without_losing_range()
    {
        var up = new PadState { LeftX = 200, LeftY = 0, RightX = 128, RightY = 255 };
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

    [Theory]
    [InlineData(0), InlineData(20)]
    public void A_circular_stick_reaches_equally_far_everywhere_and_is_raw_inside(int zone)
    {
        var raw = new InputProfile(new PadSettings { LeftStickDeadZone = zone });
        var circular = new InputProfile(new PadSettings { LeftStickDeadZone = zone, LeftStickCircular = true });
        for (int x = 0; x < 256; x += 3)
            for (int y = 0; y < 256; y += 3)
            {
                var s = new PadState { LeftX = (byte)x, LeftY = (byte)y, RightX = 255, RightY = 0 };
                XboxState a = raw.Map(s), b = circular.Map(s);
                double before = Math.Sqrt(Math.Pow(a.LeftX + 0.5, 2) + Math.Pow(a.LeftY + 0.5, 2)), after = Math.Sqrt(Math.Pow(b.LeftX + 0.5, 2) + Math.Pow(b.LeftY + 0.5, 2));
                if (before <= 32767.5) Assert.Equal(a, b);
                else
                {
                    Assert.InRange(after, 32765, 32769);
                    Assert.Equal(Math.Atan2(a.LeftY + 0.5, a.LeftX + 0.5), Math.Atan2(b.LeftY + 0.5, b.LeftX + 0.5), 0.001); // the same direction
                }
                Assert.Equal((32767, 32767), (b.RightX, b.RightY)); // the other stick keeps its corners
            }
        // Straight pushes still reach the very end, and a flipped stick stays round.
        Assert.Equal((-32768, 32767), (circular.Map(new PadState { LeftX = 0, LeftY = 128 }).LeftX, circular.Map(new PadState { LeftX = 255, LeftY = 128 }).LeftX));
        XboxState corner = new InputProfile(new PadSettings { RightStickCircular = true, InvertRightStick = true }).Map(new PadState { RightX = 255, RightY = 0 });
        Assert.InRange(corner.RightX, 23168, 23172);
        Assert.InRange(corner.RightY, -23172, -23168);
    }
}
