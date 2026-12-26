using WinSense.Core.Input;
using WinSense.Core.Ipc;
using WinSense.Core.Logging;

namespace WinSense.Service.Controllers;

enum SessionState
{
    Connecting,
    Working,
    /// <summary>Ended normally: stopped, or the controller went away.</summary>
    Ended,
    /// <summary>The device isn't a gamepad, so leave it alone.</summary>
    NotAGamepad,
    /// <summary>The same controller already works over its other connection.</summary>
    Duplicate,
    Blocked,
    DriverMissing,
    Failed,
}

/// <summary>What the manager gives every session.</summary>
sealed record SessionServices(IPadSource Pads, IVirtualBus Bus, ILog Log, Func<OpenPad, bool> TurnOffPad)
{
    public ConnectedPads Connected { get; } = new();
}

/// <summary>One physical controller paired with one virtual Xbox controller, on its own thread.</summary>
sealed class ControllerSession : IDisposable
{
    readonly SessionServices services;
    readonly string path;
    readonly bool share;
    readonly Action ended;
    readonly Action<ControllerSession> identified;
    readonly ManualResetEvent stop = new(false);
    readonly Thread thread;
    readonly Lock gate = new();
    PadOptions options;
    PadPump? pump;       // guarded by gate
    OpenPad? opened;     // guarded by gate
    long connectedAt;
    volatile SessionState state = SessionState.Connecting;
    volatile string? problem;

    public int Id { get; }
    /// <summary>See <see cref="PadOptions.Number"/>.</summary>
    public int Number { get { lock (gate) return options.Number; } }
    /// <summary>See <see cref="OpenPad.Address"/>. Known once it has been opened.</summary>
    public (ulong Address, bool Bluetooth) Identity { get; private set; }
    /// <summary>See <see cref="PadKey"/>. Known once it has been opened.</summary>
    public string? Key { get; private set; }
    /// <summary>Where to store its battery level.</summary>
    public BatteryPlace Place { get; private set; }
    public SessionState State => state;
    public bool Finished => state is not (SessionState.Connecting or SessionState.Working);
    /// <summary>What went wrong, in plain English.</summary>
    public string? Problem => problem;
    /// <summary>For <see cref="SessionState.Blocked"/>: see <see cref="PadBlockedException.AccessDenied"/>.</summary>
    public bool AccessDenied { get; private set; }

    public ControllerSession(int id, string path, bool share, PadOptions options, SessionServices services,
        Action<ControllerSession> identified, Action ended)
    {
        Id = id;
        this.path = path;
        this.share = share;
        this.options = options;
        this.services = services;
        this.identified = identified;
        this.ended = ended;
        thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = $"Controller {id}" };
        thread.Start();
    }

    public void SignalStop() => stop.Set();

    /// <summary>Unplugs the virtual controller and closes the real one.</summary>
    public bool Stop()
    {
        stop.Set();
        return thread.Join(5000);
    }

    /// <summary>Only call this after the session has finished.</summary>
    public void Dispose()
    {
        if (thread.Join(0) || Finished) stop.Dispose();
    }

    public void SetOptions(PadOptions value)
    {
        lock (gate)
        {
            options = value;
            pump?.SetOptions(value);
        }
    }

    public bool TestRumble()
    {
        lock (gate)
        {
            if (pump is not { RumbleAvailable: true }) return false;
            pump.TestRumble();
            return true;
        }
    }

    public bool TryGetLive(out PadState live)
    {
        lock (gate)
        {
            live = pump?.Live ?? default;
            return pump is not null;
        }
    }

    /// <summary>Null unless the controller is working.</summary>
    public ControllerStatus? GetStatus()
    {
        lock (gate)
        {
            if (pump is null || opened is null) return null;
            Battery battery = pump.Battery;
            return new ControllerStatus
            {
                Id = Id,
                Model = opened.Model,
                Key = Key,
                Connection = opened.Bluetooth ? ConnectionType.Bluetooth : ConnectionType.Usb,
                Battery = battery.State,
                BatteryPercent = battery.Percent,
                RumbleAvailable = pump.RumbleAvailable,
                Shared = opened.Shared,
                ConnectedSeconds = (Environment.TickCount64 - connectedAt) / 1000,
            };
        }
    }

    void Run()
    {
        SessionState end;
        try
        {
            end = Work();
        }
        catch (PadBlockedException e)
        {
            AccessDenied = e.AccessDenied;
            problem = e.Message;
            end = SessionState.Blocked;
        }
        catch (DriverMissingException e)
        {
            problem = e.Message;
            end = SessionState.DriverMissing;
        }
        catch (Exception e)
        {
            problem = e.Message;
            end = SessionState.Failed;
        }
        state = end;
        ended();
    }

    SessionState Work()
    {
        using OpenPad? pad = services.Pads.Open(path, share);
        if (pad is null) return SessionState.NotAGamepad;
        Identity = (pad.Address, pad.Bluetooth);
        Key = PadKey.For(pad.Address);
        Place = new BatteryPlace(pad.Address, pad.UsbDevice);
        identified(this); // brings the settings for this controller
        if (!services.Connected.TryUse(pad.Address, pad.Bluetooth))
        {
            services.Log.Info($"The {pad.Model.Name()} is connected by USB and Bluetooth at once, so it is used only once.");
            return SessionState.Duplicate;
        }
        try { return Work(pad); }
        finally { services.Connected.Release(pad.Address, pad.Bluetooth); }
    }

    SessionState Work(OpenPad pad)
    {
        // Closed in reverse order: our reads and writes, then the virtual controller, then the real one.
        using IVirtualController xbox = services.Bus.PlugIn();
        using PadPump running = Attach(pad, xbox);
        string name = pad.Model.Name();
        try
        {
            services.Log.Info($"{name} connected by {(pad.Bluetooth ? "Bluetooth" : "USB")}, now acting as an Xbox controller.{pad.Note}");
            PumpEnd end = running.Run();
            services.Log.Info(end == PumpEnd.Disconnected ? $"{name} disconnected." : $"{name} released.");
            return SessionState.Ended;
        }
        finally
        {
            lock (gate)
            {
                pump = null;
                opened = null;
            }
        }
    }

    PadPump Attach(OpenPad pad, IVirtualController xbox)
    {
        lock (gate)
        {
            opened = pad;
            pump = new PadPump(pad, xbox, stop, options, () => services.TurnOffPad(pad));
            connectedAt = Environment.TickCount64;
            state = SessionState.Working;
            return pump;
        }
    }
}
