using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using WinSense.App.Pages;

namespace WinSense.App;

/// <summary>A page that is told when it can be seen, so it only works while it is.</summary>
interface IPage
{
    void SetShown(bool shown);
}

sealed partial class MainWindow : Window
{
    static readonly string[] Names = ["Status", "Controller", "Settings", "Logs"];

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
        (Width, Height, MinWidth, MinHeight) = (760, 520, 700, 440);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ui.Brush("Back");
        Foreground = Ui.Brush("Ink");
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI Variable, Segoe UI");
        FontSize = 14;
        UseLayoutRounding = true;

        pages = [new StatusPage(model), new ControllerPage(model), new SettingsPage(model), new LogsPage(model, logFolder)];
        links = [.. Names.Select(Link)];
        var side = new StackPanel { Margin = new Thickness(0, 20, 0, 0) };
        foreach (RadioButton link in links) side.Children.Add(link);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(144) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(new Border { Background = Ui.Brush("Raised"), BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(0, 0, 1, 0), Child = side });
        grid.Children.Add(content.At(0, 1));
        Content = grid;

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
        int dark = 1, colour = 0x141211; // BGR
        DwmSetWindowAttribute(window, 20, ref dark, 4);
        DwmSetWindowAttribute(window, 35, ref colour, 4);
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
