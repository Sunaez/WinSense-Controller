using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Ipc;
using WinSense.Core.Output;

namespace WinSense.Service.Controllers;

/// <summary>
/// Keeps one session running for every controller present. All starting and stopping happens on its own thread;
/// everything else only leaves a request and wakes that thread.
/// </summary>
sealed class ControllerManager
{
    const int RetryMs = 1000, QuietMs = 30_000, LogAgainMs = 60_000, NameBlockerAgainMs = 10_000, SettleSeconds = 10;

    sealed record Failure(SessionState State, string Message, string? BlockedBy, long LoggedAt, long NamedAt);

    readonly SessionServices services;
    readonly Func<bool, string?> findBlocker;
    readonly ManualResetEvent stop = new(false);
    readonly AutoResetEvent wake = new(true);
    readonly Lock gate = new();
    Thread? thread;

    // Requests, guarded by gate.
    Settings settings;
    bool offUntilRestart, locked = true, reconnect, held;
    List<TaskCompletionSource> waiting = [];

    // Changed only by the manager thread, and only while holding the gate, so others may read them under it.
    readonly Dictionary<string, ControllerSession> sessions = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Failure> failures = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> ignored = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, (ulong Address, bool Bluetooth)> duplicates = new(StringComparer.OrdinalIgnoreCase);
    bool driverInstalled = true;
    readonly AutoResetEvent sessionEnded = new(false);
    readonly int eagerMs;
    long eagerUntil; // guarded by gate

    /// <summary>Set to have the battery levels passed on.</summary>
    public BatteryReporter? Batteries { get; init; }

    /// <summary>True once Windows tells us about new devices, which makes constant looking unnecessary.</summary>
    public volatile bool ArrivalsReported;

    /// <param name="findBlocker">Names the program likely to be blocking the controller. The argument is true for "access denied".</param>
    public ControllerManager(SessionServices services, Func<bool, string?> findBlocker, Settings settings, bool offUntilRestart, int eagerMs = 120_000)
    {
        this.eagerMs = eagerMs;
        eagerUntil = Environment.TickCount64 + eagerMs;
        this.services = services;
        this.findBlocker = findBlocker;
        this.settings = settings;
        this.offUntilRestart = offUntilRestart;
        UpdateOptions();
    }

    public void Start()
    {
        thread = new Thread(Watch) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "Controller manager" };
        thread.Start();
    }

    public bool Stop(int timeoutMs)
    {
        stop.Set();
        return thread?.Join(timeoutMs) ?? true;
    }

    /// <summary>Look for controllers now, because one may just have arrived.</summary>
    public void Wake() => wake.Set();

    /// <summary>Closes and reopens every connection.</summary>
    public void Reconnect()
    {
        lock (gate)
        {
            reconnect = true;
            eagerUntil = Environment.TickCount64 + eagerMs;
        }
        wake.Set();
    }

    /// <summary>Takes over the settings and the on/off state together, so it can never be briefly on in between.</summary>
    public void Apply(Settings value, bool offUntilRestart)
    {
        lock (gate)
        {
            reconnect |= settings.ShareController != value.ShareController; // only takes effect when opening
            settings = value;
            this.offUntilRestart = offUntilRestart;
            UpdateOptions();
        }
        wake.Set();
    }

    /// <summary>True while the user wants it to wait until somebody signs in.</summary>
    public bool Held
    {
        get { lock (gate) return held; }
        set
        {
            lock (gate)
            {
                if (held == value) return;
                held = value;
                if (!value) eagerUntil = Environment.TickCount64 + eagerMs;
            }
            wake.Set();
        }
    }

    /// <summary>True before sign-in and while the PC is locked.</summary>
    public bool Locked
    {
        get { lock (gate) return locked; }
        set
        {
            lock (gate)
            {
                if (locked == value) return;
                locked = value;
                UpdateOptions();
            }
        }
    }

    /// <summary>Completes once every request made so far has taken effect.</summary>
    public Task SettleAsync()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate) waiting.Add(done);
        wake.Set();
        return done.Task;
    }

    public bool TestRumble(int id) => Find(id)?.TestRumble() ?? false;

    /// <summary>What every working controller is doing now, in order of number.</summary>
    public List<(int Id, PadState State)> GetLive()
    {
        var all = new List<(int Id, PadState)>();
        lock (gate)
            foreach (ControllerSession s in sessions.Values)
                if (s.TryGetLive(out PadState live)) all.Add((s.Id, live));
        all.Sort((a, b) => a.Id - b.Id);
        return all;
    }

    /// <summary>Fills in everything about the controllers. The caller adds the rest.</summary>
    public StatusReport GetStatus()
    {
        lock (gate)
        {
            ControllerStatus[] working = [.. sessions.Values.Select(s => s.GetStatus()).OfType<ControllerStatus>().OrderBy(s => s.Id)];
            // A session that is retrying keeps its last failure, so the status doesn't flicker.
            Failure? blocked = failures.Values.FirstOrDefault(f => f.State == SessionState.Blocked);
            Failure? failed = failures.Values.FirstOrDefault(f => f.State == SessionState.Failed);
            ServiceState state = StatusLogic.Decide(IsOn, driverInstalled, working.Length > 0, blocked is not null, failed is not null);
            return new StatusReport
            {
                State = state,
                OffUntilRestart = state == ServiceState.Off && settings.Enabled && offUntilRestart,
                BlockedBy = state == ServiceState.Blocked ? blocked?.BlockedBy : null,
                Problem = state switch
                {
                    ServiceState.Blocked => blocked?.Message,
                    ServiceState.Problem => failed?.Message,
                    _ => null,
                },
                Controllers = working,
            };
        }
    }

    bool IsOn => settings.Enabled && !offUntilRestart && !held;

    ControllerSession? Find(int id)
    {
        lock (gate) return sessions.Values.FirstOrDefault(s => s.Id == id);
    }

    // Call while holding the gate.
    void UpdateOptions()
    {
        foreach (ControllerSession s in sessions.Values) s.SetOptions(OptionsFor(s));
    }

    // Call while holding the gate.
    PadOptions OptionsFor(ControllerSession session) => OptionsFor(session.Key, NumberFor(session));

    internal PadOptions OptionsFor(string? key, int number)
    {
        PadSettings own = settings.For(key);
        InputProfile profile = locked && settings.StandardLayoutWhenLocked ? InputProfile.Standard : new InputProfile(own);
        return new PadOptions(profile, own.RumbleStrength, own.LightBar, own.BluetoothIdleMinutes)
        {
            Number = number,
            Turbo = own.Turbo && !locked, // it could get in the way of a PIN
        };
    }

    // From a session's own thread, once it knows which controller it has. The gate keeps this in order with changed settings.
    void OnIdentified(ControllerSession session)
    {
        lock (gate) session.SetOptions(OptionsFor(session));
    }

    // Call while holding the gate. A single controller needs no number, so its lights stay as they are.
    int NumberFor(ControllerSession session) =>
        settings.ShowNumbers && sessions.Values.Count(s => s.State == SessionState.Working) > 1 ? session.Id : 0;

    void UpdateNumbers()
    {
        lock (gate)
            foreach (ControllerSession s in sessions.Values)
                if (s.Number != NumberFor(s)) s.SetOptions(OptionsFor(s));
    }

    void UpdateBatteries()
    {
        if (Batteries is null) return;
        var levels = new Dictionary<BatteryPlace, int>();
        lock (gate)
        {
            foreach (ControllerSession s in sessions.Values)
                if (settings.ReportBattery && s.GetStatus() is { Battery: BatteryState.Discharging or BatteryState.Charging or BatteryState.Full } status
                    && s.Place is { Address: not 0 } or { UsbDevice: not null })
                    levels[s.Place] = status.BatteryPercent;
        }
        Batteries.Update(levels);
    }

    void Watch()
    {
        WaitHandle[] waits = [stop, wake, sessionEnded];
        int timeout = RetryMs;
        while (true)
        {
            int which = WaitHandle.WaitAny(waits, timeout); // the timeout retries anything that failed
            if (which == 0) break;
            if (which == 2)
            {
                // Tidy up and try again in a second, not at once, or a failing controller would keep the processor busy.
                timeout = RetryMs;
                continue;
            }
            List<TaskCompletionSource> settled;
            bool on, again;
            lock (gate)
            {
                (settled, waiting) = (waiting, []);
                (on, again, reconnect) = (IsOn, reconnect, false);
            }
            try
            {
                if (!on || again) StopAll();
                if (on) Scan();
                UpdateNumbers();
                UpdateBatteries();
            }
            catch (Exception e) { services.Log.Error("Problem while looking for controllers: " + e.Message); }

            foreach (TaskCompletionSource done in settled) done.SetResult();
            timeout = on ? NextScan() : Timeout.Infinite;
        }
        StopAll();
        UpdateBatteries();
        Batteries?.Finish(1000);
    }

    // Looking costs power, so only look every second while something may be missed or needs another try.
    int NextScan()
    {
        lock (gate)
        {
            bool eager = !ArrivalsReported || Environment.TickCount64 < eagerUntil
                || failures.Count > 0 || sessions.Values.Any(s => s.State != SessionState.Working || s.Number != NumberFor(s)
                    || s.GetStatus() is { ConnectedSeconds: < SettleSeconds }); // so its battery level is passed on soon
            return eager ? RetryMs : QuietMs;
        }
    }

    void StopAll()
    {
        foreach (ControllerSession s in sessions.Values) s.SignalStop();
        foreach (ControllerSession s in sessions.Values)
            if (!s.Stop()) services.Log.Error("A controller connection didn't close in time.");
        lock (gate)
        {
            foreach (ControllerSession s in sessions.Values) s.Dispose();
            sessions.Clear();
            failures.Clear();
            ignored.Clear();
            duplicates.Clear();
        }
    }

    void Scan()
    {
        foreach (var (path, session) in sessions.ToArray())
        {
            if (session.State == SessionState.Working) lock (gate) failures.Remove(path);
            if (session.Finished) Remove(path, session);
        }

        List<string> present = services.Pads.FindPads();
        // Without the driver there is nothing to do, so leave the controllers alone to behave normally.
        CheckDriver();
        lock (gate)
        {
            foreach (string gone in failures.Keys.Except(present, StringComparer.OrdinalIgnoreCase).ToArray()) failures.Remove(gone);
            ignored.IntersectWith(present);
            foreach (string gone in duplicates.Keys.Except(present, StringComparer.OrdinalIgnoreCase).ToArray()) duplicates.Remove(gone);
            if (!driverInstalled) return;
            foreach (string path in present)
            {
                if (sessions.Count >= Protocol.MaxControllers) break;
                if (sessions.ContainsKey(path) || ignored.Contains(path)) continue;
                // The other connection takes over once the one in use has ended.
                if (duplicates.TryGetValue(path, out var pad) && services.Connected.IsUsedOtherwise(pad.Address, pad.Bluetooth)) continue;
                duplicates.Remove(path);
                int id = Enumerable.Range(1, Protocol.MaxControllers).First(n => sessions.Values.All(s => s.Id != n));
                sessions[path] = new ControllerSession(id, path, settings.ShareController, OptionsFor(null, 0), services, OnIdentified, () => sessionEnded.Set());
            }
        }
    }

    void CheckDriver()
    {
        if (sessions.Count == 0) SetDriverInstalled(services.Bus.IsInstalled);
    }

    void SetDriverInstalled(bool value)
    {
        if (driverInstalled == value) return;
        lock (gate) driverInstalled = value;
        if (value) services.Log.Info("The ViGEmBus driver is available.");
        else services.Log.Warning("The ViGEmBus driver is not installed or not running.");
    }

    void Remove(string path, ControllerSession session)
    {
        Failure? failure = null;
        switch (session.State)
        {
            case SessionState.Blocked:
                // Naming it means listing every running program, so don't do that on every try.
                long now = Environment.TickCount64;
                Failure? before = failures.GetValueOrDefault(path);
                bool known = before is { State: SessionState.Blocked } && before.Message == session.Problem && now - before.NamedAt < NameBlockerAgainMs;
                string? by = known ? before!.BlockedBy : findBlocker(session.AccessDenied);
                string hint = by is null ? "Another program may be holding it." : $"It is probably being blocked by {by}.";
                failure = Record(path, session, by, $"{session.Problem} {hint}") with { NamedAt = known ? before!.NamedAt : now };
                break;
            case SessionState.Failed:
                failure = Record(path, session, null, "Problem: " + session.Problem);
                break;
            case SessionState.DriverMissing:
                SetDriverInstalled(false);
                break;
        }
        lock (gate)
        {
            if (failure is null) failures.Remove(path);
            else failures[path] = failure;
            if (session.State == SessionState.NotAGamepad) ignored.Add(path);
            if (session.State == SessionState.Duplicate) duplicates[path] = session.Identity;
            sessions.Remove(path);
            session.Dispose();
        }
    }

    // It is tried again every second, but one line a minute is enough for the same problem.
    Failure Record(string path, ControllerSession session, string? by, string message)
    {
        long now = Environment.TickCount64;
        Failure? before = failures.GetValueOrDefault(path);
        bool same = before is not null && before.State == session.State && before.Message == session.Problem && before.BlockedBy == by;
        if (same && now - before!.LoggedAt < LogAgainMs) return before;
        services.Log.Warning(message);
        return new Failure(session.State, session.Problem!, by, now, now);
    }
}
