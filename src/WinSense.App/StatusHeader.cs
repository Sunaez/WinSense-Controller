using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using WinSense.Core.Ipc;

namespace WinSense.App;

/// <summary>
/// Answers "is it working?" on every page: a word and a button at the top, and a strip below it with the whole story
/// and the one button that helps when there is something to say.
/// </summary>
sealed class StatusHeader
{
    readonly AppModel model;
    readonly StatusMark mark = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock word = Ui.Announced("Ink"), saved = Ui.Announced(), sentence = Ui.Announced("Ink"), detail = Ui.Text("", "Soft"), problem = Ui.Announced("Attention");
    readonly Button off, fix;
    readonly DispatcherTimer savedShown = new() { Interval = TimeSpan.FromSeconds(2) };
    StatusText? shown;
    string? notSaved;
    bool busy;

    /// <summary>For the right end of the top bar.</summary>
    public FrameworkElement Bar { get; }
    /// <summary>For below the top bar. Takes no room when all is well.</summary>
    public FrameworkElement Strip { get; }

    public StatusHeader(AppModel model)
    {
        this.model = model;
        word.FontWeight = sentence.FontWeight = FontWeights.SemiBold;
        foreach (TextBlock t in new[] { word, saved }) (t.VerticalAlignment, t.TextWrapping) = (VerticalAlignment.Center, TextWrapping.NoWrap);
        off = Ui.Button("Turn off", async () => await FixAsync());
        fix = Ui.Button("", async () => await FixAsync(), primary: true);
        off.VerticalAlignment = fix.VerticalAlignment = VerticalAlignment.Center;

        var small = new Viewbox { Child = mark, Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        bar.Children.Add(saved.Margin(0, 0, 20));
        bar.Children.Add(small);
        bar.Children.Add(word.Margin(8, 0));
        bar.Children.Add(off.Margin(16, 0));
        Bar = bar;

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(sentence);
        words.Children.Add(detail);
        words.Children.Add(problem);
        var strip = new DockPanel();
        DockPanel.SetDock(fix, Dock.Right);
        strip.Children.Add(fix.Margin(20, 0));
        strip.Children.Add(words);
        Strip = new Border
        {
            Child = strip, Padding = new Thickness(24, 12, 24, 13), Visibility = Visibility.Collapsed,
            BorderThickness = new Thickness(0, 0, 0, 1),
        }.Box("Raised", "Line");

        Bar.Visibility = Visibility.Hidden;
        model.StatusChanged += Update;
        model.SettingsLoaded += Update;
        model.SettingsSaved += why =>
        {
            notSaved = why;
            saved.Text = why is null ? "Saved" : "";
            savedShown.Stop();
            savedShown.Start();
            Arrange();
        };
        savedShown.Tick += (_, _) =>
        {
            savedShown.Stop();
            saved.Text = "";
        };
    }

    void Update()
    {
        if (!model.Known) return;
        Bar.Visibility = Visibility.Visible;
        StatusText text = StatusText.For(model.Status);
        if (text != shown)
        {
            if (shown?.Sentence != text.Sentence) problem.Text = "";
            shown = text;
            mark.Mark = text.Mark;
            // Read out once: the sentence says the same as the word, and more.
            AutomationProperties.SetLiveSetting(word, text.Fix == Fix.TurnOff ? AutomationLiveSetting.Polite : AutomationLiveSetting.Off);
            word.Text = text.Word;
            fix.Content = text.Button;
            off.Visibility = text.Fix == Fix.TurnOff ? Visibility.Visible : Visibility.Collapsed;
            // The word already says it when all is well.
            sentence.Text = text.Fix == Fix.TurnOff ? "" : text.Sentence;
            fix.Visibility = text.Fix == Fix.TurnOff ? Visibility.Collapsed : Visibility.Visible;
        }
        detail.Text = text.Detail ?? (model.Status is { StartsWithWindows: false } ? "This doesn't start with Windows. Run WinSenseController-Setup.exe again to repair that." : "");
        Arrange();
    }

    void Arrange()
    {
        if (notSaved is not null) problem.Text = "Not saved. " + notSaved;
        else if (problem.Text.StartsWith("Not saved. ")) problem.Text = "";
        foreach (TextBlock t in new[] { sentence, detail, problem }) t.Visibility = t.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        bool any = sentence.Text.Length + detail.Text.Length + problem.Text.Length > 0;
        Strip.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
    }

    async Task FixAsync()
    {
        if (busy || shown is not { } text) return;
        busy = true;
        off.IsEnabled = fix.IsEnabled = false;
        problem.Text = "";
        Button used = off.IsVisible ? off : fix;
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
            Arrange();
        }
        finally
        {
            busy = false;
            off.IsEnabled = fix.IsEnabled = true;
            (used.IsVisible ? used : off.IsVisible ? off : fix).Focus();
        }
    }
}
