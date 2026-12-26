using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WinSense.Core.Input;
using WinSense.Core.Ipc;
using WinSense.Core.Output;
using Xunit;
using static WinSense.App.Tests.Stage;

namespace WinSense.App.Tests;

public class WindowTests
{
    public static TheoryData<string, string, string> States => new()
    {
        { "working", "Working. Your DualSense is acting as an Xbox controller.", "Turn off" },
        { "waiting", "Ready. Press the PS button on a controller to connect it.", "Turn off" },
        { "off", "Off. Controllers behave normally.", "Turn on" },
        { "off-until-restart", "Off. Controllers behave normally.", "Turn on" },
        { "blocked", "The controller is probably being blocked by DS4Windows.", "Try again" },
        { "blocked-unknown", "Another program is blocking the controller.", "Try again" },
        { "driver-missing", "The virtual controller driver isn't installed.", "Repair" },
        { "problem", "The controller connected, but something went wrong.", "Try again" },
        { "service-stopped", "The background service isn't running.", "Start service" },
        { "four-controllers", "Working. 4 controllers are acting as Xbox controllers.", "Turn off" },
    };

    static StatusReport? Make(string name)
    {
        var s = new StatusReport { StartsWithWindows = true };
        return name switch
        {
            "working" => s with { State = ServiceState.Working, Controllers = [FakeService.Pad(1)] },
            "waiting" => s with { State = ServiceState.Waiting },
            "off" => s with { State = ServiceState.Off, HidHideInstalled = true },
            "off-until-restart" => s with { State = ServiceState.Off, OffUntilRestart = true },
            "blocked" => s with { State = ServiceState.Blocked, BlockedBy = "DS4Windows" },
            "blocked-unknown" => s with { State = ServiceState.Blocked },
            "driver-missing" => s with { State = ServiceState.DriverMissing },
            "problem" => s with { State = ServiceState.Problem, Problem = "The virtual controller couldn't be plugged in (error 1167)." },
            "four-controllers" => s with
            {
                State = ServiceState.Working,
                Controllers = [FakeService.Pad(1), FakeService.Pad(2, ConnectionType.Usb) with { Model = PadModel.DualSenseEdge }, FakeService.Pad(3) with { Shared = true, ConnectedSeconds = 20 },
                    FakeService.Pad(4) with { Model = PadModel.DualShock4, Battery = BatteryState.Unknown, RumbleAvailable = false }],
            },
            _ => null,
        };
    }

    [Theory, MemberData(nameof(States))]
    public Task Status_says_whether_it_works_and_offers_the_right_button(string name, string sentence, string button) =>
        Run(new FakeService { Status = Make(name) }, w =>
        {
            string words = Words(w);
            Assert.Contains(sentence, words);
            Assert.Equal(name is "working" or "waiting" ? [button, "Add a controller"] : [button], All<Button>(w).Select(b => b.Content));
            if (name == "four-controllers") Assert.Contains("4: DualShock 4", words);
            if (name == "off") Assert.Contains("stays off, even after a restart", words);
            if (name == "off-until-restart") Assert.Contains("back on when the PC restarts", words);
            Picture(w, "status-" + name);
            return Task.CompletedTask;
        });

    [Fact]
    public Task The_status_button_turns_it_off_and_on_and_shows_a_refusal() => Run(new FakeService(), async w =>
    {
        ButtonNamed(w, "Turn off").Press();
        await Settle();
        ButtonNamed(w, "Turn on").Press();
        await Settle();
        Assert.Contains("Ready.", Words(w));
    });

    [Fact]
    public async Task A_refusal_is_shown_on_the_status_page()
    {
        await Run(new FakeService { Refuse = "It couldn't be saved." }, async w =>
        {
            ButtonNamed(w, "Turn off").Press();
            await Settle();
            Assert.Contains("It couldn't be saved.", Words(w));
        });
    }

    [Fact]
    public async Task Pressing_a_button_lights_its_row_and_only_while_the_page_is_open()
    {
        var service = new FakeService();
        await Run(service, async w =>
        {
            w.Show(1);
            await Settle();
            Assert.Equal(1, service.Asked.Last(r => r.Type == RequestType.SubscribeInput).Controller);
            service.Send(new LiveInput
            {
                Controller = 1, Buttons = 1u << (int)PadButton.Circle | 1u << (int)PadButton.L1 | 1u << (int)PadButton.DpadUp,
                LeftX = 230, LeftY = 60, RightX = 128, RightY = 128, LeftTrigger = 0, RightTrigger = 170,
            });
            await Settle();
            Assert.Equal(["Circle", "L1", "D-pad up"], Lit());
            Picture(w, "controller");
            service.Send(new LiveInput()); // nothing to show, for example because the PC was locked
            await Settle();
            Assert.Empty(Lit());
            w.Show(0);
            await Settle();
            Assert.Equal(0, service.Asked.Last(r => r.Type == RequestType.SubscribeInput).Controller);

            string[] Lit() => [.. All<TextBlock>(w).Where(t => t.Foreground == App.Current.Resources["Accent"]).Select(t => t.Text)];
        });
    }

    [Fact]
    public async Task Remapping_is_saved_and_can_be_reset()
    {
        var service = new FakeService();
        await Run(service, async w =>
        {
            w.Show(1);
            await Settle();
            Assert.False(ButtonNamed(w, "Reset buttons").IsEnabled);
            ComboBox cross = All<ComboBox>(w).Single(c => AutomationProperties.GetName(c) == "What Cross does");
            cross.SelectedItem = Pages.ControllerPage.Targets.First(t => t.Value == XboxButton.B);
            await Settle(700);
            Assert.Equal(XboxButton.B, service.Settings.Buttons[PadButton.Cross]);
            Picture(w, "controller-changed");
            ButtonNamed(w, "Reset buttons").Press();
            await Settle(700);
            Assert.Equal(XboxButton.A, service.Settings.Buttons[PadButton.Cross]);
            Assert.Equal("A", cross.SelectedItem.ToString());
            ButtonNamed(w, "Test rumble").Press();
            await Settle();
            Assert.Contains(service.Asked, r => r is { Type: RequestType.TestRumble, Controller: 1 });
        });
    }

    [Fact]
    public async Task Opening_the_settings_changes_nothing_and_edits_are_saved_once()
    {
        var service = new FakeService();
        await Run(service, async w =>
        {
            w.Show(2);
            await Settle(700);
            Assert.DoesNotContain(service.Asked, r => r.Type == RequestType.SetSettings);
            Picture(w, "settings-1");
            ScrollViewer scroll = All<ScrollViewer>(w).First(s => s.ScrollableHeight > 0);
            scroll.ScrollToVerticalOffset(380);
            await Settle();
            Picture(w, "settings-2");
            scroll.ScrollToVerticalOffset(scroll.ScrollableHeight - 340);
            await Settle();
            Picture(w, "settings-battery");
            scroll.ScrollToEnd();
            await Settle();
            Picture(w, "settings-3");

            Slider slider = All<Slider>(w).Single(s => AutomationProperties.GetName(s) == "Rumble strength");
            foreach (int v in new[] { 90, 80, 60 }) slider.Value = v;
            All<ComboBox>(w).Single(c => AutomationProperties.GetName(c) == "Light bar colour").SelectedIndex = 3;
            await Settle(700);
            Assert.Single(service.Asked, r => r.Type == RequestType.SetSettings);
            Assert.Equal(60, service.Settings.RumbleStrength);
            Assert.True(service.Settings.LightBar is { Change: true, Red: 0, Green: 255, Blue: 0 });
            Assert.Contains("Saved", Words(w));
            scroll.ScrollToVerticalOffset(150);
            await Settle();
            Picture(w, "settings-light-bar");
        });
    }

    [Fact]
    public async Task Games_can_be_added_and_removed_but_not_with_a_folder()
    {
        var service = new FakeService();
        await Run(service, async w =>
        {
            w.Show(2);
            await Settle();
            TextBox name = All<TextBox>(w).Single(t => AutomationProperties.GetName(t).StartsWith("Program name"));
            name.Text = @"C:\Games\fc26.exe";
            ButtonNamed(w, "Add game").Press();
            Assert.Contains("without a folder", Words(w));
            name.Text = "FC26";
            ButtonNamed(w, "Add game").Press();
            await Settle(700);
            Assert.Equal(["FC26.exe"], service.Settings.WarnGames);
            name.Text = "fc26.exe";
            ButtonNamed(w, "Add game").Press();
            Assert.Contains("already in the list", Words(w));
            ButtonNamed(w, "Remove").Press();
            await Settle(700);
            Assert.Empty(service.Settings.WarnGames);
        });
    }

    [Fact]
    public async Task A_setting_that_was_not_saved_goes_back()
    {
        var service = new FakeService { Refuse = "The change couldn't be saved." };
        await Run(service, async w =>
        {
            w.Show(2);
            await Settle();
            Slider slider = All<Slider>(w).Single(s => AutomationProperties.GetName(s) == "Rumble strength");
            slider.Value = 40;
            await Settle(700);
            Assert.Equal(100, slider.Value);
            Assert.Contains("Not saved.", Words(w));
        });
    }

    [Fact]
    public Task Without_the_service_the_pages_say_so() => Run(new FakeService { Status = null }, async w =>
    {
        w.Show(2);
        await Settle();
        Assert.Contains("settings can't be changed", Words(w));
        Assert.Empty(All<Slider>(w));
        w.Show(1);
        await Settle();
        Assert.Contains("The background service isn't running", Words(w));
        Assert.All(All<ComboBox>(w), c => Assert.False(c.IsEnabled));
    });

    [Fact]
    public async Task Logs_are_newest_first_and_can_be_filtered()
    {
        string folder = SampleLog();
        await Run(new FakeService(), async w =>
        {
            w.Show(3);
            await Settle(400);
            ListBox list = All<ListBox>(w).Single();
            Assert.Contains("Settings changed", list.Items[0].ToString());
            Assert.Contains(list.Items.Cast<object>(), l => l.ToString()!.Contains("(4 times)"));
            Picture(w, "logs");
            All<ComboBox>(w).Single().SelectedIndex = 2;
            await Settle();
            Assert.Single(list.Items);
        }, folder);
        Directory.Delete(folder, true);
    }

    [Theory, InlineData(0), InlineData(1), InlineData(2), InlineData(3)]
    public Task Everything_has_a_name_and_can_be_reached_with_the_tab_key(int page) => Run(new FakeService(), async w =>
    {
        w.Show(page);
        await Settle(200);
        UIElement[] wanted = [.. All<Control>((DependencyObject)w.Content).Where(c => c is Button or CheckBox or ComboBox or Slider or TextBox && c.IsEnabled && c.Focusable)];
        Assert.All(wanted, c => Assert.False(string.IsNullOrEmpty(UIElementName(c)), $"{c} has no name."));

        var reached = new HashSet<object>();
        w.Activate();
        FocusManager.SetFocusedElement(w, All<RadioButton>(w).First(r => r.IsChecked == true));
        var now = All<RadioButton>(w).First(r => r.IsChecked == true) as DependencyObject;
        for (int i = 0; i < 80 && now is not null; i++)
        {
            Assert.True(reached.Add(now) || i > wanted.Length);
            ((UIElement)now).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            DependencyObject? next = Keyboard.FocusedElement as DependencyObject ?? FocusManager.GetFocusedElement(w) as DependencyObject;
            if (next is null || reached.Contains(next)) break;
            now = next;
        }
        Assert.Empty(wanted.Except(reached.OfType<UIElement>()).Select(UIElementName));
    });

    static string UIElementName(UIElement e) => AutomationProperties.GetName(e) is { Length: > 0 } n ? n : (e as ContentControl)?.Content as string ?? "";

    [Theory, InlineData(700, 440), InlineData(1300, 850)]
    public Task Nothing_is_cut_off_when_the_window_is_small_or_large(int width, int height) =>
        Run(new FakeService { Status = Make("four-controllers") }, async w =>
        {
            (w.Width, w.Height) = (width, height);
            for (int page = 0; page < 3; page++)
            {
                w.Show(page);
                await Settle(150);
                Picture(w, $"size-{width}-{page}", 1);
                var outer = (FrameworkElement)w.Content;
                foreach (TextBlock t in All<TextBlock>(outer))
                {
                    Rect area = t.TransformToAncestor(outer).TransformBounds(new Rect(t.RenderSize));
                    Assert.True(area.Left >= 0 && area.Right <= outer.ActualWidth + 0.5, $"\"{t.Text}\" runs off the window.");
                    if (t.TextWrapping == TextWrapping.NoWrap) continue;
                    var word = t.Text.Split(' ').Max(x => new FormattedText(x, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch), t.FontSize, Brushes.White, 1).Width);
                    Assert.True(word <= t.ActualWidth + 1, $"\"{t.Text}\" breaks inside a word.");
                }
            }
        });

    [Fact]
    public Task Adding_a_controller_is_explained_and_the_steps_go_away_again() => Run(new FakeService(), async w =>
    {
        Assert.DoesNotContain("hold Create", Words(w));
        ButtonNamed(w, "Add a controller").Press();
        await Settle();
        Assert.Contains("hold Create", Words(w));
        Assert.True(ButtonNamed(w, "Open Bluetooth settings").IsEnabled);
        Picture(w, "status-add");
        ButtonNamed(w, "Hide the steps").Press();
        await Settle();
        Assert.DoesNotContain("hold Create", Words(w));
    });

    [Fact]
    public Task Sharing_by_choice_is_mentioned_without_a_warning_for_each_controller()
    {
        var service = new FakeService { Status = Make("four-controllers") };
        service.Settings = service.Settings with { ShareController = true };
        return Run(service, w =>
        {
            Assert.Contains("Shared with other apps, as set.", Words(w));
            Assert.DoesNotContain("also open in another program", Words(w));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Each_controller_gets_its_own_dead_zones()
    {
        var service = new FakeService();
        service.Status = service.Status! with { Controllers = [FakeService.Pad(1), FakeService.Pad(2, ConnectionType.Usb)] };
        service.Settings.LeftStickDeadZone = 4;
        await Run(service, async w =>
        {
            w.Show(2);
            await Settle(1200);
            ComboBox which = All<ComboBox>(w).Single(c => AutomationProperties.GetName(c) == "Controller these settings are for");
            Slider slider = All<Slider>(w).Single(s => AutomationProperties.GetName(s) == "Left stick dead zone");
            Assert.Equal((3, 0, 4), (which.Items.Count, which.SelectedIndex, slider.Value));
            Assert.Contains("A change here is only for this one", Words(w));
            slider.Value = 12;
            which.SelectedIndex = 1;
            Assert.Equal(4, slider.Value);
            slider.Value = 20;
            which.SelectedIndex = 0;
            Assert.Equal(12, slider.Value);
            All<ScrollViewer>(w).First(s => s.ScrollableHeight > 0).ScrollToVerticalOffset(230);
            await Settle(1500);
            Picture(w, "settings-own");
            Assert.Equal((4, 12, 20), (service.Settings.LeftStickDeadZone, service.Settings.TuningFor("0000000000000001").LeftStickDeadZone, service.Settings.TuningFor("0000000000000002").LeftStickDeadZone));

            ButtonNamed(w, "Use the shared ones again").Press();
            Assert.Equal(4, slider.Value);
            service.Status = service.Status! with { Controllers = [] };
            await Settle(1300);
            Assert.Equal((1, 0, 4), (which.Items.Count, which.SelectedIndex, slider.Value));
            Assert.Equal("0000000000000002", Assert.Single(service.Settings.Controllers).Key);
        });
    }

    [Fact]
    public async Task Both_sides_of_the_touchpad_can_be_set()
    {
        var service = new FakeService();
        await Run(service, async w =>
        {
            w.Show(1);
            await Settle();
            foreach (var (side, target) in new[] { ("left", 0), ("right", 1) })
                All<ComboBox>(w).Single(c => AutomationProperties.GetName(c) == $"What Touchpad {side} does").SelectedIndex = target;
            await Settle(700);
            var b = service.Settings.Buttons;
            Assert.Equal((XboxButton.A, XboxButton.A, XboxButton.B), (b[PadButton.Touchpad], b[PadButton.TouchpadLeft], b[PadButton.TouchpadRight]));
            service.Send(new LiveInput { Controller = 1, Buttons = 1u << (int)PadButton.TouchpadRight, LeftX = 128, LeftY = 128, RightX = 128, RightY = 128 });
            await Settle();
            Picture(w, "controller-touchpad");
        });
    }
}
