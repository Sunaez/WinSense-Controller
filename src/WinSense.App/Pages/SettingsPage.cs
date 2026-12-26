using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Output;

namespace WinSense.App.Pages;

sealed class SettingsPage : UserControl, IPage
{
    static readonly (string Name, uint Rgb)[] Colours =
    [
        ("Blue", 0x0000FF), ("Light blue", 0x00A0FF), ("Green", 0x00FF00), ("Yellow", 0xFFC000), ("Orange", 0xFF5000),
        ("Red", 0xFF0000), ("Pink", 0xFF0080), ("Purple", 0x8000FF), ("White", 0xFFFFFF),
    ];
    static readonly int[] IdleTimes = [0, 5, 10, 15, 30, 60];

    readonly AppModel model;
    readonly StackPanel all = new() { Margin = new Thickness(28, 24, 28, 24) };
    readonly TextBlock saved = Ui.Announced(), stopped = Ui.Text("The background service isn't running, so settings can't be changed. The Status page can start it.", "Soft");
    readonly StackPanel form = new();
    readonly List<Action<Settings>> fillers = [];
    bool filling;

    public SettingsPage(AppModel model)
    {
        this.model = model;

        Section("When the PC turns on", first: true);
        Check("Work immediately, even at the lock screen", s => s.WorkBeforeSignIn, (s, v) => s with { WorkBeforeSignIn = v });
        Note("Turn this off to wait until someone signs in. You'd then need a keyboard to enter your PIN after a restart.");
        Check("Always use the standard button layout at the lock screen", s => s.StandardLayoutWhenLocked, (s, v) => s with { StandardLayoutWhenLocked = v });
        Note("Stops a changed button from locking you out. It also ignores the stick and trigger settings there.");

        Section("Sticks and triggers");
        Percent("Left stick dead zone", s => s.LeftStickDeadZone, (s, v) => s with { LeftStickDeadZone = v }, SettingsValidator.MaxDeadZone);
        Percent("Right stick dead zone", s => s.RightStickDeadZone, (s, v) => s with { RightStickDeadZone = v }, SettingsValidator.MaxDeadZone);
        Percent("Left trigger dead zone", s => s.LeftTriggerDeadZone, (s, v) => s with { LeftTriggerDeadZone = v }, SettingsValidator.MaxDeadZone);
        Percent("Right trigger dead zone", s => s.RightTriggerDeadZone, (s, v) => s with { RightTriggerDeadZone = v }, SettingsValidator.MaxDeadZone);

        Percent("Triggers count as fully pressed at", s => s.TriggerFullPress, (s, v) => s with { TriggerFullPress = v }, 100, SettingsValidator.MinFullPress);
        Check("Invert left stick up and down", s => s.InvertLeftStick, (s, v) => s with { InvertLeftStick = v });
        Check("Invert right stick up and down", s => s.InvertRightStick, (s, v) => s with { InvertRightStick = v });
        Check("Swap the left and right sticks", s => s.SwapSticks, (s, v) => s with { SwapSticks = v });

        Section("Controller");
        Percent("Rumble strength", s => s.RumbleStrength, (s, v) => s with { RumbleStrength = v }, 100);
        Target("Touchpad click", PadButton.Touchpad);
        Target("Mic button", PadButton.Mic);
        LightBarRows();
        Check("With two or more controllers, show each one's number on its lights", s => s.ShowNumbers, (s, v) => s with { ShowNumbers = v });
        Note("A DualShock 4 uses a colour instead: blue, red, green or pink for 1 to 4. A light bar colour you chose stays.");
        List("Turn off a Bluetooth controller when idle", s => s.BluetoothIdleMinutes, (s, v) => s with { BluetoothIdleMinutes = v },
            s => [.. IdleTimes.Append(s.BluetoothIdleMinutes).Distinct().Order().Select(m => new Choice<int>(m == 0 ? "Never" : m == 60 ? "After 1 hour" : $"After {m} minutes", m))]);

        Section("Battery in other apps");
        Check("Tell Windows the battery level of Bluetooth controllers", s => s.ReportBattery, (s, v) => s with { ReportBattery = v });
        Note("Battery apps that read it from Windows can then show it. The level changes in steps of 10%.");
        Check("Share controllers with other apps", s => s.ShareController, (s, v) => s with { ShareController = v });
        Note("Try this if a battery app still doesn't show your controller, or for one on a cable. Games may then see two controllers, unless HidHide hides the real one from them.");

        Section("Tray icon and notifications");
        Check("Open the tray icon when I sign in", s => s.OpenTrayAtSignIn, (s, v) => s with { OpenTrayAtSignIn = v });
        Check("Tell me when a controller connects", s => s.NotifyConnected, (s, v) => s with { NotifyConnected = v });
        Check("Tell me when the battery is low", s => s.NotifyLowBattery, (s, v) => s with { NotifyLowBattery = v });
        Check("Tell me when there's a problem", s => s.NotifyProblem, (s, v) => s with { NotifyProblem = v });

        Section("Games to warn about");
        Note("Some games don't allow virtual controllers. You get a warning if one of these starts while this is on.");
        Games();

        all.Children.Add(stopped);
        all.Children.Add(form);
        var bar = new Border { Child = saved, Padding = new Thickness(28, 0, 28, 0), Height = 38, BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(0, 1, 0, 0) };
        var layout = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom);
        layout.Children.Add(bar);
        layout.Children.Add(new ScrollViewer { Content = all, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Content = layout;
        saved.VerticalAlignment = VerticalAlignment.Center;
        saved.Text = Idle;

        model.SettingsLoaded += Fill;
        model.StatusChanged += Enable;
        model.SettingsEdited += () => saved.Text = "Saving...";
        model.SettingsSaved += problem => saved.Text = problem is null ? "Saved" : "Not saved. " + problem;
        Fill();
    }

    const string Idle = "Changes are saved as you make them, for everyone who uses this PC.";

    public void SetShown(bool shown)
    {
        saved.Text = Idle;
        if (shown) Fill();
    }

    void Fill()
    {
        filling = true;
        if (model.Settings is { } s) foreach (var fill in fillers) fill(s);
        filling = false;
        Enable();
    }

    void Enable()
    {
        form.Visibility = saved.Visibility = model.Settings is null ? Visibility.Collapsed : Visibility.Visible;
        stopped.Visibility = model.Known && model.Settings is null ? Visibility.Visible : Visibility.Collapsed;
    }

    void Edit(Func<Settings, Settings> change)
    {
        if (!filling) model.Edit(change);
    }

    // --- The kinds of row ---

    void Section(string name, bool first = false) => form.Children.Add(Ui.Heading(name).Margin(0, first ? 0 : 30, 0, 8));

    void Note(string text) => form.Children.Add(Ui.Text(text, "Soft").Margin(0, 2, 0, 6));

    FrameworkElement Line(string label, UIElement control)
    {
        TextBlock text = Ui.Text(label);
        text.VerticalAlignment = VerticalAlignment.Center;
        var row = new Grid { MinHeight = 38 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        row.Children.Add(text.Margin(0, 0, 16));
        row.Children.Add(control.At(0, 1));
        form.Children.Add(row);
        return row;
    }

    FrameworkElement Percent(string label, Func<Settings, int> get, Func<Settings, int, Settings> set, int max, int min = 0)
    {
        var slider = new Slider { Minimum = min, Maximum = max, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center }.Named(label);
        TextBlock value = Ui.Text("0%");
        (value.Width, value.TextAlignment, value.VerticalAlignment) = (52, TextAlignment.Right, VerticalAlignment.Center);
        slider.ValueChanged += (_, e) =>
        {
            value.Text = $"{(int)e.NewValue}%";
            Edit(s => set(s, (int)e.NewValue));
        };
        fillers.Add(s =>
        {
            slider.Value = get(s);
            value.Text = $"{get(s)}%";
        });
        var both = new DockPanel();
        DockPanel.SetDock(value, Dock.Right);
        both.Children.Add(value);
        both.Children.Add(slider);
        return Line(label, both);
    }

    void Check(string label, Func<Settings, bool> get, Func<Settings, bool, Settings> set)
    {
        var box = new CheckBox { Content = Ui.Text(label) }.Named(label).Margin(0, 5, 0, 5);
        box.Click += (_, _) => Edit(s => set(s, box.IsChecked == true));
        fillers.Add(s => box.IsChecked = get(s));
        form.Children.Add(box);
    }

    void List<T>(string label, Func<Settings, T> get, Func<Settings, T, Settings> set, Func<Settings, Choice<T>[]> choices)
    {
        var box = new ComboBox { VerticalAlignment = VerticalAlignment.Center }.Named(label);
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is Choice<T> c) Edit(s => set(s, c.Value)); };
        fillers.Add(s =>
        {
            box.ItemsSource = choices(s);
            box.SelectedItem = choices(s).First(c => Equals(c.Value, get(s)));
        });
        Line(label, box);
    }

    void Target(string label, PadButton button) =>
        List(label, s => s.Buttons[button], (s, v) => s with { Buttons = new(s.Buttons) { [button] = v } }, _ => ControllerPage.Targets);

    // --- Light bar ---

    void LightBarRows()
    {
        var box = new ComboBox { VerticalAlignment = VerticalAlignment.Center }.Named("Light bar colour");
        Line("Light bar", box);

        var hex = new TextBox { Width = 92, MaxLength = 7, HorizontalAlignment = HorizontalAlignment.Left }.Named("Light bar colour code");
        var sample = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(4), BorderBrush = Ui.Brush("Edge"), BorderThickness = new Thickness(1) };
        var code = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        code.Children.Add(sample);
        code.Children.Add(hex.Margin(8, 0));
        FrameworkElement codeRow = Line("Colour code", code);
        FrameworkElement brightness = Percent("Light bar brightness", s => s.LightBar.Brightness, (s, v) => s with { LightBar = s.LightBar with { Brightness = v } }, 100);

        void Show(LightBar bar)
        {
            uint rgb = (uint)(bar.Red << 16 | bar.Green << 8 | bar.Blue);
            var choices = Colours.Select(c => new Choice<uint?>(c.Name, c.Rgb)).Prepend(new("Leave unchanged", null)).ToList();
            if (bar.Change && choices.All(c => c.Value != rgb)) choices.Add(new("Custom", rgb));
            bool before = filling;
            filling = true;
            box.ItemsSource = choices;
            box.SelectedItem = choices.First(c => c.Value == (bar.Change ? rgb : null));
            hex.Text = $"#{rgb:X6}";
            filling = before;
            sample.Background = new SolidColorBrush(Color.FromRgb(bar.Red, bar.Green, bar.Blue));
            codeRow.Visibility = brightness.Visibility = bar.Change ? Visibility.Visible : Visibility.Collapsed;
        }
        void Set(uint? rgb)
        {
            Edit(s => s with
            {
                LightBar = rgb is { } c ? s.LightBar with { Change = true, Red = (byte)(c >> 16), Green = (byte)(c >> 8), Blue = (byte)c } : s.LightBar with { Change = false },
            });
            Show(model.Settings!.LightBar);
        }
        void ReadCode()
        {
            if (filling || model.Settings is null) return;
            string text = hex.Text.Trim().TrimStart('#');
            if (text.Length == 6 && uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint c)) Set(c);
            else Show(model.Settings.LightBar); // not a colour, so show the one in use
        }

        box.SelectionChanged += (_, _) => { if (!filling && box.SelectedItem is Choice<uint?> c) Set(c.Value); };
        hex.LostKeyboardFocus += (_, _) => ReadCode();
        hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) ReadCode(); };
        fillers.Add(s => Show(s.LightBar));
    }

    // --- Games ---

    void Games()
    {
        var name = new TextBox { MaxLength = SettingsValidator.MaxGameLength, Width = 240 }.Named("Program name of the game");
        TextBlock wrong = Ui.Announced("Attention");
        var rows = new StackPanel();
        Button add = Ui.Button("Add game", Add);
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter) Add(); };

        var entry = new StackPanel { Orientation = Orientation.Horizontal };
        entry.Children.Add(name);
        entry.Children.Add(add.Margin(8, 0));
        form.Children.Add(Ui.Text("Program name, such as game.exe").Margin(0, 6, 0, 6));
        form.Children.Add(entry);
        form.Children.Add(wrong.Margin(0, 6));
        form.Children.Add(rows.Margin(0, 6));
        fillers.Add(s => Show(s.WarnGames));

        void Add()
        {
            string game = name.Text.Trim();
            if (game.Length > 0 && !game.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) game += ".exe";
            string[] games = model.Settings?.WarnGames ?? [];
            wrong.Text = game.Length == 0 ? "Type the game's program name first."
                : game.Length > SettingsValidator.MaxGameLength ? "That name is too long."
                : game.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? "Use only the program name, without a folder."
                : games.Contains(game, StringComparer.OrdinalIgnoreCase) ? $"{game} is already in the list."
                : games.Length >= SettingsValidator.MaxGames ? $"The list can hold {SettingsValidator.MaxGames} games."
                : "";
            if (wrong.Text.Length > 0) return;
            name.Text = "";
            Change([.. games, game]);
        }
        void Change(string[] games)
        {
            Edit(s => s with { WarnGames = games });
            Show(games);
        }
        void Show(string[] games)
        {
            rows.Children.Clear();
            foreach (string game in games)
            {
                var row = new DockPanel { MaxWidth = 338, HorizontalAlignment = HorizontalAlignment.Left, Width = 338 };
                Button remove = Ui.Button("Remove", () => { Change([.. model.Settings!.WarnGames.Where(g => g != game)]); name.Focus(); }).Named($"Remove {game}");
                DockPanel.SetDock(remove, Dock.Right);
                TextBlock text = Ui.Text(game);
                (text.VerticalAlignment, text.TextWrapping, text.TextTrimming, text.ToolTip) = (VerticalAlignment.Center, TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, game);
                row.Children.Add(remove);
                row.Children.Add(text.Margin(0, 0, 8));
                rows.Children.Add(row.Margin(0, 4));
            }
        }
    }
}
