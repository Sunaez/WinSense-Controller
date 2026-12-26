using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Ipc;
using WinSense.Core.Output;
using Xunit;
using static WinSense.App.Tests.Stage;

namespace WinSense.App.Tests;

public class WindowTests
{
    public static TheoryData<string, string, string, string> States => new()
    {
        { "working", "Working", "Working. Your DualSense is acting as an Xbox controller.", "Turn off" },
        { "waiting", "Ready", "Ready. Press the PS button on a controller to connect it.", "Turn off" },
        { "off", "Off", "Off. Controllers behave normally.", "Turn on" },
        { "off-until-restart", "Off", "Off. Controllers behave normally.", "Turn on" },
        { "blocked", "Needs attention", "The controller is probably being blocked by DS4Windows.", "Try again" },
        { "blocked-unknown", "Needs attention", "Another program is blocking the controller.", "Try again" },
        { "driver-missing", "Needs attention", "The virtual controller driver isn't installed.", "Repair" },
        { "problem", "Needs attention", "The controller connected, but something went wrong.", "Try again" },
        { "service-stopped", "Needs attention", "The background service isn't running.", "Start service" },
        { "four-controllers", "Working", "Working. 4 controllers are acting as Xbox controllers.", "Turn off" },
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
    public Task Status_says_whether_it_works_and_offers_the_right_button(string name, string word, string sentence, string button) =>
        Run(new FakeService { Status = Make(name) }, w =>
        {
            string words = Words(w);
            if (name is not ("working" or "four-controllers" or "waiting")) Assert.Contains(sentence, words);
            Assert.Contains(word, words.Split('\n'));
            Assert.Single(All<Button>(w), b => b.Content is "Turn off" or "Turn on" or "Try again" or "Repair" or "Start service" && (string)b.Content == button);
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
        Assert.Contains("Ready", Words(w));
    });

    [Fact]
    public async Task A_refusal_is_shown_on_every_page()
    {
        await Run(new FakeService { Refuse = "It couldn't be saved." }, async w =>
        {
            for (int page = 0; page < 3; page++)
            {
                w.Show(page);
                ButtonNamed(w, "Turn off").Press();
                await Settle();
                Assert.Contains("It couldn't be saved.", Words(w));
            }
        });
    }

    static LiveInput Pressed(int id, params PadButton[] buttons) => new()
    {
        Controller = id, Buttons = buttons.Aggregate(0u, (all, b) => all | 1u << (int)b), LeftX = 230, LeftY = 60, RightX = 128, RightY = 128, RightTrigger = 170,
    };

    static LiveInput Resting(int id) => new() { Controller = id, LeftX = 128, LeftY = 128, RightX = 128, RightY = 128 };

    static Button Spot(DependencyObject root, string name) => All<Button>(root).Single(b => b.Content is null && AutomationProperties.GetName(b).StartsWith(name + ":"));
    static T Named<T>(DependencyObject root, string name) where T : DependencyObject => All<T>(root).Single(c => AutomationProperties.GetName(c) == name);

    [Fact]
    public async Task Every_connected_controller_moves_whether_it_is_chosen_or_not()
    {
        var service = new FakeService { Status = Make("four-controllers") };
        await Run(service, async w =>
        {
            Assert.True(service.Asked.Last(r => r.Type == RequestType.SubscribeInput).Live);
            GamepadView[] tiles = [.. All<RadioButton>(w).Where(r => r.GroupName == "Connected").Select(r => All<GamepadView>(r).Single())];
            GamepadView large = All<PadMap>(w).Single().View;
            Assert.Equal(4, tiles.Length);
            service.Send(Resting(1), Pressed(2, PadButton.Circle, PadButton.L1), Pressed(3, PadButton.TouchpadLeft, PadButton.DpadUp), Pressed(4, PadButton.Touchpad));
            await Settle();
            Assert.Equal([1, 2, 3, 4], tiles.Select(t => t.Input!.Controller));
            Assert.NotEqual(0u, tiles[1].Input!.Buttons);
            Assert.Equal(1, large.Input!.Controller);
            Picture(w, "controllers-four");

            RadioButton second = All<RadioButton>(w).Where(r => r.GroupName == "Connected").ElementAt(1);
            second.IsChecked = true;
            await Settle();
            Assert.Equal(2, large.Input!.Controller);
            Assert.Contains("Circle acts as B", Words(w));
            Assert.Contains("L1 acts as Left bumper", Words(w));
            Picture(w, "controllers-second");

            service.Send(); // nothing to show, for example because the PC was locked
            await Settle();
            Assert.All([large, .. tiles], t => Assert.Null(t.Input));
            w.Show(1);
            await Settle();
            Assert.False(service.Asked.Last(r => r.Type == RequestType.SubscribeInput).Live);
        });
    }

    [Fact]
    public async Task Pointing_at_a_button_says_what_it_does_and_clicking_changes_it()
    {
        var service = new FakeService();
        await Run(service, async w =>
        {
            Assert.DoesNotContain("Reset buttons", All<Button>(w).Select(b => b.Content));
            Assert.DoesNotContain(All<ComboBox>(w), c => AutomationProperties.GetName(c).StartsWith("What "));
            PadMap map = All<PadMap>(w).Single();
            // The mouse and the keyboard go the same way.
            w.Activate();
            Spot(w, "Cross").Focus();
            await Settle();
            Assert.Equal(PadButton.Cross, map.View.Pointed);
            Assert.Equal("Cross acts as\nA", Words(map));
            Picture(w, "controller-pointed");
            await Settle(1300); // the status comes in every second
            Assert.Equal("Cross acts as\nA", Words(map));

            Spot(w, "Cross").Press();
            await Settle();
            ComboBox does = Named<ComboBox>(w, "What Cross does");
            Assert.Equal("A", does.SelectedItem.ToString());
            await Settle(1300);
            Assert.True(does.IsDropDownOpen);
            does.SelectedItem = PadNames.Targets.First(t => t.Value == XboxButton.B);
            does.IsDropDownOpen = false;
            await Settle(700);
            Assert.Equal(XboxButton.B, service.Settings.For("0000000000000001").Buttons[PadButton.Cross]);
            Assert.Equal(XboxButton.A, service.Settings.Buttons[PadButton.Cross]);
            Assert.Contains(PadButton.Cross, map.View.Changed);
            Assert.Equal("Cross: B", AutomationProperties.GetName(Spot(w, "Cross")));
            Picture(w, "controller-changed");

            foreach (var (side, target) in new[] { ("left", XboxButton.X), ("right", XboxButton.Y) })
            {
                Spot(w, "Touchpad " + side).Press();
                await Settle();
                Named<ComboBox>(w, $"What Touchpad {side} does").SelectedItem = PadNames.Targets.First(t => t.Value == target);
            }
            await Settle(700);
            var b = service.Settings.For("0000000000000001").Buttons;
            Assert.Equal((XboxButton.X, XboxButton.X, XboxButton.Y), (b[PadButton.Touchpad], b[PadButton.TouchpadLeft], b[PadButton.TouchpadRight]));

            ButtonNamed(w, "Reset buttons").Press();
            await Settle(700);
            Assert.Equal(XboxButton.A, service.Settings.For("0000000000000001").Buttons[PadButton.Cross]);
            Assert.Empty(map.View.Changed);
        });
    }

    [Fact]
    public Task Every_button_on_the_drawing_can_be_reached_with_the_arrow_keys() => Run(new FakeService(), w =>
    {
        w.Activate();
        Button[] spots = [.. All<Button>(All<PadMap>(w).Single())];
        Assert.Equal(20, spots.Length);
        var reached = new HashSet<Button> { spots[0] };
        var todo = new Queue<Button>(reached);
        while (todo.TryDequeue(out Button? now))
            foreach (var way in new[] { FocusNavigationDirection.Left, FocusNavigationDirection.Right, FocusNavigationDirection.Up, FocusNavigationDirection.Down })
                if (now.PredictFocus(way) is Button next && reached.Add(next)) todo.Enqueue(next);
        Assert.Empty(spots.Except(reached).Select(AutomationProperties.GetName));
        return Task.CompletedTask;
    });

    [Fact]
    public async Task A_dualshock_4_has_no_mic_button_and_one_touchpad_button()
    {
        var service = new FakeService();
        service.Status = service.Status! with { Controllers = [FakeService.Pad(1) with { Model = PadModel.DualShock4 }] };
        await Run(service, async w =>
        {
            string[] names = [.. All<Button>(All<PadMap>(w).Single()).Select(b => AutomationProperties.GetName(b).Split(':')[0])];
            Assert.Equal(18, names.Length);
            Assert.Contains("Share", names);
            Assert.Contains("Touchpad", names);
            service.Send(Pressed(1, PadButton.Touchpad, PadButton.Create));
            await Settle();
            Picture(w, "controller-dualshock-4");
        });
    }

    [Fact]
    public async Task Opening_the_window_changes_nothing_and_edits_are_saved_once()
    {
        var service = new FakeService();
        await Run(service, async w =>
        {
            w.Show(1);
            await Settle(200);
            Picture(w, "settings");
            w.Show(0);
            await Settle(700);
            Assert.DoesNotContain(service.Asked, r => r.Type == RequestType.SetSettings);

            foreach (int v in new[] { 90, 80, 60 }) Named<Slider>(w, "Rumble strength").Value = v;
            Named<ComboBox>(w, "Light bar colour").SelectedIndex = 3;
            Named<Slider>(w, "Left stick dead zone").Value = 12;
            Named<Slider>(w, "R2 dead zone").Value = 10;
            Named<Slider>(w, "Triggers count as fully pressed at").Value = 80;
            await Settle(700);
            Assert.Single(service.Asked, r => r.Type == RequestType.SetSettings);
            PadSettings own = service.Settings.For("0000000000000001");
            Assert.Equal((60, 12, 10, 80), (own.RumbleStrength, own.LeftStickDeadZone, own.RightTriggerDeadZone, own.TriggerFullPress));
            Assert.True(own.LightBar is { Change: true, Red: 0, Green: 255, Blue: 0 });
            Assert.Contains("Saved", Words(w));
            service.Send(Pressed(1, PadButton.R1));
            await Settle();
            Picture(w, "controller-settings-1");
            ScrollViewer scroll = All<ScrollViewer>(w).Last(s => s.ScrollableHeight > 0);
            scroll.ScrollToEnd();
            await Settle();
            Picture(w, "controller-settings-2");
            ButtonNamed(w, "Test rumble").Press();
            await Settle();
            Assert.Contains(service.Asked, r => r is { Type: RequestType.TestRumble, Controller: 1 });
        });
    }

    [Fact]
    public async Task Each_controller_has_its_own_settings_and_a_reset_can_be_undone()
    {
        const string first = "0000000000000001", second = "0000000000000002";
        var service = new FakeService();
        service.Status = service.Status! with { Controllers = [FakeService.Pad(1), FakeService.Pad(2, ConnectionType.Usb)] };
        service.Settings.LeftStickDeadZone = 4;
        await Run(service, async w =>
        {
            RadioButton[] tiles = [.. All<RadioButton>(w).Where(r => r.GroupName == "Connected")];
            Slider slider = Named<Slider>(w, "Left stick dead zone");
            Assert.Equal(4, slider.Value);
            slider.Value = 12;
            tiles[1].IsChecked = true;
            Assert.Equal(4, slider.Value);
            slider.Value = 20;
            tiles[0].IsChecked = true;
            Assert.Equal(12, slider.Value);
            await Settle(700);
            Assert.Equal((4, 12, 20), (service.Settings.LeftStickDeadZone, service.Settings.For(first).LeftStickDeadZone, service.Settings.For(second).LeftStickDeadZone));

            ButtonNamed(w, "Reset this controller").Press();
            Assert.Equal(0, slider.Value);
            ButtonNamed(w, "Undo the reset").Press();
            Assert.Equal(12, slider.Value);
            ButtonNamed(w, "Reset this controller").Press();
            await Settle(700);
            Assert.Equal((4, 0, 20), (service.Settings.LeftStickDeadZone, service.Settings.For(first).LeftStickDeadZone, service.Settings.For(second).LeftStickDeadZone));

            // With none connected, this is what a new controller starts with.
            service.Status = service.Status! with { State = ServiceState.Waiting, Controllers = [] };
            await Settle(1300);
            Assert.Equal(4, slider.Value);
            Assert.Contains("for the first time", Words(w));
            slider.Value = 6;
            await Settle(700);
            Assert.Equal((6, 2), (service.Settings.LeftStickDeadZone, service.Settings.Controllers.Count));
        });
    }

    [Fact]
    public async Task Games_can_be_added_and_removed_but_not_with_a_folder()
    {
        var service = new FakeService();
        await Run(service, async w =>
        {
            w.Show(1);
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
        for (int page = 0; page < 2; page++)
        {
            w.Show(page);
            await Settle();
            Assert.Contains("The background service isn't running", Words(w));
            Assert.Contains("ettings can't be changed", Words(w));
            Assert.Empty(All<Slider>(w));
            Assert.Empty(All<CheckBox>(w));
        }
    });

    [Fact]
    public async Task Logs_are_newest_first_and_can_be_filtered()
    {
        string folder = SampleLog();
        await Run(new FakeService(), async w =>
        {
            w.Show(2);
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

    [Theory, InlineData(0), InlineData(1), InlineData(2)]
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
        // The drawing is one stop, and the arrow keys go from button to button.
        if (page == 0) Assert.Contains(reached, r => r is Button { Content: null });
        Assert.Empty(wanted.Where(c => c is not Button { Content: null }).Except(reached.OfType<UIElement>()).Select(UIElementName));
    });

    static string UIElementName(UIElement e) => AutomationProperties.GetName(e) is { Length: > 0 } n ? n : (e as ContentControl)?.Content as string ?? "";

    [Theory, InlineData(800, 520), InlineData(1300, 850)]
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
    public Task Sharing_by_choice_gives_no_warning()
    {
        var service = new FakeService { Status = Make("four-controllers") };
        service.Settings = service.Settings with { ShareController = true };
        return Run(service, w =>
        {
            All<RadioButton>(w).Where(r => r.GroupName == "Connected").ElementAt(2).IsChecked = true;
            Assert.DoesNotContain("Another program has it open too", Words(w));
            return Task.CompletedTask;
        });
    }

    static Color Colour(object brush) => ((SolidColorBrush)brush).Color;
    static Color Rgb(uint c) => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);

    [Fact]
    public async Task The_window_has_the_colour_of_controller_1_and_each_section_that_of_its_controller()
    {
        static Func<PadSettings, PadSettings> Light(byte r, byte g, byte b) => p => p with { LightBar = new LightBar { Change = true, Red = r, Green = g, Blue = b } };
        Color green = Rgb(0x00FF00), orange = Rgb(0xFF5000), pink = Rgb(0xF49AD8);
        var service = new FakeService { Status = Make("four-controllers") };
        service.Settings = service.Settings.With("0000000000000001", Light(0, 255, 0)).With("0000000000000002", Light(255, 80, 0));
        await Run(service, async w =>
        {
            RadioButton[] tiles = [.. All<RadioButton>(w).Where(r => r.GroupName == "Connected")];
            GamepadView large = All<PadMap>(w).Single().View;
            CheckBox turbo = All<CheckBox>(w).Single(c => AutomationProperties.GetName(c).StartsWith("Turbo"));
            Color Box(CheckBox c) => Colour(All<Border>(c).First().Background);
            Assert.Equal([green, orange, Rgb(0x5FD3A0), pink], tiles.Select(t => Colour(t.Tag)));
            Assert.Equal((green, green, green), (Colour(w.FindResource("Accent")), Colour(large.Colour), Box(turbo)));

            tiles[1].IsChecked = true;
            service.Send(Pressed(1, PadButton.Cross), Pressed(2, PadButton.Cross, PadButton.R1));
            await Settle();
            Assert.Equal((orange, orange, orange), (Colour(All<GamepadView>(tiles[1]).Single().Colour), Colour(large.Colour), Box(turbo)));
            Assert.Equal((green, orange), (Colour(w.FindResource("Accent")), Colour(turbo.FindResource("Accent"))));
            w.Activate();
            Named<Slider>(w, "Left stick dead zone").Focus();
            await Settle();
            Picture(w, "colours-second");

            // Choosing another colour shows at once, everywhere it belongs.
            Named<ComboBox>(w, "Light bar colour").SelectedIndex = 8; // purple, which is too dark for text as it is
            await Settle();
            Color purple = Colour(large.Colour);
            Assert.Equal((purple, purple, green), (Box(turbo), Colour(tiles[1].Tag), Colour(w.FindResource("Accent"))));
            Assert.NotEqual(orange, purple);
            tiles[0].IsChecked = true;
            Named<ComboBox>(w, "Light bar colour").SelectedIndex = 1; // blue
            await Settle();
            Color blue = Colour(large.Colour);
            Assert.Equal(blue, Colour(w.FindResource("Accent")));
            Picture(w, "colours-blue");
            w.Show(1);
            await Settle();
            Assert.Equal(Colour(large.Colour), Box(All<CheckBox>(w).First(c => c.IsChecked == true)));
            Picture(w, "colours-settings");

            // Controller 1 is gone, but the window doesn't change colour for that.
            service.Status = service.Status! with { Controllers = [.. service.Status.Controllers.Skip(1)] };
            await Settle(1300);
            Assert.Equal(blue, Colour(w.FindResource("Accent")));
        });
    }

    [Fact]
    public void Every_chosen_colour_can_be_seen_and_readable_ones_stay_the_same()
    {
        foreach (uint c in new uint[] { 0x00FF00, 0xFFC000, 0xFFFFFF, 0x00A0FF }) Assert.Equal(c, Palette.Readable(c));
        for (uint r = 0; r <= 255; r += 51)
            for (uint g = 0; g <= 255; g += 51)
                for (uint b = 0; b <= 255; b += 51)
                    Assert.True(Palette.Luminance(Palette.Readable(r << 16 | g << 8 | b)) >= Palette.Enough, $"{r},{g},{b}");
        uint blue = Palette.Readable(0x0000FF);
        Assert.True((blue & 255) > 240 && (blue >> 8 & 255) > (blue >> 16 & 255), $"{blue:X6} isn't blue any more.");
    }

    [Fact]
    public async Task Each_stick_can_be_raw_or_circular_and_turbo_shows_its_colours()
    {
        var service = new FakeService();
        await Run(service, async w =>
        {
            ComboBox left = Named<ComboBox>(w, "Left stick range"), right = Named<ComboBox>(w, "Right stick range");
            Assert.Equal(("Raw", "Raw"), (left.SelectedItem.ToString(), right.SelectedItem.ToString()));
            right.SelectedIndex = 1;
            Named<ComboBox>(w, "Light bar colour").SelectedIndex = 3; // green
            await Settle(700);
            PadSettings own = service.Settings.For("0000000000000001");
            Assert.Equal((false, true), (own.LeftStickCircular, own.RightStickCircular));
            var steps = All<System.Windows.Controls.Primitives.UniformGrid>(w).Single(g => All<TextBlock>(g).Any(t => t.Text == "12 a second"));
            Assert.Equal([Rgb(0x00FF00), Rgb(Palette.Readable(0x0080FF)), Rgb(0xFF00FF), Rgb(0xFF8000)], All<Border>(steps).Select(b => Colour(b.Background)));
            service.Send(new LiveInput { Controller = 1, LeftX = 250, LeftY = 5, RightX = 250, RightY = 5 }); // both in the corner
            await Settle();
            Picture(w, "controller-range");
            All<ScrollViewer>(w).Last(s => s.ScrollableHeight > 0).ScrollToVerticalOffset(330);
            await Settle();
            Picture(w, "controller-turbo");
            ButtonNamed(w, "Reset this controller").Press();
            Assert.Equal("Raw", right.SelectedItem.ToString());
        });
    }

    [Fact]
    public async Task Scrolling_follows_how_far_the_wheel_turned()
    {
        Assert.Equal(32, App.WheelDistance(120, 3, 500));
        Assert.Equal(500, App.WheelDistance(120, -1, 500));
        await Run(new FakeService(), async w =>
        {
            w.Show(1);
            await Settle();
            ScrollViewer view = All<ScrollViewer>(w).First(s => s.ScrollableHeight > 0);
            double notch = App.WheelDistance(120, SystemParameters.WheelScrollLines, view.ViewportHeight);
            void Turn(int delta) => ((UIElement)view.Content).RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = UIElement.MouseWheelEvent });
            Turn(-120);
            Assert.Equal(notch, view.VerticalOffset, 1.0);
            for (int i = 0; i < 12; i++) Turn(-10); // a touchpad: the same distance in small pieces
            Assert.Equal(2 * notch, view.VerticalOffset, 1.0);
            Turn(240);
            Assert.Equal(0, view.VerticalOffset);
        });
    }
}
