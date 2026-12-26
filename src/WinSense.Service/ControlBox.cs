using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using WinSense.Core.Input;
using WinSense.Core.Ipc;

namespace WinSense.Service;

/// <summary>A plain message box with the status and an on/off switch, until the real window exists.</summary>
static partial class ControlBox
{
    const uint Ok = 0, YesNoCancel = 3, YesNo = 4, Warning = 0x30, Information = 0x40, ThirdIsDefault = 0x200, Foreground = 0x10000;
    const int Yes = 6, No = 7;

    public static void Show()
    {
        try
        {
            StatusReport status = Ask(new Request { Type = RequestType.GetStatus }).Status!;
            PowerMode? choice = status.State == ServiceState.Off
                ? Box(Describe(status) + "\n\nTurn it on?", YesNo | Information) == Yes ? PowerMode.On : null
                : Box(Describe(status) + "\n\nTurn it off?\n\nYes: off until you turn it on again\nNo: off only until the PC restarts\nCancel: leave it on", YesNoCancel | Information | ThirdIsDefault) switch
                {
                    Yes => PowerMode.Off,
                    No => PowerMode.OffUntilRestart,
                    _ => null,
                };
            if (choice is not { } power) return;
            Ask(new Request { Type = RequestType.SetPower, Power = power });
            Box(Describe(Ask(new Request { Type = RequestType.GetStatus }).Status!), Ok | Information);
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Box("The background service isn't running. Restart the PC, or run WinSenseController-Setup.exe again to repair it.", Ok | Warning);
        }
        catch (ProtocolException e) { Box(e.Message, Ok | Warning); }
    }

    internal static string Describe(StatusReport s)
    {
        string text = s.State switch
        {
            ServiceState.Working => "Working. Your DualSense is acting as an Xbox controller.",
            ServiceState.Waiting => "Ready. Press the PS button to connect.",
            ServiceState.Off => "Off. Your DualSense is behaving normally." + (s.OffUntilRestart
                ? " It turns back on when the PC restarts." : " It stays off, even after a restart, until you turn it on."),
            ServiceState.Blocked => s.BlockedBy is null ? "Another program is blocking the controller." : $"The controller is probably being blocked by {s.BlockedBy}.",
            ServiceState.DriverMissing => "The virtual controller driver isn't installed. Run WinSenseController-Setup.exe again to repair it.",
            _ => "Something is wrong: " + s.Problem,
        };
        foreach (ControllerStatus c in s.Controllers)
        {
            string battery = c.Battery switch
            {
                BatteryState.Unknown => "battery unknown",
                BatteryState.Fault => "battery fault",
                BatteryState.Charging => $"battery {c.BatteryPercent}%, charging",
                _ => $"battery {c.BatteryPercent}%",
            };
            text += $"\n\nController {c.Id}: {(c.Connection == ConnectionType.Usb ? "USB" : "Bluetooth")}, {battery}{(c.RumbleAvailable ? "" : ", no rumble")}";
        }
        return text;
    }

    static Response Ask(Request request)
    {
        using var pipe = new NamedPipeClientStream(".", Protocol.PipeName, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous, HandleInheritability.None);
        pipe.Connect(3000);
        using var timeout = new CancellationTokenSource(15_000);
        Response answer = Task.Run(async () =>
        {
            await pipe.WriteAsync(Protocol.Encode(request with { Id = 1 }), timeout.Token);
            byte[] body = await Protocol.ReadFrameAsync(pipe, timeout.Token) ?? throw new IOException();
            return Protocol.ParseResponse(body);
        }).GetAwaiter().GetResult();
        return answer.Type == ResponseType.Error ? throw new ProtocolException(answer.Error ?? "The service couldn't do that.") : answer;
    }

    static int Box(string text, uint kind) => MessageBox(0, text, "WinSenseController", kind | Foreground);

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBox(nint owner, string text, string title, uint type);
}
