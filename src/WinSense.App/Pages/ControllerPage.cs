using System.Windows;
using System.Windows.Controls;
using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Ipc;
using WinSense.Core.Output;

namespace WinSense.App.Pages;

sealed class ControllerPage : UserControl, IPage
{
    static readonly (DualSenseButton Button, string Name)[] Buttons =
    [
        (DualSenseButton.Cross, "Cross"), (DualSenseButton.Circle, "Circle"), (DualSenseButton.Square, "Square"), (DualSenseButton.Triangle, "Triangle"),
        (DualSenseButton.L1, "L1"), (DualSenseButton.R1, "R1"), (DualSenseButton.L3, "L3"), (DualSenseButton.R3, "R3"),
        (DualSenseButton.DpadUp, "D-pad up"), (DualSenseButton.DpadDown, "D-pad down"), (DualSenseButton.DpadLeft, "D-pad left"), (DualSenseButton.DpadRight, "D-pad right"),
        (DualSenseButton.Create, "Create"), (DualSenseButton.Options, "Options"), (DualSenseButton.PS, "PS button"),
        (DualSenseButton.Touchpad, "Touchpad click"), (DualSenseButton.Mic, "Mic button"),
    ];

    internal static readonly Choice<XboxButton>[] Targets =
    [
        new("A", XboxButton.A), new("B", XboxButton.B), new("X", XboxButton.X), new("Y", XboxButton.Y),
        new("Left bumper", XboxButton.LeftBumper), new("Right bumper", XboxButton.RightBumper),
        new("Left stick press", XboxButton.LeftStick), new("Right stick press", XboxButton.RightStick),
        new("D-pad up", XboxButton.DpadUp), new("D-pad down", XboxButton.DpadDown), new("D-pad left", XboxButton.DpadLeft), new("D-pad right", XboxButton.DpadRight),
        new("View", XboxButton.View), new("Menu", XboxButton.Menu), new("Xbox button", XboxButton.Xbox), new("Nothing", XboxButton.None),
    ];

    sealed record Row(Border Line, TextBlock Name, ComboBox Box);

    readonly AppModel model;
    readonly GamepadView pad = new GamepadView().Named("Picture of the controller");
    readonly TextBlock hint = Ui.Text("", "Soft"), rumbleResult = Ui.Announced(), saved = Ui.Announced();
    readonly ComboBox which = new ComboBox { Visibility = Visibility.Collapsed }.Named("Controller to show");
    readonly Button rumble, reset;
    readonly Dictionary<DualSenseButton, Row> rows = [];
    readonly StackPanel list = new();
    uint pressed;
    bool shown, filling;

    public ControllerPage(AppModel model)
    {
        this.model = model;
        rumble = Ui.Button("Test rumble", async () =>
        {
            if (Chosen is not { } c) return;
            rumble!.IsEnabled = false;
            rumbleResult.Text = await model.DoAsync(new Request { Type = RequestType.TestRumble, Controller = c.Id }) ?? "";
        });
        reset = Ui.Button("Reset buttons", () =>
        {
            model.Edit(s => s with { Buttons = Settings.StandardButtons() });
            Fill();
        });

        foreach (var (button, name) in Buttons) list.Children.Add(MakeRow(button, name));

        var left = new StackPanel();
        left.Children.Add(which.Margin(0, 0, 0, 14));
        left.Children.Add(pad);
        left.Children.Add(hint.Margin(0, 16));
        left.Children.Add(rumble.Margin(0, 16));
        left.Children.Add(rumbleResult.Margin(0, 8));

        var foot = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(reset, Dock.Left);
        saved.VerticalAlignment = VerticalAlignment.Center;
        foot.Children.Add(reset);
        foot.Children.Add(saved.Margin(12, 0));

        var right = new DockPanel();
        DockPanel.SetDock(foot, Dock.Bottom);
        right.Children.Add(foot);
        right.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });

        var grid = new Grid { Margin = new Thickness(28, 24, 20, 20) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 460 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.12, GridUnitType.Star) });
        grid.Children.Add(new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        grid.Children.Add(right.At(0, 2));
        Content = grid;

        which.SelectionChanged += (_, _) => { if (!filling) Update(); };
        model.StatusChanged += Update;
        model.SettingsLoaded += Fill;
        model.SettingsEdited += () => { if (!shown) Fill(); };
        model.SettingsSaved += problem => saved.Text = problem ?? "Saved";
        model.Input += ShowInput;
        Fill();
        Update();
    }

    Border MakeRow(DualSenseButton button, string name)
    {
        TextBlock text = Ui.Text(name);
        text.VerticalAlignment = VerticalAlignment.Center;
        var box = new ComboBox { ItemsSource = Targets, Width = 142 }.Named($"What {name} does");
        box.SelectionChanged += (_, _) =>
        {
            if (filling || box.SelectedItem is not Choice<XboxButton> choice) return;
            saved.Text = "";
            model.Edit(s => s with { Buttons = new(s.Buttons) { [button] = choice.Value } });
            Emphasise();
        };
        DockPanel.SetDock(box, Dock.Right);
        var row = new DockPanel();
        row.Children.Add(box);
        row.Children.Add(text);
        var line = new Border { Child = row, Padding = new Thickness(8, 4, 8, 4), CornerRadius = new CornerRadius(4) };
        rows[button] = new Row(line, text, box);
        return line;
    }

    ControllerStatus? Chosen
    {
        get
        {
            ControllerStatus[] all = model.Status?.Controllers ?? [];
            return all.FirstOrDefault(c => c.Id == (which.SelectedItem as Choice<int>)?.Value) ?? all.FirstOrDefault();
        }
    }

    public void SetShown(bool value)
    {
        shown = value;
        if (value) Fill();
        (saved.Text, rumbleResult.Text) = ("", "");
        if (!value) ShowInput(null);
        Update();
    }

    void Fill()
    {
        filling = true;
        foreach (var (button, row) in rows)
        {
            row.Box.IsEnabled = model.Settings is not null;
            row.Box.SelectedItem = model.Settings is { } s ? Targets.First(t => t.Value == s.Buttons[button]) : null;
        }
        filling = false;
        Emphasise();
    }

    // Changed buttons stand out in weight, so it is clear what "Reset buttons" would undo.
    void Emphasise()
    {
        var standard = Settings.StandardButtons();
        bool any = false;
        foreach (var (button, row) in rows)
        {
            bool changed = model.Settings is { } s && s.Buttons[button] != standard[button];
            row.Name.FontWeight = row.Box.FontWeight = changed ? FontWeights.SemiBold : FontWeights.Normal;
            any |= changed;
        }
        reset.IsEnabled = any;
    }

    void Update()
    {
        ControllerStatus[] all = model.Status?.Controllers ?? [];
        var choices = all.Select(c => new Choice<int>($"Controller {c.Id}, {StatusText.Connection(c)}", c.Id)).ToArray();
        ControllerStatus? chosen = Chosen;
        filling = true;
        if (which.ItemsSource is not Choice<int>[] old || !old.SequenceEqual(choices)) which.ItemsSource = choices;
        which.SelectedItem = choices.FirstOrDefault(c => c.Value == chosen?.Id);
        which.Visibility = all.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        filling = false;

        rumble.IsEnabled = chosen is { RumbleAvailable: true };
        hint.Text = chosen is not null ? "Press a button on the controller to find it in the list."
            : !model.Known ? ""
            : model.Status is null ? "The background service isn't running. The Status page can start it."
            : model.Status.State == ServiceState.Off ? "This is off, so there's nothing to show. You can still change the buttons."
            : "Connect a controller to see it here. You can still change the buttons.";
        if (chosen is null) ShowInput(null);
        model.Watch(shown && chosen is not null ? chosen.Id : 0);
    }

    void ShowInput(LiveInput? input)
    {
        if (input is { Controller: 0 }) input = null;
        pad.Input = input;
        uint now = input?.Buttons ?? 0, changed = now ^ pressed;
        pressed = now;
        if (changed == 0) return;
        bool choosing = rows.Values.Any(r => r.Box.IsDropDownOpen);
        foreach (var (button, row) in rows)
        {
            uint bit = 1u << (int)button;
            if ((changed & bit) == 0) continue;
            bool down = (now & bit) != 0;
            row.Line.Background = down ? Ui.Brush("Line") : null;
            row.Name.Foreground = Ui.Brush(down ? "Accent" : "Ink");
            if (down && !choosing) row.Line.BringIntoView();
        }
    }
}
