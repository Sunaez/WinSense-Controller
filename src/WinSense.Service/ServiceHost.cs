using System.Reflection;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using Microsoft.Win32;
using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Ipc;
using WinSense.Core.Logging;
using WinSense.Service.Controllers;
using WinSense.Service.Ipc;
using WinSense.Service.Windows;

namespace WinSense.Service;

/// <summary>Puts the parts of the service together, and is the only thing that changes settings.</summary>
sealed class ServiceHost : IPipeHandler
{
    static readonly int[] LockRechecksMs = [1000, 5000];

    readonly RollingLog log;
    readonly SettingsStore store;
    readonly RestartFlag restartFlag;
    readonly ControllerManager manager;
    readonly PipeServer pipe;
    readonly HidPadSource pads = new();
    readonly Timer lockTimer;
    readonly List<string> startupProblems;
    readonly SemaphoreSlim changing = new(1);

    // Changed only while holding "changing".
    volatile Settings settings;
    volatile bool offUntilRestart;

    Native.NotifyCallback? deviceChanged; // kept in a field so it is never garbage collected
    readonly List<nint> notifications = [];
    readonly Func<bool> anyoneSignedIn;
    int lockRechecks;

    /// <param name="dataFolder">An existing folder for settings and logs. The real service uses <see cref="DataFolder"/>.</param>
    /// <param name="notes">Anything about the start so far that the log should mention.</param>
    public ServiceHost(string dataFolder, IEnumerable<string> notes, string pipeName = Protocol.PipeName, RestartFlag? flag = null, Func<bool>? anyoneSignedIn = null)
    {
        this.anyoneSignedIn = anyoneSignedIn ?? WindowsSessions.AnyoneSignedIn;
        startupProblems = [.. notes];
        log = new RollingLog(dataFolder);
        store = new SettingsStore(dataFolder);
        settings = store.Load(out List<string> settingsProblems);
        startupProblems.AddRange(settingsProblems);

        restartFlag = flag ?? new RestartFlag();
        try { offUntilRestart = restartFlag.IsSet; }
        catch (Exception e) { startupProblems.Add($"\"Off until restart\" couldn't be read (error {e.HResult & 0xFFFF})."); }

        var services = new SessionServices(pads, new ViGEmBus(), log, TurnOffIdlePad);
        manager = new ControllerManager(services, BlockerFinder.Find, settings, offUntilRestart) { Batteries = new BatteryReporter(BluetoothBattery.Write, log) };
        pipe = new PipeServer(pipeName, this, log);
        lockTimer = new Timer(_ => RecheckLock());
    }

    public static string Version { get; } =
        typeof(ServiceHost).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

    public void Start()
    {
        // Controllers first, and everything that can wait after that. Until we know better the PC counts as locked,
        // which is the safe standard layout.
        UpdateHold();
        WatchDevices();
        manager.Start();
        long ready = Environment.TickCount64;

        log.Info($"Service {Version} started. " + (settings.Enabled, offUntilRestart) switch
        {
            (false, _) => "It is turned off.",
            (_, true) => "It is turned off until the PC restarts.",
            _ when manager.Held => "It waits until someone signs in, as set.",
            _ => "Waiting for a controller.",
        });
        startupProblems.ForEach(log.Warning);
        LogSpeed(ready);
        manager.Locked = WindowsSessions.IsLocked();
        pipe.Start();
    }

    // Shows whether starting early at boot really works on this PC.
    void LogSpeed(long ready)
    {
        const long justTurnedOn = 10 * 60_000;
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        double own = (DateTime.Now - self.StartTime).TotalSeconds - (Environment.TickCount64 - ready) / 1000.0;
        log.Info(FormattableString.Invariant($"Looking for controllers {own:0.00} seconds after Windows started the service")
            + (ready < justTurnedOn ? FormattableString.Invariant($", and {ready / 1000.0:0.0} seconds after Windows itself started.") : "."));
    }

    // Without the setting to work before sign-in, wait for somebody. Asked only then, so the normal start isn't slowed down.
    void UpdateHold() => manager.Held = !settings.WorkBeforeSignIn && !anyoneSignedIn();

    public void Stop()
    {
        lockTimer.Dispose();
        foreach (nint n in notifications) Native.CM_Unregister_Notification(n);
        notifications.Clear();
        if (!manager.Stop(10_000)) log.Error("The controllers didn't close in time.");
        pipe.Stop();
        log.Info("Service stopped.");
        log.Dispose();
    }

    // Windows tells us the instant a controller connects, so we reach it before other programs do.
    void WatchDevices()
    {
        deviceChanged = (_, _, _, _, _) =>
        {
            manager.Wake();
            return 0;
        };
        // The driver too, so a controller works the moment the driver is ready at boot.
        int error = Register(pads.InterfaceGuid);
        if (error == 0) error = Register(ViGEmBus.Interface);
        manager.ArrivalsReported = error == 0;
        if (error != 0) log.Warning($"Windows won't tell us when a controller connects (error {error}), so it may take a second longer.");
    }

    int Register(Guid device)
    {
        var filter = new Native.NotifyFilter { Size = Marshal.SizeOf<Native.NotifyFilter>(), ClassGuid = device };
        int error = Native.CM_Register_Notification(ref filter, 0, Marshal.GetFunctionPointerForDelegate(deviceChanged!), out nint notification);
        if (error == 0) notifications.Add(notification);
        return error;
    }

    /// <summary>Waking from sleep or hibernate, or a Fast Startup boot.</summary>
    public void OnResume()
    {
        // Fast Startup signs everyone out and then hibernates, so to the user this is a restart.
        if (offUntilRestart && !WindowsSessions.AnyoneSignedIn())
        {
            log.Info("The PC was started again, turning back on.");
            _ = ChangeAsync(settings, false);
        }
        log.Info("The PC woke up, reconnecting controllers.");
        manager.Locked = WindowsSessions.IsLocked();
        UpdateHold();
        manager.Reconnect();
        StartLockRechecks();
    }

    public void OnSessionChange(SessionChangeReason reason, int session)
    {
        bool onScreen = (uint)session == WindowsSessions.Console;
        if (onScreen && reason == SessionChangeReason.SessionLock) manager.Locked = true;
        else if (onScreen && reason == SessionChangeReason.SessionUnlock) manager.Locked = false;
        else manager.Locked = WindowsSessions.IsLocked();
        UpdateHold();
        StartLockRechecks();
    }

    // Windows can report a change a moment before its own answer catches up, so look again shortly afterwards.
    void StartLockRechecks()
    {
        Volatile.Write(ref lockRechecks, 0);
        lockTimer.Change(LockRechecksMs[0], Timeout.Infinite);
    }

    void RecheckLock()
    {
        manager.Locked = WindowsSessions.IsLocked();
        UpdateHold();
        int next = Interlocked.Increment(ref lockRechecks);
        try { if (next < LockRechecksMs.Length) lockTimer.Change(LockRechecksMs[next], Timeout.Infinite); }
        catch (ObjectDisposedException) { }
    }

    bool TurnOffIdlePad(OpenPad pad)
    {
        bool done = BluetoothPower.TurnOff(pad.Handle);
        if (done) log.Info($"The controller wasn't used for {settings.For(PadKey.For(pad.Address)).BluetoothIdleMinutes} minutes, so it was turned off.");
        else log.Warning("The unused controller couldn't be turned off.");
        return done;
    }

    public async Task<Response> HandleAsync(Request request)
    {
        switch (request.Type)
        {
            case RequestType.GetStatus:
                return new Response { Type = ResponseType.Status, Status = GetStatus() };

            case RequestType.GetSettings:
                return new Response { Type = ResponseType.Settings, Settings = settings };

            case RequestType.SetSettings:
                // On and off have their own message, so an app with old settings can't switch it back on by accident.
                return await ChangeAsync(request.Settings!, null).ConfigureAwait(false) ? Ok : Error("The settings couldn't be saved.");

            case RequestType.SetPower:
                return await SetPowerAsync(request.Power!.Value).ConfigureAwait(false);

            case RequestType.Reconnect:
                log.Info("Reconnecting controllers, as asked.");
                manager.Reconnect();
                await manager.SettleAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
                return Ok;

            case RequestType.TestRumble:
                return manager.TestRumble(request.Controller!.Value) ? Ok : Error("That controller isn't connected, or can't rumble.");

            default:
                return Error("The message type isn't known.");
        }
    }

    static Response Ok => new() { Type = ResponseType.Ok };
    static Response Error(string message) => new() { Type = ResponseType.Error, Error = message };

    async Task<Response> SetPowerAsync(PowerMode mode)
    {
        bool saved = await ChangeAsync(null, mode).ConfigureAwait(false);
        await manager.SettleAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        return saved ? Ok : Error("Done, but it couldn't be saved, so a restart may undo it.");
    }

    Task<bool> ChangeAsync(Settings newSettings, bool newOffUntilRestart) => ChangeAsync(old => (newSettings with { Enabled = old.Enabled }, newOffUntilRestart));

    Task<bool> ChangeAsync(Settings? newSettings, PowerMode? mode) => ChangeAsync(old =>
    {
        Settings next = (newSettings ?? old) with { Enabled = old.Enabled };
        return mode switch
        {
            PowerMode.On => (next with { Enabled = true }, false),
            PowerMode.Off => (next with { Enabled = false }, false),
            // Also from a plain "off": the user has now asked for it to come back after a restart.
            PowerMode.OffUntilRestart => (next with { Enabled = true }, true),
            _ => (next, offUntilRestart),
        };
    });

    /// <summary>Applies first and saves second, so "off" always takes effect. False if it couldn't be saved.</summary>
    async Task<bool> ChangeAsync(Func<Settings, (Settings, bool)> change)
    {
        await changing.WaitAsync().ConfigureAwait(false);
        try
        {
            Settings old = settings;
            bool oldOff = offUntilRestart;
            (settings, offUntilRestart) = change(old);
            manager.Apply(settings, offUntilRestart);
            UpdateHold();

            bool wasOn = old.Enabled && !oldOff, isOn = settings.Enabled && !offUntilRestart;
            if (isOn != wasOn || old.Enabled != settings.Enabled)
                log.Info(isOn ? "Turned on." : settings.Enabled ? "Turned off until the PC restarts." : "Turned off. It stays off until you turn it on again.");
            else
                log.Info("Settings changed.");

            // Two separate places, and one failing must not stop the other.
            bool saved = Try(() => store.Save(settings));
            if (offUntilRestart != oldOff) saved &= Try(() => restartFlag.IsSet = offUntilRestart);
            return saved;
        }
        finally { changing.Release(); }
    }

    bool Try(Action save)
    {
        try
        {
            save();
            return true;
        }
        catch (Exception e)
        {
            log.Error($"A change couldn't be saved (error {e.HResult & 0xFFFF}).");
            return false;
        }
    }

    StatusReport GetStatus()
    {
        StatusReport status = manager.GetStatus();
        status.Version = Version;
        status.HidHideInstalled = BlockerFinder.HidHideInstalled;
        status.StartsWithWindows = StartsWithWindows;
        return status;
    }

    static bool StartsWithWindows
    {
        get
        {
            const int automatic = 2;
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{WinSenseService.Name}");
            return key?.GetValue("Start") is automatic;
        }
    }

    /// <summary>
    /// Nothing is shown while the PC is locked, because the user may be entering their PIN with the controller, and
    /// nothing is shown to people who aren't the one at the screen.
    /// </summary>
    public LiveInput[] GetLive(uint? clientSession)
    {
        if (manager.Locked || clientSession != WindowsSessions.Console) return [];
        return [.. manager.GetLive().Select(c => new LiveInput
        {
            Controller = c.Id, Buttons = c.State.Buttons,
            LeftX = c.State.LeftX, LeftY = c.State.LeftY, RightX = c.State.RightX, RightY = c.State.RightY,
            LeftTrigger = c.State.LeftTrigger, RightTrigger = c.State.RightTrigger,
        })];
    }
}
