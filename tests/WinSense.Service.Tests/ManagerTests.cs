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

    public ManagerTests()
    {
        manager = new ControllerManager(new SessionServices(source, bus, log, _ => false), _ => blocker, new Settings(), offUntilRestart: false) { Locked = false };
        manager.Start();
    }

    public void Dispose()
    {
        Assert.True(manager.Stop(5000));
        Assert.Equal(0, bus.Live);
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
        buttons[DualSenseButton.Cross] = XboxButton.None;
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
    public void Before_anyone_has_told_us_otherwise_the_pc_counts_as_locked() =>
        Assert.True(new ControllerManager(new SessionServices(source, bus, log, _ => false), _ => null, new Settings(), false).Locked);

    [Fact]
    public void Test_rumble_and_live_view_need_a_connected_controller()
    {
        Assert.False(manager.TestRumble(1));
        Assert.False(manager.TryGetLive(1, out _));
        FakePad pad = Connect();
        bus.Next();
        WaitFor(ServiceState.Working);
        Assert.True(manager.TestRumble(1));
        Assert.NotNull(pad.NextWritten());
        Assert.True(manager.TryGetLive(1, out _));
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
}
