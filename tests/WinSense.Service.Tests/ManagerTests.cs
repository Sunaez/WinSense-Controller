using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Ipc;
using WinSense.Core.Output;
using WinSense.Service.Controllers;
using WinSense.Tests;

namespace WinSense.Service.Tests;

public sealed class ManagerTests : IDisposable
{
    readonly FakeSource source = new();
    readonly FakeBus bus = new();
    readonly FakeLog log = new();
    readonly ControllerManager manager;
    string? blocker = "HidHide";
    readonly Dictionary<ulong, int> shown = [];
    readonly BatteryReporter batteries;

    public ManagerTests()
    {
        batteries = new BatteryReporter((place, percent) =>
        {
            lock (shown)
                if (percent is { } p) shown[place.Address] = p;
                else shown.Remove(place.Address);
            return true;
        }, log);
        manager = new ControllerManager(new SessionServices(source, bus, log, _ => false), _ => blocker, new Settings(), offUntilRestart: false) { Locked = false, Batteries = batteries };
        manager.Start();
    }

    public void Dispose()
    {
        Assert.True(manager.Stop(5000));
        Assert.Equal(0, bus.Live);
        Assert.Empty(shown);
        foreach (FakePad pad in source.Pads.Values) pad.Dispose();
    }

    FakePad Connect(bool bluetooth = false)
    {
        FakePad pad = source.Add(bluetooth);
        manager.Wake();
        return pad;
    }

    void WaitFor(ServiceState state) =>
        Assert.True(SpinWait.SpinUntil(() => manager.GetStatus().State == state, 5000), $"Expected {state}, got {manager.GetStatus().State}.");

    Task Settle() => manager.SettleAsync().WaitAsync(TimeSpan.FromSeconds(8), TestContext.Current.CancellationToken);

    [Fact]
    public void Ten_disconnects_and_reconnects_in_a_row()
    {
        WaitFor(ServiceState.Waiting);
        for (int i = 0; i < 10; i++)
        {
            FakePad pad = Connect(bluetooth: i % 2 == 0);
            FakeXbox xbox = bus.Next();
            WaitFor(ServiceState.Working);
            ControllerStatus c = Assert.Single(manager.GetStatus().Controllers);
            Assert.Equal((1, i % 2 == 0 ? ConnectionType.Bluetooth : ConnectionType.Usb), (c.Id, c.Connection));
            source.Remove(pad);
            Assert.True(SpinWait.SpinUntil(() => xbox.Unplugged, 3000));
            WaitFor(ServiceState.Waiting);
        }
    }

    [Fact]
    public void Four_controllers_at_most_each_with_its_own_number()
    {
        for (int i = 0; i < 5; i++) source.Add();
        manager.Wake();
        for (int i = 0; i < 4; i++) bus.Next();
        Assert.True(SpinWait.SpinUntil(() => manager.GetStatus().Controllers.Length == 4, 3000));
        Assert.Equal([1, 2, 3, 4], manager.GetStatus().Controllers.Select(c => c.Id));
        Assert.False(bus.PluggedIn.TryTake(out _, 1500));

        source.Remove(source.Pads.Values.First(p => p.ClosedByService.IsSet == false)); // the fifth takes the free place
        bus.PluggedIn.TryTake(out _, 3000);
        Assert.True(SpinWait.SpinUntil(() => manager.GetStatus().Controllers.Length == 4, 3000));
    }

    [Fact]
    public async Task Turning_off_unplugs_the_virtual_controller_and_lets_go_of_the_real_one()
    {
        FakePad pad = Connect();
        FakeXbox xbox = bus.Next();
        WaitFor(ServiceState.Working);

        manager.Apply(new Settings { Enabled = false }, offUntilRestart: false);
        await Settle();
        Assert.True(xbox.Unplugged);
        Assert.True(pad.ClosedByService.Wait(3000, TestContext.Current.CancellationToken));
        StatusReport status = manager.GetStatus();
        Assert.Equal((ServiceState.Off, false, 0), (status.State, status.OffUntilRestart, status.Controllers.Length));

        int opens = source.Opens;
        manager.Wake(); // a device arriving must not start anything while off
        await Settle();
        Assert.Equal(opens, source.Opens);
    }

    [Fact]
    public async Task Off_until_restart_and_back_on()
    {
        manager.Apply(new Settings(), offUntilRestart: true);
        Connect();
        await Settle();
        StatusReport status = manager.GetStatus();
        Assert.Equal((ServiceState.Off, true), (status.State, status.OffUntilRestart));
        manager.Apply(new Settings(), offUntilRestart: false);
        bus.Next();
        WaitFor(ServiceState.Working);
    }

    [Fact]
    public void A_blocked_controller_is_named_retried_and_recovers()
    {
        source.Refuse = new PadBlockedException("Windows would not open the DualSense, errors 5, 5 and 5.", accessDenied: true);
        Connect();
        WaitFor(ServiceState.Blocked);
        Assert.Equal("HidHide", manager.GetStatus().BlockedBy);
        Assert.True(SpinWait.SpinUntil(() => source.Opens >= 3, 5000));
        for (int i = 0; i < 20; i++) // no flicker while it keeps trying
        {
            Assert.Equal(ServiceState.Blocked, manager.GetStatus().State);
            Thread.Sleep(20);
        }
        Assert.Single(log.Lines, l => l.Contains("errors 5"));

        source.Refuse = null;
        bus.Next();
        WaitFor(ServiceState.Working);
    }

    [Fact]
    public void A_missing_driver_leaves_the_controller_alone_until_it_is_back()
    {
        bus.Installed = false;
        source.Add();
        WaitFor(ServiceState.DriverMissing);
        Thread.Sleep(1200);
        Assert.InRange(source.Opens, 0, 1);
        bus.Installed = true;
        bus.Next();
        WaitFor(ServiceState.Working);
        Assert.Single(log.Lines, l => l.Contains("not installed"));
    }

    [Fact]
    public async Task Reconnect_replaces_every_connection()
    {
        Connect();
        FakeXbox first = bus.Next();
        WaitFor(ServiceState.Working);
        manager.Reconnect();
        await Settle();
        Assert.True(first.Unplugged);
        Assert.NotSame(first, bus.Next());
        WaitFor(ServiceState.Working);
    }

    [Fact]
    public void The_lock_screen_uses_the_standard_layout()
    {
        var buttons = Settings.StandardButtons();
        buttons[PadButton.Cross] = XboxButton.None;
        var settings = new Settings { Buttons = buttons, LeftStickDeadZone = 50 };
        manager.Apply(settings, false);
        FakePad pad = Connect();
        FakeXbox xbox = bus.Next();
        pad.Send(Reports.Make(Kind.Usb, lx: 150, a: 0x28));
        XboxState s = xbox.Next();
        Assert.Equal((0, 0), (s.Buttons, s.LeftX));

        manager.Locked = true;
        s = xbox.Next();
        Assert.Equal((0x1000, 150 * 257 - 32768), (s.Buttons, s.LeftX));
        manager.Locked = false;
        Assert.Equal(0, xbox.Next().Buttons);

        manager.Apply(settings with { StandardLayoutWhenLocked = false }, false);
        manager.Locked = true;
        Assert.True(xbox.NothingMore());
    }

    [Fact]
    public void Back_buttons_and_triggers_do_what_was_chosen_for_that_controller_but_not_at_the_lock_screen()
    {
        manager.Apply(new Settings().With(PadKey.For(7)!, p => p.WithButton(PadButton.BackLeft, XboxButton.RightTrigger).WithButton(PadButton.R2, XboxButton.A)), false);
        FakePad pad = source.Add(address: 7, model: PadModel.DualSenseEdge);
        manager.Wake();
        FakeXbox xbox = bus.Next();
        XboxState Press(byte r2 = 0, byte c = 0)
        {
            pad.Send(Reports.Make(Kind.Usb, r2: r2, c: c));
            return xbox.Next();
        }
        Press(c: 1); // PS, so that there is something to compare with
        Assert.Equal(new XboxState { RightTrigger = 255 }, Press(c: 0x40) with { LeftX = 0, LeftY = 0, RightX = 0, RightY = 0 });
        Assert.Equal(new XboxState { Buttons = 0x1000 }, Press(r2: 140) with { LeftX = 0, LeftY = 0, RightX = 0, RightY = 0 });
        pad.Send(Reports.Make(Kind.Usb, r2: 120)); // not far enough back to let go
        Assert.Equal(0, Press(r2: 60).Buttons);

        // Whoever is at the lock screen may not know about any of this.
        Assert.Equal(0x1000, Press(r2: 200, c: 0x40).Buttons);
        manager.Locked = true;
        XboxState locked = xbox.Next();
        Assert.Equal((0, 200), (locked.Buttons, locked.RightTrigger));
    }

    [Fact]
    public void Before_anyone_has_told_us_otherwise_the_pc_counts_as_locked() =>
        Assert.True(new ControllerManager(new SessionServices(source, bus, log, _ => false), _ => null, new Settings(), false).Locked);

    [Fact]
    public void Test_rumble_and_live_view_need_a_connected_controller()
    {
        Assert.False(manager.TestRumble(1));
        Assert.Empty(manager.GetLive());
        FakePad pad = Connect();
        bus.Next();
        WaitFor(ServiceState.Working);
        Assert.True(manager.TestRumble(1));
        Assert.NotNull(pad.NextWritten());
        Assert.Equal(1, Assert.Single(manager.GetLive()).Id);
        Assert.False(manager.TestRumble(2));
    }

    [Fact]
    public void Logs_never_contain_device_paths()
    {
        FakePad pad = Connect();
        bus.Next();
        WaitFor(ServiceState.Working);
        source.Remove(pad);
        WaitFor(ServiceState.Waiting);
        Assert.NotEmpty(log.Lines);
        Assert.DoesNotContain(log.Lines, l => l.Contains("pipe") || l.Contains("\\\\"));
    }

    [Theory]
    [InlineData(true), InlineData(false)]
    public void It_rests_when_windows_reports_arrivals_and_still_reacts_and_retries(bool reported)
    {
        int named = 0;
        var quiet = new ControllerManager(new SessionServices(source, bus, log, _ => false), _ => { named++; return null; }, new Settings(), false, eagerMs: 0)
            { ArrivalsReported = reported };
        manager.Stop(5000);
        quiet.Start();
        try
        {
            Thread.Sleep(300);
            int before = source.Scans;
            Thread.Sleep(3300);
            Assert.InRange(source.Scans - before, reported ? 0 : 2, reported ? 0 : 4);
            if (!reported) return;

            source.Refuse = new PadBlockedException("No.", accessDenied: false);
            FakePad pad = source.Add();
            quiet.Wake(); // what an arrival does
            Assert.True(SpinWait.SpinUntil(() => source.Opens >= 3, 5000), "It didn't keep retrying.");
            Assert.Equal(1, named);
            Assert.InRange(source.Opens, 3, 4); // once a second, not in a tight loop
            source.Refuse = null;
            bus.Next();
            source.Remove(pad); // no arrival is reported for this
            Assert.True(SpinWait.SpinUntil(() => quiet.GetStatus() is { State: ServiceState.Waiting }, 3000));
            Thread.Sleep(2500);
            before = source.Scans;
            Thread.Sleep(2500);
            Assert.Equal(before, source.Scans); // and it rests again
        }
        finally { Assert.True(quiet.Stop(5000)); }
    }

    int? Shown(ulong address)
    {
        lock (shown) return shown.TryGetValue(address, out int percent) ? percent : null;
    }

    void WaitForShown(ulong address, int? percent) =>
        Assert.True(SpinWait.SpinUntil(() => Shown(address) == percent, 5000), $"Expected {percent}, got {Shown(address)}.");

    void WaitForCount(int count) =>
        Assert.True(SpinWait.SpinUntil(() => manager.GetStatus().Controllers.Length == count, 5000), $"Expected {count} controllers.");

    [Fact]
    public void The_same_controller_on_cable_and_bluetooth_counts_once_and_the_other_takes_over()
    {
        FakePad wireless = source.Add(bluetooth: true, address: 0xA1B2C3D4E5F6);
        manager.Wake();
        bus.Next();
        WaitFor(ServiceState.Working);
        source.Add(address: 0xA1B2C3D4E5F6);
        manager.Wake();
        Assert.True(SpinWait.SpinUntil(() => log.Lines.Any(l => l.Contains("at once")), 3000));
        Assert.False(bus.PluggedIn.TryTake(out _, 1500));
        Assert.Equal(ConnectionType.Bluetooth, Assert.Single(manager.GetStatus().Controllers).Connection);
        Assert.Equal(2, source.Opens); // and it isn't opened again and again

        source.Remove(wireless);
        bus.Next();
        Assert.True(SpinWait.SpinUntil(() => manager.GetStatus().Controllers is [{ Connection: ConnectionType.Usb }], 3000));
    }

    [Fact]
    public void Different_controllers_are_never_taken_for_the_same_one()
    {
        source.Add(address: 5);                   // two copies with the same made-up address
        source.Add(address: 5);
        source.Add();                             // and two that don't tell
        source.Add(bluetooth: true);
        manager.Wake();
        WaitForCount(4);
    }

    [Fact]
    public void Numbers_appear_with_the_second_controller_and_never_for_one_alone()
    {
        FakePad first = Connect();
        WaitForCount(1);
        Assert.Null(first.NextWritten(1500));
        FakePad second = source.Add(model: PadModel.DualShock4);
        manager.Wake();
        byte[] one = first.NextWritten()!, two = second.NextWritten()!;
        Assert.Equal((0x10, 0b00100), (one[2], one[1 + 43]));
        Assert.Equal([0x02, 0, 0, 0, 0, 64, 0, 0], two[1..9]);
        Assert.Equal([PadModel.DualSense, PadModel.DualShock4], manager.GetStatus().Controllers.Select(c => c.Model));
    }

    [Fact]
    public void Numbers_can_be_switched_off()
    {
        manager.Apply(new Settings { ShowNumbers = false }, false);
        FakePad first = Connect(), second = Connect();
        WaitForCount(2);
        Assert.Null(first.NextWritten(1500));
        Assert.Null(second.NextWritten(100));
    }

    [Fact]
    public void Batteries_of_all_controllers_are_passed_on_and_removed_again()
    {
        FakePad sense = source.Add(bluetooth: true, address: 11), four = source.Add(bluetooth: true, address: 12, model: PadModel.DualShock4);
        FakePad cable = source.Add(address: 13);
        manager.Wake();
        WaitForCount(3);
        Assert.Empty(shown);                      // nothing is known yet
        sense.Send(Reports.Make(Kind.Bluetooth, battery: 0x07));
        four.Send(Reports.Make(Kind.Ds4Bluetooth, battery: 0x1B));
        cable.Send(Reports.Make(Kind.Usb, battery: 0x17));
        WaitForShown(11, 75);
        WaitForShown(12, 100);
        sense.Send(Reports.Make(Kind.Bluetooth, battery: 0x06));
        WaitForShown(11, 65);
        WaitForShown(13, 75);

        source.Remove(sense);
        WaitForShown(11, null);
        manager.Apply(new Settings { ReportBattery = false }, false);
        WaitForShown(12, null);
        manager.Apply(new Settings(), false);
        WaitForShown(12, 100);                    // and it is gone again after stopping: see Dispose
    }

    [Fact]
    public async Task Sharing_takes_effect_at_once_and_only_when_chosen()
    {
        Connect();
        FakeXbox first = bus.Next();
        WaitFor(ServiceState.Working);
        Assert.False(manager.GetStatus().Controllers.Single().Shared);
        manager.Apply(new Settings { RumbleStrength = 50 }, false);
        await Settle();
        Assert.False(first.Unplugged);            // other settings don't interrupt anything
        manager.Apply(new Settings { ShareController = true }, false);
        await Settle();
        Assert.True(first.Unplugged);
        bus.Next();
        Assert.True(SpinWait.SpinUntil(() => manager.GetStatus().Controllers is [{ Shared: true }], 3000));
    }

    [Fact]
    public void Each_controller_follows_its_own_dead_zones_from_the_first_report()
    {
        var settings = new Settings { Controllers = new() { [PadKey.For(21)!] = new PadSettings { LeftStickDeadZone = 50 } } };
        manager.Apply(settings, false);
        FakePad own = source.Add(address: 21);
        manager.Wake();
        FakeXbox ownXbox = bus.Next();
        own.Send(Reports.Make(Kind.Usb, lx: 150));
        Assert.Equal(0, ownXbox.Next().LeftX);
        FakePad other = source.Add(address: 22);
        manager.Wake();
        FakeXbox otherXbox = bus.Next();
        other.Send(Reports.Make(Kind.Usb, lx: 150));
        Assert.Equal(150 * 257 - 32768, otherXbox.Next().LeftX);
        WaitForCount(2);
        Assert.Equal([PadKey.For(21), PadKey.For(22)], manager.GetStatus().Controllers.Select(c => c.Key));
        Assert.Equal([1, 2], manager.GetLive().Select(c => c.Id)); // both can be shown at once

        manager.Apply(settings.With(PadKey.For(22), p => p with { LeftStickDeadZone = 50 }).With(PadKey.For(21), p => p.Standard()), false);
        Assert.Equal(150 * 257 - 32768, ownXbox.Next().LeftX);
        Assert.Equal(0, otherXbox.Next().LeftX);
    }

    [Fact]
    public void Each_controller_has_its_own_buttons_rumble_and_turbo()
    {
        manager.Apply(new Settings { RumbleStrength = 100 }.With(PadKey.For(21), p => (p with { RumbleStrength = 0, Turbo = false }).WithButton(PadButton.Cross, XboxButton.B)), false);
        PadOptions own = manager.OptionsFor(PadKey.For(21), 1), other = manager.OptionsFor(PadKey.For(22), 2);
        Assert.Equal((0, false, 100, true), (own.RumbleStrength, own.Turbo, other.RumbleStrength, other.Turbo));
        var cross = new PadState { Buttons = 1u << (int)PadButton.Cross };
        Assert.Equal((XboxState.BitFor(XboxButton.B), XboxState.BitFor(XboxButton.A)), (own.Profile.Map(cross).Buttons, other.Profile.Map(cross).Buttons));
        manager.Locked = true;
        Assert.Equal(XboxState.BitFor(XboxButton.A), manager.OptionsFor(PadKey.For(21), 1).Profile.Map(cross).Buttons);
    }

    [Fact]
    public void Turbo_never_works_while_locked()
    {
        FakePad pad = Connect();
        FakeXbox xbox = bus.Next();
        manager.Locked = true;
        pad.Send(Reports.Make(Kind.Usb));
        xbox.Next();
        pad.Send(Reports.Make(Kind.Usb, c: 0x01));
        Assert.Equal(0x0400, xbox.Next().Buttons); // PS at once
        pad.Send(Reports.Make(Kind.Usb, c: 0x01, r2: 255));
        Assert.Equal((0x0400, 255), xbox.Next() is var s ? (s.Buttons, s.RightTrigger) : default);
        pad.Send(Reports.Make(Kind.Usb));
        xbox.Next();
        pad.Send(Reports.Make(Kind.Usb, r2: 255));
        Assert.Equal(255, xbox.Next().RightTrigger);
        Assert.True(xbox.NothingMore(300));
        Assert.Null(pad.NextWritten(50)); // and no flashing
    }
}
