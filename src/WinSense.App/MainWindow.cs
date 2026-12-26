using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using WinSense.App.Pages;
using WinSense.Core.Ipc;

namespace WinSense.App;

/// <summary>A page that is told when it can be seen, so it only works while it is.</summary>
interface IPage
{
    void SetShown(bool shown);
}

sealed partial class MainWindow : Window
{
    static readonly string[] Names = ["Controllers", "Settings", "Logs"];

    readonly UserControl[] pages;
    readonly RadioButton[] links;
    readonly ContentControl content = new() { IsTabStop = false };
    int current = -1;

    /// <summary>With a tray icon, closing the window only puts it away.</summary>
    public bool HideOnClose { get; init; }

    public MainWindow(AppModel model, string? logFolder = null)
    {
        Title = "WinSenseController";
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/WinSense.App;component/app.ico"));
        (Width, Height, MinWidth, MinHeight) = (980, 700, 800, 520);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ui.Brush("Back");
        Foreground = Ui.Brush("Ink");
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI Variable, Segoe UI");
        FontSize = 14;
        UseLayoutRounding = true;

        pages = [new ControllersPage(model), new SettingsPage(model), new LogsPage(model, logFolder)];
        links = [.. Names.Select(Link)];
        var status = new StatusHeader(model);
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (RadioButton link in links) tabs.Children.Add(link);
        var top = new DockPanel { Height = 54, Margin = new Thickness(12, 0, 24, 0) };
        DockPanel.SetDock(tabs, Dock.Left);
        top.Children.Add(tabs);
        top.Children.Add(status.Bar);

        var all = new DockPanel();
        foreach (FrameworkElement e in new[] { new Border { Child = top, Background = Ui.Brush("Raised"), BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(0, 0, 0, 1) }, status.Strip })
        {
            DockPanel.SetDock(e, Dock.Top);
            all.Children.Add(e);
        }
        all.Children.Add(content);
        Content = all;

        model.StatusChanged += () => ShowAccent(model);
        model.SettingsLoaded += () => ShowAccent(model);
        model.SettingsEdited += () => ShowAccent(model);

        Show(0);
        IsVisibleChanged += (_, _) => Watch();
        StateChanged += (_, _) => Watch();
        SourceInitialized += (_, _) => DarkTitleBar();
        Closing += (_, e) =>
        {
            if (!HideOnClose || Application.Current.Dispatcher.HasShutdownStarted || leaving) return;
            e.Cancel = true;
            Hide();
        };
        Closed += (_, _) => model.SetVisible(false);

        void Watch()
        {
            bool seen = IsVisible && WindowState != WindowState.Minimized;
            model.SetVisible(seen);
            ((IPage)pages[current]).SetShown(seen);
        }
    }

    string? firstKey;

    /// <summary>The whole window has the colour of controller 1, and keeps it while that one is disconnected.</summary>
    void ShowAccent(AppModel model)
    {
        if (model.Settings is not { } s) return;
        ControllerStatus? first = model.Status?.Controllers.FirstOrDefault(c => c.Id == 1);
        if (first is not null) firstKey = first.Key;
        // Before it has connected, the only controller with settings of its own is most likely the one.
        else if (firstKey is null && s.Controllers.Count == 1) firstKey = s.Controllers.Keys.First();
        Brush accent = Palette.Accent(1, s.For(firstKey));
        if (Resources["Accent"] != accent) Resources["Accent"] = accent;
    }

    bool leaving;

    /// <summary>Really closes it, whatever <see cref="HideOnClose"/> says.</summary>
    public void Leave()
    {
        leaving = true;
        Close();
    }

    RadioButton Link(string name, int index)
    {
        var link = new RadioButton { Content = name, GroupName = "Pages", Style = (Style)Application.Current.Resources["Nav"] };
        link.Checked += (_, _) => Show(index);
        return link;
    }

    public void Show(int index)
    {
        if (index == current) return;
        if (current >= 0) ((IPage)pages[current]).SetShown(false);
        current = index;
        links[index].IsChecked = true;
        content.Content = pages[index];
        if (IsVisible) ((IPage)pages[index]).SetShown(true);
    }

    void DarkTitleBar()
    {
        nint window = new WindowInteropHelper(this).Handle;
        int dark = 1, colour = 0x241F1C; // the top bar, as BGR
        DwmSetWindowAttribute(window, 20, ref dark, 4);
        DwmSetWindowAttribute(window, 35, ref colour, 4);
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
