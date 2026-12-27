using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Output;

namespace WinSense.Tests;

public class TurboTests
{
    const uint Ps = 1u << (int)PadButton.PS, Cross = 1u << (int)PadButton.Cross;
    readonly Turbo turbo = new();
    long now = 1_000_000;
    uint held;

    public TurboTests() => Send();

    // One report, as the service handles it.
    XboxState Send(uint buttons = 0, byte l2 = 0, byte r2 = 0, int after = 4, InputProfile? profile = null)
    {
        profile ??= InputProfile.Standard;
        now += after;
        var s = new PadState { Buttons = buttons, LeftX = 128, LeftY = 128, RightX = 128, RightY = 128, LeftTrigger = l2, RightTrigger = r2 };
        turbo.Before(ref s, now);
        turbo.Repeat(ref s, profile, now);
        return profile.Map(s, ref held);
    }

    void Choose(int times, bool right = true)
    {
        for (int i = 0; i < times; i++)
        {
            Send(Ps);
            Send(Ps, right ? (byte)0 : (byte)255, right ? (byte)255 : (byte)0);
        }
        Send();
    }

    [Fact]
    public void Each_pull_with_ps_held_goes_one_step_further_and_only_for_that_trigger()
    {
        foreach (int rate in new[] { 8, 12, 20, 0, 8 })
        {
            Choose(1);
            Assert.Equal((0, rate), (turbo.LeftRate, turbo.RightRate));
        }
        Choose(2, right: false);
        Assert.Equal((12, 8), (turbo.LeftRate, turbo.RightRate));
    }

    [Theory]
    [InlineData(1, 8), InlineData(2, 12), InlineData(3, 20)]
    public void A_held_trigger_is_pressed_as_often_as_chosen(int steps, int rate)
    {
        Choose(steps);
        int presses = 0, on = 0;
        bool before = false;
        for (int i = 0; i < 2500; i++) // 10 seconds
        {
            XboxState x = Send(r2: 200);
            Assert.True(x.RightTrigger is 0 or 200);
            bool pressed = x.RightTrigger != 0;
            if (pressed && !before) presses++;
            if (pressed) on++;
            before = pressed;
            if (i == 0) Assert.True(pressed); // the first press comes at once
        }
        Assert.InRange(presses, rate * 10 - 1, rate * 10 + 1);
        Assert.InRange(on, 1150, 1350);       // about half the time
    }

    [Fact]
    public void The_game_sees_neither_the_ps_button_nor_the_trigger_while_choosing()
    {
        for (int i = 0; i < 3; i++)
        {
            foreach (byte pull in new byte[] { 0, 20, 60, 120, 255, 90, 10 })
                Assert.Equal((0, 0), (Send(Ps, r2: pull).Buttons, Send(Ps, r2: pull).RightTrigger));
        }
        Assert.Equal(20, turbo.RightRate);
        Send(Ps, r2: 255);                                  // off again, and PS is let go of first
        Assert.Equal(0, Send(r2: 255).RightTrigger);
        for (int i = 0; i < 100; i++) Assert.Equal(0, Send(r2: 200).Buttons);
        Send();
        Assert.Equal(200, Send(r2: 200).RightTrigger);
        Assert.Equal(0, turbo.RightRate);
    }

    [Fact]
    public void A_trigger_that_was_already_pulled_stays_with_the_game()
    {
        Send(r2: 200);
        Assert.Equal(200, Send(Ps, r2: 200).RightTrigger);
        Assert.Equal(220, Send(Ps, r2: 220).RightTrigger);
        Assert.Equal(0, turbo.RightRate);
    }

    [Fact]
    public void A_tap_of_ps_still_works_and_so_do_holding_it_and_combining_it()
    {
        Assert.Equal(0, Send(Ps).Buttons);
        Assert.Equal(0, Send(Ps, after: 100).Buttons);
        Assert.Equal(0x0400, Send().Buttons);               // let go: the tap follows
        Assert.Equal(0x0400, Send(after: 40).Buttons);
        Assert.Equal(0, Send(after: 40).Buttons);

        Send(Ps);
        Assert.Equal(0, Send(Ps, after: 900).Buttons);
        Assert.Equal(0x0400, Send(Ps, after: 150).Buttons); // held for a second
        Assert.Equal(0, Send().Buttons);

        Send(Ps);
        Assert.Equal(0x1400, Send(Ps | Cross).Buttons);     // together with A
        Assert.Equal(0, Send().Buttons);
    }

    [Fact]
    public void Ps_pressed_to_connect_the_controller_goes_straight_through()
    {
        turbo.Reset();
        Assert.Equal(0x0400, Send(Ps).Buttons);
        Assert.Equal(0, Send().Buttons);
    }

    [Theory]
    [InlineData(1, Turbo.Light.Slow, 1), InlineData(2, Turbo.Light.Medium, 2), InlineData(3, Turbo.Light.Fast, 3)]
    public void Choosing_flashes_the_light_once_per_step_and_then_stops(int steps, Turbo.Light colour, int flashes)
    {
        Choose(steps);
        var seen = Watch(2000, () => Send());
        Assert.Equal(flashes, seen.Count(l => l != Turbo.Light.Dark && l != Turbo.Light.Normal));
        Assert.All(seen, l => Assert.Contains(l, new[] { colour, Turbo.Light.Dark, Turbo.Light.Normal }));
        Assert.Equal(Turbo.Light.Normal, seen[^1]);
        Assert.False(turbo.Busy);
    }

    [Fact]
    public void Off_goes_straight_back_to_the_normal_colour()
    {
        Choose(3);
        Watch(100, () => Send());
        Choose(1);
        Assert.Equal([Turbo.Light.Normal], Watch(2000, () => Send()));
        Assert.False(turbo.Busy);
    }

    [Fact]
    public void The_light_keeps_flashing_while_turbo_is_in_use_and_stops_afterwards()
    {
        Choose(2);
        Watch(2000, () => Send());
        var seen = Watch(5000, () => Send(r2: 255));
        Assert.InRange(seen.Count(l => l == Turbo.Light.Medium), 6, 9);
        Assert.DoesNotContain(Turbo.Light.Normal, seen);
        Assert.Equal(Turbo.Light.Normal, Watch(700, () => Send())[^1]);
        Assert.False(turbo.Busy);
    }

    [Fact]
    public void The_light_never_flashes_more_than_three_times_a_second_even_when_the_trigger_is_tapped_fast()
    {
        Choose(3);
        Watch(2000, () => Send());
        var starts = new List<long>();
        Turbo.Light last = Turbo.Light.Normal;
        for (int i = 0; i < 2500; i++)
        {
            Send(r2: i % 25 < 12 ? (byte)255 : (byte)0); // ten taps a second
            Turbo.Light l = turbo.LightAt(now);
            if (l == Turbo.Light.Fast && last != l) starts.Add(now);
            last = l;
        }
        Assert.True(starts.Count > 10);
        for (int i = 3; i < starts.Count; i++) Assert.True(starts[i] - starts[i - 3] >= 1000);
    }

    [Fact]
    public void Without_turbo_nothing_is_different()
    {
        var random = new Random(5);
        for (int i = 0; i < 5000; i++)
        {
            var s = new PadState { Buttons = (uint)random.Next(1 << 19) & ~Ps, LeftTrigger = (byte)random.Next(256), RightTrigger = (byte)random.Next(256) };
            XboxState expected = InputProfile.Standard.Map(s);
            now += 4;
            turbo.Before(ref s, now);
            turbo.Repeat(ref s, InputProfile.Standard, now);
            Assert.Equal(expected, InputProfile.Standard.Map(s));
        }
    }

    [Fact]
    public void Turbo_repeats_whatever_the_trigger_acts_as_and_leaves_the_dead_zone_alone()
    {
        var profile = new InputProfile(new PadSettings { RightTriggerDeadZone = 50 }.WithButton(PadButton.R2, XboxButton.A));
        Choose(1);
        Watch(2000, () => Send());
        for (int i = 0; i < 500; i++) Assert.Equal(0, Send(r2: 100, profile: profile).Buttons); // inside the dead zone
        Assert.Equal(Turbo.Light.Normal, turbo.LightAt(now));

        int presses = 0;
        bool before = false;
        for (int i = 0; i < 1250; i++) // 5 seconds
        {
            XboxState x = Send(r2: 255, profile: profile);
            Assert.Equal(0, x.RightTrigger);
            bool pressed = x.Buttons == 0x1000;
            if (i == 0) Assert.True(pressed);
            if (pressed && !before) presses++;
            before = pressed;
        }
        Assert.InRange(presses, 39, 41);
    }

    // Every different light in turn.
    List<Turbo.Light> Watch(int ms, Action report)
    {
        var seen = new List<Turbo.Light>();
        for (long end = now + ms; now < end;)
        {
            report();
            Turbo.Light l = turbo.LightAt(now);
            if (seen.Count == 0 || seen[^1] != l) seen.Add(l);
        }
        return seen;
    }
}
