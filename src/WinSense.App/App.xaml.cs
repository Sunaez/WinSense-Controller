using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WinSense.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        KeepWheelForScrolling();
        new MainWindow(new AppModel(new PipeClient())).Show();
    }

    /// <summary>Without this, scrolling past a list that has the focus would silently change a setting.</summary>
    internal static void KeepWheelForScrolling() =>
        EventManager.RegisterClassHandler(typeof(ComboBox), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler((sender, e) =>
        {
            if (sender is not ComboBox { IsDropDownOpen: false } box) return;
            e.Handled = true;
            (box.Parent as UIElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
        }));
}
