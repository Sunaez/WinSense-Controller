using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Ipc;
using WinSense.Core.Output;

namespace WinSense.App.Pages;

/// <summary>Every connected controller, moving as it is used, with everything that can be set for the chosen one.</summary>
sealed class ControllersPage : UserControl, IPage
{
    sealed record Tile(RadioButton Button, GamepadView View, TextBlock Name, TextBlock Detail);

    static readonly Dictionary<PadButton, XboxButton> Standard = PadSettings.StandardButtons();

    readonly AppModel model;
    readonly UniformGrid roster = new() { Rows = 1 };
    readonly Dictionary<int, Tile> tiles = [];
    readonly TextBlock title = Ui.Text("", size: 20), facts = Ui.Text("", "Soft"), warning = Ui.Text("", "Attention"), caption = Ui.Text("", "Soft");
    readonly PadMap map = new();
    readonly DockPanel editor = new() { Visibility = Visibility.Collapsed };
    readonly TextBlock editorName = Ui.Text("");
    readonly ComboBox target = new() { ItemsSource = PadNames.Targets, Width = 170 };
    readonly Button resetButtons, add;
    readonly StackPanel steps = new() { Visibility = Visibility.Collapsed };
    readonly TextBlock addProblem = Ui.Announced("Attention");
    readonly PadPanel panel = new();
    readonly Border settings;
    readonly Grid halves = new();
    int chosen = 1;
    string? shownKey = "";
    PadButton? editing;
    LiveInput[] live = [];
    bool shown, filling, stepsAsked;

    public ControllersPage(AppModel model)
    {
        this.model = model;
        title.FontWeight = FontWeights.SemiBold;

        map.Describe = Describe;
        map.Clicked += Choose;
        target.SelectionChanged += (_, _) =>
        {
            if (!filling && editing is { } b && target.SelectedItem is Choice<XboxButton> to) Edit(p => p.WithButton(b, to.Value));
        };
        resetButtons = Ui.Button("Reset buttons", () => Edit(p => p with { Buttons = PadSettings.StandardButtons() }));
        add = Ui.Button("Add a controller", () =>
        {
            stepsAsked = !stepsAsked;
            Update();
        });
        MakeSteps();
        panel.Edited += Edit;
        panel.RumbleAsked += async () => Chosen is { } c ? await model.DoAsync(new Request { Type = RequestType.TestRumble, Controller = c.Id }) : null;

        // The left half: which controller, its drawing, and what its buttons do.
        var heading = new DockPanel();
        DockPanel.SetDock(add, Dock.Right);
        add.VerticalAlignment = VerticalAlignment.Top;
        heading.Children.Add(add.Margin(12, 0));
        var names = new StackPanel();
        names.Children.Add(title);
        names.Children.Add(facts.Margin(0, 2));
        heading.Children.Add(names);
        editorName.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(target, Dock.Right);
        editor.Children.Add(target);
        editor.Children.Add(editorName.Margin(0, 0, 12));
        caption.MinHeight = 38; // two lines, so nothing jumps while buttons are pressed

        var left = new FitPanel(map, 190) { Margin = new Thickness(24, 20, 20, 20) };
        left.Children.Add(heading);
        left.Children.Add(warning.Margin(0, 8));
        left.Children.Add(steps.Margin(0, 14, 0, 6));
        left.Children.Add(map.Margin(0, 14));
        left.Children.Add(caption.Margin(0, 14));
        left.Children.Add(editor.Margin(0, 8));
        left.Children.Add(resetButtons.Margin(0, 10));

        halves.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
        halves.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 460 });
        ScrollViewer leftScroll = Scrolling(left);
        halves.Children.Add(leftScroll);
        leftScroll.SizeChanged += (_, e) => left.Room = e.NewSize.Height - 40;
        SizeChanged += (_, _) => { foreach (Tile t in tiles.Values) t.View.Height = TileHeight; };
        panel.Margin = new Thickness(24, 20, 20, 16);
        halves.Children.Add(settings = new Border { Child = Scrolling(panel), BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(1, 0, 0, 0) });
        settings.At(0, 1);

        var all = new DockPanel();
        var top = new Border { Child = roster, BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(0, 0, 0, 1) };
        DockPanel.SetDock(top, Dock.Top);
        all.Children.Add(top);
        all.Children.Add(halves);
        Content = all;
        roster.IsVisibleChanged += (_, _) => top.BorderThickness = new Thickness(0, 0, 0, roster.Visibility == Visibility.Visible ? 1 : 0);

        model.StatusChanged += Update;
        model.SettingsLoaded += Update;
        model.SettingsEdited += () => ShowSettings(false);
        model.Input += ShowInput;
        Update();

        static ScrollViewer Scrolling(FrameworkElement content) => new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    }

    double TileHeight => ActualHeight is > 0 and < 520 ? 52 : 76;
    ControllerStatus[] Connected => model.Status?.Controllers ?? [];
    ControllerStatus? Chosen => Connected.FirstOrDefault(c => c.Id == chosen) ?? Connected.FirstOrDefault();
    PadSettings? Current => model.Settings?.For(Chosen?.Key);

    void Edit(Func<PadSettings, PadSettings> change)
    {
        string? key = Chosen?.Key;
        model.Edit(s => s.With(key, change));
    }

    public void SetShown(bool value)
    {
        shown = value;
        if (!value)
        {
            stepsAsked = false;
            ShowInput([]);
        }
        Update();
    }

    // --- Which controllers there are ---

    void Update()
    {
        ControllerStatus[] all = Connected;
        ControllerStatus? c = Chosen;
        if (c is not null) chosen = c.Id;
        ShowRoster(all);

        bool numbered = all.Length > 1;
        title.Text = c is not null ? StatusText.Name(c, all.Length) : model.Known ? "No controller connected" : "";
        facts.Text = c is not null ? $"{StatusText.Connection(c)}, battery {StatusText.Battery(c).ToLowerInvariant()}, connected for {StatusText.Duration(c.ConnectedSeconds).ToLowerInvariant()}"
            : model.Status is null ? "" : "What you set here is for controllers that connect for the first time.";
        warning.Text = c is null ? "" : c.Shared && model.Settings is not { ShareController: true } ? "Another program has it open too, so games may see two controllers."
            : c.Key is null ? "It can't be told apart from other controllers, so it shares its settings with new ones." : "";
        warning.Visibility = warning.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        bool on = model.Status is { State: ServiceState.Working or ServiceState.Waiting };
        bool canAdd = on && all.Length < Protocol.MaxControllers;
        add.Visibility = canAdd && c is not null ? Visibility.Visible : Visibility.Collapsed;
        add.Content = stepsAsked ? "Hide the steps" : "Add a controller";
        steps.Visibility = canAdd && (stepsAsked || c is null) ? Visibility.Visible : Visibility.Collapsed;

        map.View.Model = c?.Model ?? PadModel.DualSense;
        map.View.Number = numbered && model.Settings is { ShowNumbers: true } ? c!.Id : 0;
        map.Opacity = c is null ? 0.6 : 1;
        panel.ShowConnection(c);
        string? key = c?.Key ?? (c is null ? null : "?" + c.Id);
        if (key != shownKey) Choose(null, open: false);
        ShowSettings(key != shownKey);
        shownKey = key;
        model.Watch(shown && all.Length > 0);
    }

    void ShowRoster(ControllerStatus[] all)
    {
        // With one controller the large drawing is enough.
        roster.Visibility = all.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (!tiles.Keys.Order().SequenceEqual(all.Select(c => c.Id)))
        {
            foreach (int gone in tiles.Keys.Except(all.Select(c => c.Id)).ToArray())
            {
                roster.Children.Remove(tiles[gone].Button);
                tiles.Remove(gone);
            }
            foreach (ControllerStatus c in all.Where(c => !tiles.ContainsKey(c.Id)))
            {
                tiles[c.Id] = MakeTile(c.Id);
                roster.Children.Insert(tiles.Keys.Count(id => id < c.Id), tiles[c.Id].Button);
            }
        }
        foreach (ControllerStatus c in all)
        {
            Tile t = tiles[c.Id];
            t.View.Model = c.Model;
            t.Name.Text = StatusText.Name(c, 2);
            t.Detail.Text = c.Battery == BatteryState.Unknown ? StatusText.Connection(c) : $"{StatusText.Connection(c)}, {StatusText.Battery(c).ToLowerInvariant()}";
            t.Button.Named($"{t.Name.Text}, {t.Detail.Text}");
            t.Button.IsChecked = c.Id == chosen;
        }
    }

    Tile MakeTile(int id)
    {
        var view = new GamepadView { Height = TileHeight };
        TextBlock name = Ui.Text(""), detail = Ui.Text("", "Soft", 12);
        name.FontWeight = FontWeights.SemiBold;
        name.TextAlignment = detail.TextAlignment = TextAlignment.Center;
        var inside = new StackPanel();
        inside.Children.Add(view);
        inside.Children.Add(name.Margin(0, 8));
        inside.Children.Add(detail);
        var button = new RadioButton { Content = inside, GroupName = "Connected", Style = (Style)Application.Current.Resources["Tile"] };
        button.Checked += (_, _) =>
        {
            if (chosen == id) return;
            chosen = id;
            Update();
            ShowInput(live);
        };
        return new Tile(button, view, name, detail);
    }

    // --- What the buttons do ---

    (string, string) Describe(PadButton? button, bool right)
    {
        if (button is not { } b) return right ? ("R2", "Right trigger") : ("L2", "Left trigger");
        XboxButton to = Current?.Buttons[b] ?? Standard[b];
        return (PadNames.Of(b, map.View.Model), PadNames.Of(to));
    }

    void Choose(PadButton? button) => Choose(button, open: true);

    void Choose(PadButton? button, bool open)
    {
        editing = null;
        if (button is null && open) panel.GoToTriggers();
        editor.Visibility = button is not null && Current is not null ? Visibility.Visible : Visibility.Collapsed;
        if (button is not { } b || Current is not { } p) return;
        string name = PadNames.Of(b, map.View.Model);
        editorName.Text = $"{name} acts as";
        target.Named($"What {name} does");
        filling = true;
        target.SelectedItem = PadNames.Targets.First(t => t.Value == p.Buttons[b]);
        filling = false;
        editing = b;
        if (!IsVisible) return;
        UpdateLayout();
        target.Focus();
        target.IsDropDownOpen = true;
    }

    /// <summary>Everything about a controller has the colour chosen for it, down to the outline of a button under the mouse.</summary>
    void ShowColours()
    {
        foreach (ControllerStatus c in Connected)
        {
            if (!tiles.TryGetValue(c.Id, out Tile? t)) continue;
            t.Button.Tag = t.View.Colour = Palette.Accent(c.Id, model.Settings?.For(c.Key));
        }
        Brush colour = map.View.Colour = Palette.Accent(Chosen?.Id ?? 1, Current);
        if (halves.Resources["Accent"] != colour) halves.Resources["Accent"] = colour;
    }

    void ShowSettings(bool other)
    {
        ShowColours();
        bool has = Current is not null;
        settings.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        if (Current is { } p)
        {
            HashSet<PadButton> changed = [.. p.Buttons.Where(b => b.Value != Standard[b.Key]).Select(b => b.Key)];
            if (!changed.SetEquals(map.View.Changed)) map.View.Changed = changed;
            resetButtons.Visibility = changed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            LightBar light = p.LightBar.Change ? p.LightBar
                : map.View is { Model: PadModel.DualShock4, Number: > 0 and var n } ? LightColours.ForNumber(n) : LightColours.Usual;
            panel.Show(p, map.View.Colour, light, other);
            if (editing is { } b)
            {
                filling = true;
                target.SelectedItem = PadNames.Targets.First(t => t.Value == p.Buttons[b]);
                filling = false;
            }
        }
        else
        {
            resetButtons.Visibility = editor.Visibility = Visibility.Collapsed;
        }
        map.IsEnabled = has;
        map.Refresh();
        ShowCaption(null);
    }

    // --- What is being pressed ---

    void ShowInput(LiveInput[] now)
    {
        live = now;
        foreach (var (id, tile) in tiles) tile.View.Input = now.FirstOrDefault(i => i.Controller == id);
        LiveInput? mine = Chosen is { } c ? now.FirstOrDefault(i => i.Controller == c.Id) : null;
        map.View.Input = mine;
        panel.ShowInput(mine);
        ShowCaption(mine);
    }

    // For pressing a button to find out what it does, without the mouse.
    void ShowCaption(LiveInput? input)
    {
        if (Current is null)
        {
            caption.Text = !model.Known ? "" : "Settings can't be changed while the background service isn't running.";
            return;
        }
        uint pressed = (input ?? map.View.Input)?.Buttons ?? 0;
        if (pressed == 0)
        {
            caption.Text = "Point at a button to see what it does. Click it to change it.";
            return;
        }
        caption.Text = string.Join(", ", Enum.GetValues<PadButton>().Where(b => (pressed & 1u << (int)b) != 0).Take(4).Select(b =>
        {
            (string name, string does) = Describe(b, false);
            return does == PadNames.Of(XboxButton.None) ? $"{name} does nothing" : $"{name} acts as {does}";
        }));
    }

    // --- Adding one ---

    void MakeSteps()
    {
        steps.Children.Add(Ui.Text("One you've used here before: press its PS button.", "Soft"));
        steps.Children.Add(Ui.Text("With a cable: plug it in.", "Soft").Margin(0, 4));
        steps.Children.Add(Ui.Text("New on Bluetooth: with it off, hold Create (Share on a DualShock 4) and PS until the light flashes quickly. Then add it in Windows, where it may be called \"Wireless Controller\".", "Soft").Margin(0, 4));
        steps.Children.Add(Ui.Button("Open Bluetooth settings", OpenBluetoothSettings).Margin(0, 10));
        steps.Children.Add(addProblem.Margin(0, 6));
    }

    void OpenBluetoothSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            addProblem.Text = "Windows didn't open it. Open Settings, then Bluetooth & devices.";
        }
    }
}
