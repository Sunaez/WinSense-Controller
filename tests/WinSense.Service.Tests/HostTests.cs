using System.ServiceProcess;
using Microsoft.Win32;
using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Ipc;
using WinSense.Core.Logging;
using WinSense.Core.Output;
using WinSense.Tests;

namespace WinSense.Service.Tests;

/// <summary>The whole service apart from the Windows service manager, asked through its real pipe.</summary>
public sealed class HostTests : IDisposable
{
    readonly TempFolder folder = new();
    readonly string pipe = "winsense-test-" + Guid.NewGuid().ToString("N");
    readonly string key = @"SOFTWARE\WinSenseController-Test-" + Guid.NewGuid().ToString("N");
    ServiceHost host;

    public HostTests() => host = Start();

    ServiceHost Start()
    {
        var h = new ServiceHost(folder.Path, [], pipe, new RestartFlag(key));
        h.Start();
        return h;
    }

    void Restart()
    {
        host.Stop();
        host = Start();
    }

    public void Dispose()
    {
        host.Stop();
        Registry.LocalMachine.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
        folder.Dispose();
    }

    async Task<StatusReport> Status()
    {
        using var client = new TestClient(pipe);
        return (await client.AskAsync(RequestType.GetStatus)).Status!;
    }

    async Task Power(PowerMode mode)
    {
        using var client = new TestClient(pipe);
        Assert.Equal(ResponseType.Ok, (await client.AskAsync(RequestType.SetPower, r => r with { Power = mode })).Type);
    }

    [Fact]
    public async Task Status_says_the_driver_is_missing_here()
    {
        Assert.SkipWhen(new Controllers.ViGEmBus().IsInstalled, "ViGEmBus is installed on this PC.");
        Assert.True(SpinWait.SpinUntil(() => Status().Result.State == ServiceState.DriverMissing, 3000));
        StatusReport s = await Status();
        Assert.Equal(ServiceHost.Version, s.Version);
        Assert.Empty(s.Controllers);
    }

    [Fact]
    public async Task Plain_off_survives_a_restart()
    {
        await Power(PowerMode.Off);
        StatusReport s = await Status();
        Assert.Equal((ServiceState.Off, false), (s.State, s.OffUntilRestart));
        Restart();
        s = await Status();
        Assert.Equal((ServiceState.Off, false), (s.State, s.OffUntilRestart));
        await Power(PowerMode.On);
        Assert.NotEqual(ServiceState.Off, (await Status()).State);
    }

    [Fact]
    public async Task Off_until_restart_survives_the_service_restarting_but_not_windows()
    {
        await Power(PowerMode.Off);
        await Power(PowerMode.OffUntilRestart); // also works from a plain off
        Restart(); // only the service, for example after a crash
        StatusReport s = await Status();
        Assert.Equal((ServiceState.Off, true), (s.State, s.OffUntilRestart));

        host.Stop();
        using (RegistryKey parent = Registry.LocalMachine.OpenSubKey(key, writable: true)!)
            parent.DeleteSubKey("UntilRestart"); // what Windows does to this kind of key when it restarts
        host = Start();
        Assert.NotEqual(ServiceState.Off, (await Status()).State);
    }

    [Fact]
    public async Task Settings_are_saved_and_cannot_switch_the_power()
    {
        await Power(PowerMode.Off);
        var buttons = Settings.StandardButtons();
        buttons[DualSenseButton.Mic] = XboxButton.Xbox;
        using (var client = new TestClient(pipe))
        {
            var wanted = new Settings { Enabled = true, RumbleStrength = 70, Buttons = buttons };
            Assert.Equal(ResponseType.Ok, (await client.AskAsync(RequestType.SetSettings, r => r with { Settings = wanted })).Type);
        }
        Restart();
        using (var client = new TestClient(pipe))
        {
            Settings got = (await client.AskAsync(RequestType.GetSettings)).Settings!;
            Assert.Equal((false, 70, XboxButton.Xbox), (got.Enabled, got.RumbleStrength, got.Buttons[DualSenseButton.Mic]));
        }
    }

    [Fact]
    public async Task Test_rumble_without_a_controller_says_so()
    {
        using var client = new TestClient(pipe);
        Response r = await client.AskAsync(RequestType.TestRumble, r => r with { Controller = 1 });
        Assert.Equal(ResponseType.Error, r.Type);
        Assert.Equal(ResponseType.Ok, (await client.AskAsync(RequestType.Reconnect)).Type);
    }

    [Fact]
    public async Task Waking_up_and_switching_user_are_harmless()
    {
        foreach (SessionChangeReason reason in Enum.GetValues<SessionChangeReason>()) host.OnSessionChange(reason, 1);
        host.OnResume();
        host.OnSessionChange(SessionChangeReason.SessionLock, (int)Windows.WindowsSessions.Console);
        Assert.NotEqual(ServiceState.Off, (await Status()).State);
        Assert.Contains(RollingLog.ReadAll(folder.Path), e => e.Message.Contains("woke up"));
    }

    [Fact]
    public async Task A_corrupt_settings_file_does_not_stop_the_service()
    {
        host.Stop();
        File.WriteAllText(folder.File("settings.json"), "{ broken");
        host = Start();
        Assert.NotEqual(ServiceState.Off, (await Status()).State);
        Assert.Contains(RollingLog.ReadAll(folder.Path), e => e.Level == LogLevel.Warning && e.Message.Contains("default settings"));
    }

    [Fact]
    public async Task It_works_before_sign_in_unless_told_to_wait()
    {
        bool signedIn = false;
        host.Stop();
        host = new ServiceHost(folder.Path, [], pipe, new RestartFlag(key), () => signedIn);
        host.Start();
        Assert.NotEqual(ServiceState.Off, (await Status()).State); // the default

        using (var client = new TestClient(pipe))
            await client.AskAsync(RequestType.SetSettings, r => r with { Settings = new Settings { WorkBeforeSignIn = false } });
        Assert.Equal(ServiceState.Off, (await Status()).State);
        signedIn = true;
        host.OnSessionChange(SessionChangeReason.SessionLogon, 1);
        Assert.NotEqual(ServiceState.Off, (await Status()).State);
        host.OnSessionChange(SessionChangeReason.SessionLock, 1);
        Assert.NotEqual(ServiceState.Off, (await Status()).State); // locking isn't signing out
    }
}
