using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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
        all.Children.Add(startup.Margin(0, 18));
        Content = new ScrollViewer { Content = all, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };

        model.StatusChanged += Update;
        (mark.Visibility, button.Visibility) = (Visibility.Hidden, Visibility.Hidden);
    }

    public void SetShown(bool value) { }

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
            string name = (c.IsEdge ? "DualSense Edge" : "DualSense") + (list.Length > 1 ? $" {c.Id}" : "");
            Row([name, StatusText.Connection(c), StatusText.Battery(c), c.RumbleAvailable ? "Available" : "Not available", StatusText.Duration(c.ConnectedSeconds)], "Ink");
            if (c.Shared) Note($"{name} is also open in another program, so games may see two controllers.");
        }

        void Row(string[] cells, string brush)
        {
            int row = AddRow();
            for (int i = 0; i < cells.Length; i++) controllers.Children.Add(Ui.Text(cells[i], brush).Margin(0, 9, 8, 9).At(row, i));
        }
        void Note(string text)
        {
            TextBlock note = Ui.Text(text, "Attention").Margin(0, 9, 0, 9).At(AddRow(), 0);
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
