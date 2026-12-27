using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Ipc;
using WinSense.Core.Logging;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace WinSense.App.Tests;

/// <summary>Answers like the service would, from memory.</summary>
sealed class FakeService : IServiceClient
{
    public StatusReport? Status = new() { State = ServiceState.Working, StartsWithWindows = true, Version = "0.8.0", Controllers = [Pad(1)] };
    public Settings Settings = new();
    public string? Refuse;
    public readonly List<Request> Asked = [];

    public event Action<LiveInput[]>? Input;

    public static ControllerStatus Pad(int id, ConnectionType how = ConnectionType.Bluetooth) => new()
    {
        Id = id, Key = $"000000000000000{id}", Connection = how, Battery = how == ConnectionType.Usb ? BatteryState.Charging : BatteryState.Discharging,
        BatteryPercent = 75, RumbleAvailable = true, ConnectedSeconds = 4980,
    };

    public Task<Response> AskAsync(Request request)
    {
        Asked.Add(request);
        if (Status is null) throw new ServiceUnavailableException();
        if (Refuse is not null && request.Type is not (RequestType.GetStatus or RequestType.GetSettings)) throw new ProtocolException(Refuse);
        switch (request.Type)
        {
            case RequestType.SetSettings: Settings = request.Settings!; break;
            case RequestType.SetPower:
                bool on = request.Power == PowerMode.On;
                Status = Status with { State = on ? ServiceState.Waiting : ServiceState.Off, OffUntilRestart = request.Power == PowerMode.OffUntilRestart, Controllers = [] };
                break;
        }
        return Task.FromResult(new Response { Type = ResponseType.Ok, Status = Status, Settings = Settings });
    }

    public void Send(params LiveInput[] input) => Input?.Invoke(input);
}

/// <summary>Runs a test on the one thread that owns the windows, and closes the window afterwards.</summary>
static class Stage
{
    static readonly Dispatcher Ui = Start();

    static Dispatcher Start()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            // Not our own App class, because that starts the tray icon and talks to the real service.
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources = new ResourceDictionary { Source = new Uri("pack://application:,,,/WinSense.App;component/Theme.xaml") };
            App.SetUpWheel();
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.Result;
    }

    public static async Task Run(FakeService service, Func<MainWindow, Task> test, string? logs = null)
    {
        await await Ui.InvokeAsync(async () =>
        {
            var window = new MainWindow(new AppModel(service), logs ?? Path.GetTempPath());
            try
            {
                window.Show();
                await Settle();
                await test(window);
            }
            finally { window.Close(); }
        });
    }

    public static async Task Settle(int ms = 60)
    {
        await Task.Delay(ms);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    public static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is UIElement { IsVisible: false }) continue;
            if (child is T t) yield return t;
            foreach (T inner in All<T>(child)) yield return inner;
        }
    }

    public static string Words(DependencyObject root) => string.Join("\n", All<TextBlock>(root).Select(t => t.Text));

    public static Button ButtonNamed(DependencyObject root, string text) => All<Button>(root).Single(b => (b.Content as string) == text);

    /// <summary>Goes to a part of the controller's settings.</summary>
    public static void Open(MainWindow window, string tab)
    {
        All<TabItem>(window).Single(t => (string)t.Header == tab).IsSelected = true;
        window.UpdateLayout();
    }

    public static void Type(this UIElement element, Key key) =>
        element.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(element), 0, key) { RoutedEvent = Keyboard.KeyDownEvent });

    public static void Press(this Button b)
    {
        Assert.True(b.IsEnabled, $"{b.Content} can't be clicked.");
        b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }

    /// <summary>Saves what the window shows at 100% to 200%, when pictures were asked for.</summary>
    public static void Picture(MainWindow window, string name, double scale = 2)
    {
        if (Environment.GetEnvironmentVariable("WINSENSE_SHOTS") is not { Length: > 0 } folder) return;
        var content = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)(content.ActualWidth * scale), (int)(content.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var back = new DrawingVisual();
        using (DrawingContext dc = back.RenderOpen()) dc.DrawRectangle(window.Background, null, new Rect(content.RenderSize));
        bitmap.Render(back);
        bitmap.Render(content);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
        using FileStream file = File.Create(Path.Combine(folder, name + ".png"));
        png.Save(file);
    }

    public static string SampleLog()
    {
        string folder = Directory.CreateTempSubdirectory("winsense-app").FullName;
        using var log = new RollingLog(folder);
        log.Info("Service 0.8.0 started. Waiting for a controller.");
        log.Info("DualSense connected by Bluetooth. Rumble works.");
        log.Info("The PC is locked, so the standard button layout is used.");
        log.Info("The PC is unlocked, so your own settings are used.");
        for (int i = 0; i < 4; i++) log.Warning("Another program is using the DualSense, so games may see two controllers (error 32).");
        log.Info("DualSense disconnected.");
        log.Error("Problem: the virtual controller couldn't be plugged in (error 1167).");
        log.Info("DualSense connected by USB. Rumble works.");
        log.Info("Settings changed.");
        return folder;
    }
}
