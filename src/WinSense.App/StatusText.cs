using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Ipc;

namespace WinSense.App;

enum Mark { Working, Waiting, Off, Attention, Error }
enum Fix { TurnOff, TurnOn, TryAgain, RepairDriver, StartService }

/// <summary>The one sentence that answers "is it working?", and the one button that helps.</summary>
sealed record StatusText(Mark Mark, string Sentence, string? Detail, string Button, Fix Fix)
{
    /// <summary>The same in a word or two.</summary>
    public string Word => Mark switch { Mark.Working => "Working", Mark.Waiting => "Ready", Mark.Off => "Off", _ => "Needs attention" };

    /// <param name="status">Null when the service isn't running.</param>
    public static StatusText For(StatusReport? status) => status switch
    {
        null => new(Mark.Error, "The background service isn't running.", "Controllers behave normally until it starts.", "Start service", Fix.StartService),
        { State: ServiceState.Working } => new(Mark.Working, Acting(status), null, "Turn off", Fix.TurnOff),
        { State: ServiceState.Waiting } => new(Mark.Waiting, "Ready. Press the PS button on a controller to connect it.", null, "Turn off", Fix.TurnOff),
        { State: ServiceState.Off } => new(Mark.Off, "Off. Controllers behave normally.", OffDetail(status), "Turn on", Fix.TurnOn),
        { State: ServiceState.Blocked, BlockedBy: { } by } => new(Mark.Attention, $"The controller is probably being blocked by {by}.",
            by == "HidHide" ? "Allow WinSense.Service.exe in HidHide, under Applications, then try again." : "Close it, then try again.", "Try again", Fix.TryAgain),
        { State: ServiceState.Blocked } => new(Mark.Attention, "Another program is blocking the controller.", "Close other controller programs, then try again.", "Try again", Fix.TryAgain),
        { State: ServiceState.DriverMissing } => new(Mark.Error, "The virtual controller driver isn't installed.", "Controllers behave normally until it's repaired.", "Repair", Fix.RepairDriver),
        _ => new(Mark.Error, "The controller connected, but something went wrong.", status.Problem, "Try again", Fix.TryAgain),
    };

    static string Acting(StatusReport status) => status.Controllers.Length > 1
        ? $"Working. {status.Controllers.Length} controllers are acting as Xbox controllers."
        : $"Working. Your {(status.Controllers is [var only] ? only.Model.Name() : "controller")} is acting as an Xbox controller.";

    /// <summary>The name it was given, or else the kind. With several controllers, each also needs its number to be told apart.</summary>
    public static string Name(ControllerStatus c, int count, Settings? settings)
    {
        string name = settings?.NameOf(c.Key) ?? c.Model.Name();
        return count > 1 ? $"{c.Id}: {name}" : name;
    }

    static string OffDetail(StatusReport status)
    {
        string text = status.OffUntilRestart ? "It turns back on when the PC restarts." : "It stays off, even after a restart, until you turn it on.";
        return status.HidHideInstalled ? text + " HidHide is installed: if it hides your controller, games won't see it while this is off." : text;
    }

    public static string Connection(ControllerStatus c) => c.Connection == ConnectionType.Usb ? "USB" : "Bluetooth";

    public static string Battery(ControllerStatus c) => c.Battery switch
    {
        BatteryState.Charging => $"{c.BatteryPercent}%, charging",
        BatteryState.Full => "Full",
        BatteryState.Discharging => $"{c.BatteryPercent}%",
        BatteryState.Fault => "Charging fault",
        _ => "Not reported",
    };

    public static string Duration(long seconds) => seconds switch
    {
        < 60 => "Under a minute",
        < 3600 => $"{seconds / 60} min",
        _ => $"{seconds / 3600} h {seconds % 3600 / 60} min",
    };
}
