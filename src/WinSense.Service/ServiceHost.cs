using System.Reflection;
using System.Runtime.InteropServices;
using WinSense.Core.Config;
using WinSense.Core.Logging;
using WinSense.Service.Controllers;
using WinSense.Service.Windows;

namespace WinSense.Service;

/// <summary>Puts the parts of the service together.</summary>
sealed class ServiceHost
{
    readonly RollingLog log;
    readonly ControllerManager manager;
    readonly HidPadSource pads = new();
    readonly string? folderProblem;
    Native.NotifyCallback? deviceChanged; // kept in a field so it is never garbage collected
    nint notification;

    public ServiceHost(string dataFolder)
    {
        try { DataFolder.Prepare(dataFolder); }
        catch (Exception e) { folderProblem = $"The data folder couldn't be prepared, error {e.HResult & 0xFFFF}."; }

        log = new RollingLog(dataFolder);
        var services = new SessionServices(pads, new ViGEmBus(), log, _ => false);
        manager = new ControllerManager(services, BlockerFinder.Find, new Settings(), offUntilRestart: false);
    }

    public static string Version { get; } =
        typeof(ServiceHost).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

    public void Start()
    {
        log.Info($"Service {Version} started, waiting for a DualSense.");
        if (folderProblem is not null) log.Error(folderProblem);
        WatchDevices();
        manager.Start();
    }

    // Windows tells us the instant a controller connects, so we reach it before other programs do.
    void WatchDevices()
    {
        var filter = new Native.NotifyFilter { Size = Marshal.SizeOf<Native.NotifyFilter>(), ClassGuid = pads.InterfaceGuid };
        deviceChanged = (_, _, _, _, _) =>
        {
            manager.Wake();
            return 0;
        };
        int error = Native.CM_Register_Notification(ref filter, 0, Marshal.GetFunctionPointerForDelegate(deviceChanged), out notification);
        if (error == 0) return;
        notification = 0;
        log.Warning($"Windows won't tell us when a controller connects (error {error}), so it may take a second longer.");
    }

    public void OnResume()
    {
        log.Info("The PC woke up, reconnecting.");
        manager.Reconnect();
    }

    public void Stop()
    {
        if (notification != 0) Native.CM_Unregister_Notification(notification);
        notification = 0;
        if (!manager.Stop(10_000)) log.Error("The controllers didn't close in time.");
        log.Info("Service stopped.");
        log.Dispose();
    }
}
