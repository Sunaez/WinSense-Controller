using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WinSense.Core.Config;
using WinSense.Core.Ipc;

namespace WinSense.App;

/// <summary>The tray icon, and the window when it's asked for. "--tray" starts without the window, for signing in.</summary>
public partial class App : Application
{
    const string Key = @"Local\WinSenseController.App";

    Mutex? only;
    EventWaitHandle? openRequest;
    AppModel model = null!;
    TrayIcon tray = null!;
    MainWindow? window;
    readonly Notices notices = new();
    bool atSignIn;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        atSignIn = e.Args is ["--tray"];
        only = new Mutex(true, Key, out bool first);
        openRequest = new EventWaitHandle(false, EventResetMode.AutoReset, Key + ".Open");
        if (!first)
        {
            AllowSetForegroundWindow(-1);
            if (!atSignIn) openRequest.Set();
            Shutdown();
            return;
        }
        ThreadPool.RegisterWaitForSingleObject(openRequest, (_, _) => Dispatcher.BeginInvoke(() => Open()), null, Timeout.Infinite, executeOnlyOnce: false);

        SetUpWheel();
        Look.Follow();
        model = new AppModel(new PipeClient());
        tray = new TrayIcon { Menu = DescribeMenu };
        tray.Opened += () => Open();
        tray.Chosen += Do;
        model.StatusChanged += Update;
        model.KeepWatching();
        if (!atSignIn) Open();
    }

    void Open(int page = 0)
    {
        atSignIn = false;
        window ??= new MainWindow(model) { HideOnClose = true };
        if (page != 0 || !window.IsVisible) window.Show(page);
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    void Update()
    {
        if (atSignIn && model.Settings is { } settings)
        {
            atSignIn = false;
            if (!settings.OpenTrayAtSignIn)
            {
                Quit();
                return;
            }
        }
        StatusText text = StatusText.For(model.Status);
        tray.Show(text.Mark, Hover(model.Status, text, model.LastSettings));
        if (model.Settings is not { } s && (s = model.LastSettings!) is null) return;
        IEnumerable<string> running = s.WarnGames.Length == 0 ? [] : RunningPrograms();
        foreach (Notice notice in notices.Next(model.Status, s, running)) tray.Notify(notice);
    }

    static List<string> RunningPrograms() => [.. Process.GetProcesses().Select(p => { using (p) return p.ProcessName + ".exe"; })];

    internal static string Hover(StatusReport? status, StatusText text, Settings? settings)
    {
        if (status?.Controllers is not { Length: > 0 } pads) return text.Sentence;
        if (pads.Length == 1) return $"Working. {settings?.NameOf(pads[0].Key) ?? "Battery"}: {StatusText.Battery(pads[0])}";
        string all = All(c => settings?.NameOf(c.Key) ?? c.Id.ToString());
        return all.Length <= TrayIcon.MaxTip ? all : All(c => c.Id.ToString()); // rather no names than no battery at the end

        string All(Func<ControllerStatus, string> name) => "Working. " + string.Join(", ", pads.Select(c => $"{name(c)}: {StatusText.Battery(c)}"));
    }

    (string, bool, string?) DescribeMenu()
    {
        StatusText text = StatusText.For(model.Status);
        bool on = model.Status is { State: not ServiceState.Off };
        // "Turn off" must always be there while it's on, whatever else is wrong.
        return (Hover(model.Status, text, model.LastSettings), on, on ? "Turn off" : text.Button);
    }

    async void Do(TrayCommand command)
    {
        switch (command)
        {
            case TrayCommand.Turn when model.Status is null:
                Tell(await Elevated.RunAsync(Fix.StartService));
                await model.RefreshAsync();
                break;
            case TrayCommand.Turn:
                await Power(model.Status.State == ServiceState.Off ? PowerMode.On : PowerMode.Off);
                break;
            case TrayCommand.OffUntilRestart: await Power(PowerMode.OffUntilRestart); break;
            case TrayCommand.Open: Open(); break;
            case TrayCommand.Logs: Open(2); break;
            case TrayCommand.Quit: Quit(); break;
        }

        async Task Power(PowerMode mode) => Tell(await model.DoAsync(new Request { Type = RequestType.SetPower, Power = mode }));
        void Tell(string? problem)
        {
            if (problem is not null) tray.Notify(new("That didn't work", problem));
        }
    }

    void Quit()
    {
        window?.Leave();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        base.OnExit(e);
    }

    internal static void SetUpWheel()
    {
        // Without this, scrolling past a list that has the focus would silently change a setting.
        EventManager.RegisterClassHandler(typeof(ComboBox), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler((sender, e) =>
        {
            if (sender is not ComboBox { IsDropDownOpen: false } box) return;
            e.Handled = true;
            (box.Parent as UIElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
        }));
        // By itself, WPF moves a whole step for every message. A touchpad sends many small ones, so it raced ahead.
        EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.MouseWheelEvent, new MouseWheelEventHandler((sender, e) =>
        {
            if (e.Handled || sender is not ScrollViewer { ScrollableHeight: > 0 } view) return;
            e.Handled = true;
            view.ScrollToVerticalOffset(view.VerticalOffset - WheelDistance(e.Delta, SystemParameters.WheelScrollLines, view.ViewportHeight));
            view.UpdateLayout(); // so the next message starts from here
        }));
    }

    /// <summary>In proportion to how far the wheel turned, and two thirds of the usual speed. Follows the lines set in Windows.</summary>
    internal static double WheelDistance(int delta, int lines, double page) => delta / 120.0 * (lines < 0 ? page : Math.Min(lines * 32 / 3.0, page));

    [DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(int process);
}
