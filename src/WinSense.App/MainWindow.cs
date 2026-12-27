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
        // Large text and symbols in Windows leave less room: at 200%, a 1080p screen is 960 x 492.
        Size room = SystemParameters.WorkArea.Size;
        (Width, Height) = (Math.Min(980, room.Width), Math.Min(700, room.Height));
        (MinWidth, MinHeight) = (Math.Min(800, room.Width), Math.Min(440, room.Height));
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        this.Painted(BackgroundProperty, "Back").Painted(ForegroundProperty, "Ink");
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
        foreach (FrameworkElement e in new[] { new Border { Child = top, BorderThickness = new Thickness(0, 0, 0, 1) }.Box("Raised", "Line"), status.Strip })
        {
            DockPanel.SetDock(e, Dock.Top);
            all.Children.Add(e);
        }
        all.Children.Add(content);
        Content = all;

        model.StatusChanged += () => ShowAccent(model);
        model.SettingsLoaded += () => ShowAccent(model);
        model.SettingsEdited += () => ShowAccent(model);
        Look.Changed += Repaint;

        Show(0);
        IsVisibleChanged += (_, _) => Watch();
        StateChanged += (_, _) => Watch();
        SourceInitialized += (_, _) =>
        {
            TitleBar();
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(OnMessage);
        };
        Closing += (_, e) =>
        {
            if (!HideOnClose || Application.Current.Dispatcher.HasShutdownStarted || leaving) return;
            e.Cancel = true;
            Hide();
        };
        Closed += (_, _) =>
        {
            Look.Changed -= Repaint;
            model.SetVisible(false);
        };

        void Repaint()
        {
            TitleBar();
            _ = model.RefreshAsync(); // every controller gets its colour together with its status
        }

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

    /// <summary>What Windows was last told about the title bar.</summary>
    internal bool DarkBar { get; private set; }

    /// <summary>As dark as the bar below it, or as Windows wants it in a contrast theme.</summary>
    void TitleBar()
    {
        DarkBar = Look.Contrast is null;
        nint window = new WindowInteropHelper(this).Handle;
        int dark = DarkBar ? 1 : 0, colour = DarkBar ? 0x241F1C : -1; // as BGR
        DwmSetWindowAttribute(window, 20, ref dark, 4);
        DwmSetWindowAttribute(window, 35, ref colour, 4);
    }

    static nint OnMessage(nint window, int message, nint w, nint l, ref bool handled)
    {
        const int colours = 0x15, theme = 0x31A;
        if (message is colours or theme) Look.Later();
        return 0;
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
