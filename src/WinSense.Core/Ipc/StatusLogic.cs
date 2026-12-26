namespace WinSense.Core.Ipc;

public static class StatusLogic
{
    /// <summary>The one answer to "is it working?". One working controller is enough to say yes.</summary>
    public static ServiceState Decide(bool on, bool driverInstalled, bool anyWorking, bool anyBlocked, bool anyFailed)
    {
        if (!on) return ServiceState.Off;
        if (anyWorking) return ServiceState.Working;
        if (!driverInstalled) return ServiceState.DriverMissing;
        if (anyBlocked) return ServiceState.Blocked;
        return anyFailed ? ServiceState.Problem : ServiceState.Waiting;
    }
}
