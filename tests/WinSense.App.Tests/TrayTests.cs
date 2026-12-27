using System.IO;
using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Ipc;
using Xunit;

namespace WinSense.App.Tests;

public class TrayTests
{
    static readonly Settings All = new() { NotifyConnected = true, NotifyLowBattery = true, WarnGames = ["fc26.exe"] };
    static StatusReport Working(int percent = 75, BatteryState state = BatteryState.Discharging) =>
        new() { State = ServiceState.Working, Controllers = [FakeService.Pad(1) with { BatteryPercent = percent, Battery = state }] };
    static readonly StatusReport Waiting = new() { State = ServiceState.Waiting };

    [Fact]
    public void Connecting_and_a_low_battery_are_told_once()
    {
        var n = new Notices();
        Assert.Empty(n.Next(Working(), All, [])); // already there when the app started
        n.Next(Waiting, All, []);
        Assert.Equal("Controller connected", Assert.Single(n.Next(Working(), All, [])).Title);
        Assert.Equal("Controller battery is low", Assert.Single(n.Next(Working(15), All, [])).Title);
        Assert.Empty(n.Next(Working(5), All, []));
        Assert.Empty(n.Next(Working(15, BatteryState.Charging), All, []));
        Assert.Single(n.Next(Working(15), All, []));
    }

    [Fact]
    public void Notifications_and_the_tray_use_the_names_that_controllers_were_given()
    {
        ControllerStatus one = FakeService.Pad(1), two = FakeService.Pad(2) with { Battery = BatteryState.Full };
        Settings named = All.With(one.Key, p => p with { Name = "Couch" });
        var n = new Notices();
        n.Next(Waiting, named, []);
        Assert.Contains("Couch, Bluetooth", Assert.Single(n.Next(Working(), named, [])).Text);
        Assert.Contains("Couch has about 9% left", Assert.Single(n.Next(Working(9), named, [])).Text);

        string Hover(Settings? s, params ControllerStatus[] pads) =>
            App.Hover(Waiting with { State = ServiceState.Working, Controllers = pads }, StatusText.For(Waiting), s);
        Assert.Equal("Working. Battery: 75%", Hover(null, one));
        Assert.Equal("Working. Couch: 75%", Hover(named, one));
        Assert.Equal("Working. Couch: 75%, 2: Full", Hover(named, one, two));
        // With long names, there wouldn't be room for every battery.
        ControllerStatus[] four = [.. Enumerable.Range(1, 4).Select(i => FakeService.Pad(i))];
        Settings long_ = four.Aggregate(All, (s, c) => s.With(c.Key, p => p with { Name = new string('x', 30) }));
        Assert.Equal("Working. 1: 75%, 2: 75%, 3: 75%, 4: 75%", Hover(long_, four));
        Assert.Equal(StatusText.For(Waiting).Sentence, App.Hover(Waiting, StatusText.For(Waiting), named));
    }

    [Fact]
    public void Only_a_lasting_problem_is_told_and_only_once()
    {
        var n = new Notices();
        Assert.Empty(n.Next(null, All, []));
        Assert.Empty(n.Next(Waiting, All, []));
        Assert.Empty(n.Next(null, All, []));
        Assert.Contains("isn't running", Assert.Single(n.Next(null, All, [])).Title);
        Assert.Empty(n.Next(null, All, []));
    }

    [Fact]
    public void A_listed_game_is_warned_about_each_time_it_starts_but_not_when_off()
    {
        var n = new Notices();
        Assert.Contains("fc26.exe", Assert.Single(n.Next(Waiting, All, ["FC26.exe", "other.exe"])).Title);
        Assert.Empty(n.Next(Waiting, All, ["FC26.exe"]));
        Assert.Empty(n.Next(Waiting, All, []));
        Assert.Single(n.Next(Waiting, All, ["fc26.exe"]));
        n.Next(Waiting, All, []);
        Assert.Empty(n.Next(new StatusReport { State = ServiceState.Off }, All, ["fc26.exe"]));
    }

    [Fact]
    public void Defaults_only_tell_about_problems()
    {
        var n = new Notices();
        n.Next(Waiting, new Settings(), []);
        Assert.Empty(n.Next(Working(5), new Settings(), ["fc26.exe"]));
    }

    [Fact]
    public Task Every_state_has_its_own_picture_even_without_colour() => Stage.Run(new FakeService(), _ =>
    {
        foreach (int size in new[] { 16, 20, 24, 32 })
            foreach (bool light in new[] { false, true })
            {
                var pictures = new[] { Mark.Working, Mark.Waiting, Mark.Off, Mark.Error }.Select(m => (m, Png: TrayImage.Png(m, size, light))).ToList();
                Assert.Equal(4, pictures.Select(p => Convert.ToHexString(p.Png)).Distinct().Count());
                Assert.Equal(TrayImage.Png(Mark.Error, size, light), TrayImage.Png(Mark.Attention, size, light));
                if (Environment.GetEnvironmentVariable("WINSENSE_SHOTS") is { Length: > 0 } folder)
                    foreach (var (m, png) in pictures) File.WriteAllBytes(Path.Combine(folder, $"tray-{(light ? "light" : "dark")}-{size}-{(int)m}.png"), png);
                nint icon = TrayImage.Icon(Mark.Off, size, light);
                Assert.NotEqual(0, icon);
                TrayImage.DestroyIcon(icon);
            }
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_icon_can_be_shown_changed_and_removed() => Stage.Run(new FakeService(), _ =>
    {
        using var tray = new TrayIcon();
        tray.Show(Mark.Working, "Working.");
        tray.Notify(new("Title", new string('x', 400)));
        tray.Show(Mark.Off, new string('x', 200));
        return Task.CompletedTask;
    });
}
