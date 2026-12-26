using System.ServiceProcess;

namespace WinSense.Service;

/// <summary>The connection to the Windows service manager. The work is in <see cref="ServiceHost"/>.</summary>
sealed class WinSenseService : ServiceBase
{
    public const string Name = "WinSenseController";

    ServiceHost? host;

    public WinSenseService()
    {
        ServiceName = Name;
        CanShutdown = true;
        CanHandlePowerEvent = true;
        CanHandleSessionChangeEvent = true;
        AutoLog = false; // we keep our own log
    }

    protected override void OnStart(string[] args)
    {
        string folder = DataFolder.DefaultPath;
        host = new ServiceHost(folder, DataFolder.Prepare(folder));
        host.Start();
    }

    protected override void OnStop()
    {
        RequestAdditionalTime(15_000);
        host?.Stop();
    }

    protected override void OnShutdown() => host?.Stop();

    // Waking from sleep, hibernate or a Fast Startup boot.
    protected override bool OnPowerEvent(PowerBroadcastStatus status)
    {
        if (status == PowerBroadcastStatus.ResumeAutomatic) host?.OnResume();
        return true;
    }

    // Lock, unlock, sign-in, sign-out and switching user.
    protected override void OnSessionChange(SessionChangeDescription change) => host?.OnSessionChange(change.Reason, change.SessionId);
}
