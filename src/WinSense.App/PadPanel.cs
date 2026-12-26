using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Ipc;
using WinSense.Core.Output;

namespace WinSense.App;

/// <summary>The settings of one controller, next to what its sticks and triggers are doing.</summary>
sealed class PadPanel : StackPanel
{
    static readonly (string Name, uint Rgb)[] Colours =
    [
        ("Blue", 0x0000FF), ("Light blue", 0x00A0FF), ("Green", 0x00FF00), ("Yellow", 0xFFC000), ("Orange", 0xFF5000),
        ("Red", 0xFF0000), ("Pink", 0xFF0080), ("Purple", 0x8000FF), ("White", 0xFFFFFF),
    ];
    static readonly Choice<bool>[] Ranges = [new("Raw", false), new("Circular", true)];
    static readonly int[] IdleTimes = [0, 5, 10, 15, 30, 60];

    readonly Form<PadSettings> form;
    readonly StickScope[] sticks = [new(), new()];
    readonly TriggerScope[] triggers = [new(), new()];
    readonly UniformGrid turboSteps = new() { Rows = 1 };
    readonly Border[] turboColours = new Border[4];
    readonly Button rumble, reset;
    readonly TextBlock rumbleResult = Ui.Announced("Attention"), triggerHeading;
    PadSettings? before; // what the last reset took away, until something else is changed
    PadSettings? now;

    /// <summary>Makes a change to the controller that is shown.</summary>
    public event Action<Func<PadSettings, PadSettings>>? Edited;
    public event Func<Task<string?>>? RumbleAsked;

    public PadPanel()
    {
        form = new Form<PadSettings>(this, change =>
        {
            before = null;
            Edited?.Invoke(change);
        }) { ControlWidth = 190 };

        form.Section("Sticks", first: true);
        Grid pair = Pair();
        StackPanel left = Column(pair, 0), right = Column(pair, 1);
        left.Children.Add(Ui.Text("Left"));
        right.Children.Add(Ui.Text("Right"));
        left.Children.Add(sticks[0].Margin(0, 6, 0, 4));
        right.Children.Add(sticks[1].Margin(0, 6, 0, 4));
        left.Children.Add(form.Choose("Left stick range", p => p.LeftStickCircular, (p, v) => p with { LeftStickCircular = v }, _ => Ranges).Margin(0, 4, 0, 10));
        right.Children.Add(form.Choose("Right stick range", p => p.RightStickCircular, (p, v) => p with { RightStickCircular = v }, _ => Ranges).Margin(0, 4, 0, 10));
        form.OnFill(p => (sticks[0].Circular, sticks[1].Circular) = (p.LeftStickCircular, p.RightStickCircular));
        left.Children.Add(Ui.Text("Dead zone", "Soft"));
        right.Children.Add(Ui.Text("Dead zone", "Soft"));
        left.Children.Add(form.Slider("Left stick dead zone", p => p.LeftStickDeadZone, (p, v) => p with { LeftStickDeadZone = v }, SettingsValidator.MaxDeadZone, shown: v => sticks[0].DeadZone = v));
        right.Children.Add(form.Slider("Right stick dead zone", p => p.RightStickDeadZone, (p, v) => p with { RightStickDeadZone = v }, SettingsValidator.MaxDeadZone, shown: v => sticks[1].DeadZone = v));
        form.Check("Flip up and down", p => p.InvertLeftStick, (p, v) => p with { InvertLeftStick = v }, "Flip the left stick up and down", left);
        form.Check("Flip up and down", p => p.InvertRightStick, (p, v) => p with { InvertRightStick = v }, "Flip the right stick up and down", right);
        form.Check("Swap the left and right sticks", p => p.SwapSticks, (p, v) => p with { SwapSticks = v });
        form.Note("Raw sends exactly what the stick reports, which reaches further into the corners. Circular reaches equally far in every direction.");

        triggerHeading = form.Section("Triggers");
        pair = Pair();
        (left, right) = (Column(pair, 0), Column(pair, 1));
        left.Children.Add(Ui.Text("L2"));
        right.Children.Add(Ui.Text("R2"));
        left.Children.Add(triggers[0].Margin(0, 6, 0, 8));
        right.Children.Add(triggers[1].Margin(0, 6, 0, 8));
        left.Children.Add(Ui.Text("Dead zone", "Soft"));
        right.Children.Add(Ui.Text("Dead zone", "Soft"));
        left.Children.Add(form.Slider("L2 dead zone", p => p.LeftTriggerDeadZone, (p, v) => p with { LeftTriggerDeadZone = v }, SettingsValidator.MaxDeadZone, shown: v => triggers[0].DeadZone = v));
        right.Children.Add(form.Slider("R2 dead zone", p => p.RightTriggerDeadZone, (p, v) => p with { RightTriggerDeadZone = v }, SettingsValidator.MaxDeadZone, shown: v => triggers[1].DeadZone = v));
        Children.Add(Ui.Text("Counts as fully pressed at", "Soft").Margin(0, 8));
        Children.Add(form.Slider("Triggers count as fully pressed at", p => p.TriggerFullPress, (p, v) => p with { TriggerFullPress = v }, 100, SettingsValidator.MinFullPress,
            v => triggers[0].Full = triggers[1].Full = v));
        form.Check("Turbo: hold PS and pull L2 or R2", p => p.Turbo, (p, v) => p with { Turbo = v }).Margin(0, 10, 0, 5);
        Children.Add(turboSteps.Margin(0, 4, 0, 6));
        for (int step = 0; step < 4; step++)
        {
            var bar = turboColours[step] = new Border { Height = 6, CornerRadius = new CornerRadius(3) };
            TextBlock rate = Ui.Text(step == 0 ? "Off" : $"{Turbo.Rates[step]} a second", "Soft", 12);
            var one = new StackPanel();
            one.Children.Add(bar);
            one.Children.Add(rate.Margin(0, 4));
            turboSteps.Children.Add(one.Margin(0, 0, 8));
        }
        form.OnFill(p => turboSteps.Visibility = p.Turbo ? Visibility.Visible : Visibility.Collapsed);
        form.Note("Each pull goes one step on. The light bar flashes in that step's colour when you choose it and while you use it. PS then acts when you let go of it.");

        form.Section("Rumble");
        form.Line("Strength", form.Slider("Rumble strength", p => p.RumbleStrength, (p, v) => p with { RumbleStrength = v }, 100));
        rumble = Ui.Button("Test rumble", async () =>
        {
            if (RumbleAsked is not { } ask) return;
            rumble!.IsEnabled = false;
            rumbleResult.Text = await ask() ?? "";
            rumble.IsEnabled = true;
        });
        Children.Add(rumble.Margin(0, 6));
        Children.Add(rumbleResult.Margin(0, 4));

        form.Section("Light bar");
        LightBarRows();

        form.Section("Battery");
        form.List("Turn off when unused", p => p.BluetoothIdleMinutes, (p, v) => p with { BluetoothIdleMinutes = v },
            p => [.. IdleTimes.Append(p.BluetoothIdleMinutes).Distinct().Order().Select(m => new Choice<int>(m == 0 ? "Never" : m == 60 ? "After 1 hour" : $"After {m} minutes", m))]);
        form.Note("Only works on Bluetooth.");

        reset = Ui.Button("Reset this controller", () =>
        {
            PadSettings? back = before, old = now;
            Edited?.Invoke(p => back ?? p.Standard());
            before = back is null ? old : null;
            NameReset();
        });
        Children.Add(reset.Margin(0, 28, 0, 8));
    }

    Grid Pair()
    {
        var pair = new Grid();
        foreach (double width in new[] { 1.0, 0, 1 }) pair.ColumnDefinitions.Add(new ColumnDefinition { Width = width == 0 ? new GridLength(24) : new GridLength(1, GridUnitType.Star) });
        Children.Add(pair);
        return pair;
    }

    static StackPanel Column(Grid pair, int side)
    {
        var column = new StackPanel().At(0, side * 2);
        pair.Children.Add(column);
        return column;
    }

    /// <param name="other">True when this is another controller than before.</param>
    /// <param name="light">What the light bar normally shows.</param>
    public void Show(PadSettings settings, Brush colour, LightBar light, bool other)
    {
        if (other)
        {
            before = null;
            rumbleResult.Text = "";
        }
        now = settings;
        foreach (StickScope s in sticks) s.Colour = colour;
        foreach (TriggerScope t in triggers) t.Colour = colour;
        form.Fill(settings);
        LightBar[] lights = [light, .. LightColours.Turbo(light)];
        for (int i = 0; i < lights.Length; i++) turboColours[i].Background = Palette.Of(lights[i]);
        NameReset();
    }

    void NameReset()
    {
        reset.Content = before is null ? "Reset this controller" : "Undo the reset";
        reset.IsEnabled = before is not null || now is null || !IsStandard(now);
    }

    static bool IsStandard(PadSettings p)
    {
        PadSettings plain = p.Plain(), standard = new();
        return plain.Buttons.Count == standard.Buttons.Count && plain.Buttons.All(b => standard.Buttons[b.Key] == b.Value) && plain with { Buttons = standard.Buttons } == standard;
    }

    public void ShowConnection(ControllerStatus? c) => rumble.IsEnabled = c is { RumbleAvailable: true };

    public void ShowInput(LiveInput? input)
    {
        sticks[0].Show(input?.LeftX ?? 128, input?.LeftY ?? 128);
        sticks[1].Show(input?.RightX ?? 128, input?.RightY ?? 128);
        triggers[0].Show(input?.LeftTrigger ?? 0);
        triggers[1].Show(input?.RightTrigger ?? 0);
    }

    public void GoToTriggers() => triggers[0].BringIntoView();

    void LightBarRows()
    {
        var box = new ComboBox { VerticalAlignment = VerticalAlignment.Center }.Named("Light bar colour");
        form.Line("Colour", box);

        var hex = new TextBox { Width = 92, MaxLength = 7, HorizontalAlignment = HorizontalAlignment.Left }.Named("Light bar colour code");
        var sample = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(4), BorderBrush = Ui.Brush("Edge"), BorderThickness = new Thickness(1) };
        var code = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        code.Children.Add(sample);
        code.Children.Add(hex.Margin(8, 0));
        FrameworkElement codeRow = form.Line("Colour code", code);
        FrameworkElement brightness = form.Percent("Brightness", p => p.LightBar.Brightness, (p, v) => p with { LightBar = p.LightBar with { Brightness = v } }, 100);
        LightBar shown = new();
        bool showing = false;

        void Show(LightBar bar)
        {
            shown = bar;
            uint rgb = (uint)(bar.Red << 16 | bar.Green << 8 | bar.Blue);
            var choices = Colours.Select(c => new Choice<uint?>(c.Name, c.Rgb)).Prepend(new("Leave unchanged", null)).ToList();
            if (bar.Change && choices.All(c => c.Value != rgb)) choices.Add(new("Custom", rgb));
            showing = true;
            if (box.ItemsSource is not List<Choice<uint?>> old || !old.SequenceEqual(choices)) box.ItemsSource = choices; // or an open list would close
            box.SelectedItem = choices.First(c => c.Value == (bar.Change ? rgb : null));
            hex.Text = $"#{rgb:X6}";
            showing = false;
            sample.Background = new SolidColorBrush(Color.FromRgb(bar.Red, bar.Green, bar.Blue));
            codeRow.Visibility = brightness.Visibility = bar.Change ? Visibility.Visible : Visibility.Collapsed;
        }
        void Set(uint? rgb)
        {
            LightBar next = rgb is { } c ? shown with { Change = true, Red = (byte)(c >> 16), Green = (byte)(c >> 8), Blue = (byte)c } : shown with { Change = false };
            form.Edit(p => p with { LightBar = next with { Brightness = p.LightBar.Brightness } });
            Show(next);
        }
        void ReadCode()
        {
            string text = hex.Text.Trim().TrimStart('#');
            if (text.Length == 6 && uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint c) && $"#{c:X6}" != $"#{shown.Red:X2}{shown.Green:X2}{shown.Blue:X2}") Set(c);
            else Show(shown); // not a new colour, so show the one in use
        }

        box.SelectionChanged += (_, _) => { if (!showing && !form.Filling && box.SelectedItem is Choice<uint?> c) Set(c.Value); };
        hex.LostKeyboardFocus += (_, _) => ReadCode();
        hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) ReadCode(); };
        form.OnFill(p => Show(p.LightBar));
    }
}
