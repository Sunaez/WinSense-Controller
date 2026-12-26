using WinSense.Core.Input;
using WinSense.Core.Ipc;
using WinSense.Service;
using Xunit;

namespace WinSense.Service.Tests;

public class ControlBoxTests
{
    [Fact]
    public void Every_state_has_its_own_text()
    {
        string[] texts = [.. Enum.GetValues<ServiceState>().Select(s => ControlBox.Describe(new StatusReport { State = s, Controllers = [] }))];
        Assert.Equal(texts.Length, texts.Distinct().Count());
        Assert.Contains("PC restarts", ControlBox.Describe(new StatusReport { State = ServiceState.Off, OffUntilRestart = true, Controllers = [] }));
    }

    [Fact]
    public void A_controller_is_listed_with_its_battery() =>
        Assert.EndsWith("Controller 1: Bluetooth, battery 75%, no rumble", ControlBox.Describe(new StatusReport
        {
            State = ServiceState.Working,
            Controllers = [new ControllerStatus { Id = 1, Connection = ConnectionType.Bluetooth, Battery = BatteryState.Discharging, BatteryPercent = 75 }],
        }));
}
