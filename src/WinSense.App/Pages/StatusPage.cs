using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using WinSense.Core.Input;
using WinSense.Core.Ipc;

namespace WinSense.App.Pages;

sealed class StatusPage : UserControl, IPage
{
    readonly AppModel model;
    readonly StatusMark mark = new() { VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
    readonly TextBlock sentence = Ui.Text("Checking...", size: 19), detail = Ui.Text("", "Soft"), problem = Ui.Announced("Attention");
    readonly TextBlock startup = Ui.Text("", "Soft");
    readonly Button button;
    readonly Grid controllers = new();
    readonly Button add;
    readonly StackPanel steps = new() { Visibility = Visibility.Collapsed };
    readonly TextBlock addProblem = Ui.Announced("Attention");
    StatusText? shown;
    bool busy;

    public StatusPage(AppModel model)
    {
        this.model = model;
        sentence.FontWeight = FontWeights.SemiBold;
        sentence.LineHeight = 27;
        AutomationProperties.SetLiveSetting(sentence, AutomationLiveSetting.Polite);
        button = Ui.Button("Turn off", async () => await FixAsync());
        button.MinWidth = 110;

        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        top.ColumnDefinitions.Add(new ColumnDefinition());
        var words = new StackPanel();
        words.Children.Add(sentence);
        words.Children.Add(detail.Margin(0, 6));
        words.Children.Add(button.Margin(0, 18));
        words.Children.Add(problem.Margin(0, 10));
        top.Children.Add(mark.Margin(0, 0));
        top.Children.Add(words.At(0, 1));

        var all = new StackPanel { Margin = new Thickness(28, 28, 28, 24) };
        all.Children.Add(top);
        all.Children.Add(controllers.Margin(0, 26));
        add = Ui.Button("Add a controller", () => ShowSteps(steps.Visibility != Visibility.Visible));
        add.HorizontalAlignment = HorizontalAlignment.Left;
        steps.Children.Add(Ui.Text("With a cable: plug it in. That's all."));
        steps.Children.Add(Ui.Text("With Bluetooth, the first time only:").Margin(0, 10));
        steps.Children.Add(Ui.Text("1.  With the controller off, hold Create and the PS button together until its light flashes quickly. On a DualShock 4, hold Share and the PS button.", "Soft").Margin(0, 4));
        steps.Children.Add(Ui.Text("2.  In Windows, choose Add device, then Bluetooth, then the controller. It may be called \"Wireless Controller\".", "Soft").Margin(0, 4));
        Button windows = Ui.Button("Open Bluetooth settings", OpenBluetoothSettings);
        windows.HorizontalAlignment = HorizontalAlignment.Left;
        steps.Children.Add(windows.Margin(0, 12));
        steps.Children.Add(addProblem.Margin(0, 8));
        all.Children.Add(add.Margin(0, 20));
        all.Children.Add(steps.Margin(0, 12));
        all.Children.Add(startup.Margin(0, 18));
        Content = new ScrollViewer { Content = all, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };

        model.StatusChanged += Update;
        (mark.Visibility, button.Visibility) = (Visibility.Hidden, Visibility.Hidden);
    }

    public void SetShown(bool value)
    {
        if (!value) ShowSteps(false);
    }

    void ShowSteps(bool show)
    {
        steps.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        add.Content = show ? "Hide the steps" : "Add a controller";
        addProblem.Text = "";
    }

    void OpenBluetoothSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            addProblem.Text = "Windows didn't open it. Open Settings, then Bluetooth & devices.";
        }
    }

    void Update()
    {
        if (!model.Known) return;
        (mark.Visibility, button.Visibility) = (Visibility.Visible, Visibility.Visible);
        StatusText text = StatusText.For(model.Status);
        if (text != shown)
        {
            if (shown?.Sentence != text.Sentence) problem.Text = "";
            shown = text;
            mark.Mark = text.Mark;
            sentence.Text = text.Sentence;
            detail.Text = text.Detail ?? "";
            detail.Visibility = text.Detail is null ? Visibility.Collapsed : Visibility.Visible;
            button.Content = text.Button;
            // Turning off is not what the page is urging you to do.
            button.Style = (Style)Application.Current.Resources[text.Fix == Fix.TurnOff ? typeof(Button) : "Primary"];
        }
        startup.Text = model.Status is null ? "" : model.Status.StartsWithWindows
            ? model.Settings is { WorkBeforeSignIn: false } ? "Starts with Windows, but waits until you sign in." : "Works as soon as the PC turns on, even before you sign in."
            : "Doesn't start with Windows. Run WinSenseController-Setup.exe again to repair this.";
        ShowControllers(model.Status?.Controllers ?? []);
        bool canAdd = model.Status is { State: ServiceState.Working or ServiceState.Waiting, Controllers.Length: < Protocol.MaxControllers };
        add.Visibility = canAdd ? Visibility.Visible : Visibility.Collapsed;
        if (!canAdd) ShowSteps(false);
    }

    void ShowControllers(ControllerStatus[] list)
    {
        controllers.Children.Clear();
        controllers.RowDefinitions.Clear();
        controllers.ColumnDefinitions.Clear();
        controllers.Visibility = list.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (list.Length == 0) return;

        for (int c = 0; c < 5; c++) controllers.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c == 0 ? 1.25 : 1, GridUnitType.Star) });
        Row(["Controller", "Connection", "Battery", "Rumble", "Connected for"], "Soft");
        foreach (ControllerStatus c in list)
        {
            string name = StatusText.Name(c, list.Length);
            Row([name, StatusText.Connection(c), StatusText.Battery(c), c.RumbleAvailable ? "Available" : "Not available", StatusText.Duration(c.ConnectedSeconds)], "Ink");
            if (c.Shared && model.Settings is not { ShareController: true }) Note($"{name} is also open in another program, so games may see two controllers.", "Attention");
        }
        if (model.Settings is { ShareController: true }) Note("Shared with other apps, as set. Games may see two controllers.", "Soft");

        void Row(string[] cells, string brush)
        {
            int row = AddRow();
            for (int i = 0; i < cells.Length; i++) controllers.Children.Add(Ui.Text(cells[i], brush).Margin(0, 9, 8, 9).At(row, i));
        }
        void Note(string text, string brush)
        {
            TextBlock note = Ui.Text(text, brush).Margin(0, 9, 0, 9).At(AddRow(), 0);
            Grid.SetColumnSpan(note, 5);
            controllers.Children.Add(note);
        }
        int AddRow()
        {
            int row = controllers.RowDefinitions.Count;
            controllers.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var line = new Border { BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(0, 0, 0, 1) }.At(row, 0);
            Grid.SetColumnSpan(line, 5);
            controllers.Children.Add(line);
            return row;
        }
    }

    async Task FixAsync()
    {
        if (busy || shown is not { } text) return;
        busy = true;
        button.IsEnabled = false;
        problem.Text = "";
        try
        {
            string? result;
            if (text.Fix is Fix.StartService or Fix.RepairDriver)
            {
                result = await Elevated.RunAsync(text.Fix);
                if (text.Fix == Fix.RepairDriver && result is null) await model.DoAsync(new Request { Type = RequestType.Reconnect });
                else await model.RefreshAsync();
            }
            else
            {
                result = await model.DoAsync(text.Fix switch
                {
                    Fix.TurnOff => new Request { Type = RequestType.SetPower, Power = PowerMode.Off },
                    Fix.TurnOn => new Request { Type = RequestType.SetPower, Power = PowerMode.On },
                    _ => new Request { Type = RequestType.Reconnect },
                });
            }
            problem.Text = result ?? "";
        }
        finally
        {
            busy = false;
            button.IsEnabled = true;
            button.Focus();
        }
    }
}
