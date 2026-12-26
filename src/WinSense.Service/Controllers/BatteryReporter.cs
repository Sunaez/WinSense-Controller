using WinSense.Core.Logging;

namespace WinSense.Service.Controllers;

/// <summary>Where Windows keeps a battery level: with the paired Bluetooth device, and with the USB device while on a cable.</summary>
readonly record struct BatteryPlace(ulong Address, string? UsbDevice);

/// <summary>
/// Passes the battery levels of the controllers on to Windows, for apps that show the batteries of all devices.
/// The writing happens in the background, because Windows may take its time and controllers must never wait for this.
/// </summary>
/// <param name="write">Sets the level in percent in one place, or removes it when null. False if that didn't work.</param>
sealed class BatteryReporter(Func<BatteryPlace, int?, bool> write, ILog log)
{
    readonly Lock gate = new();
    readonly Dictionary<BatteryPlace, int> written = []; // only touched by the one running worker
    readonly ManualResetEventSlim idle = new(true);
    IReadOnlyDictionary<BatteryPlace, int> wanted = new Dictionary<BatteryPlace, int>(); // guarded by gate
    bool pending;                                                          // guarded by gate
    bool toldFailure;

    /// <param name="levels">Everything that should be shown now. Anything missing is removed again.</param>
    public void Update(IReadOnlyDictionary<BatteryPlace, int> levels)
    {
        lock (gate)
        {
            if (levels.Count == wanted.Count && levels.All(l => wanted.TryGetValue(l.Key, out int old) && old == l.Value)) return;
            wanted = levels;
            pending = true;
            if (!idle.IsSet) return; // the running worker sees it
            idle.Reset();
        }
        ThreadPool.UnsafeQueueUserWorkItem(_ => Work(), null);
    }

    /// <summary>Waits until the last update has been written.</summary>
    public bool Finish(int timeoutMs) => idle.Wait(timeoutMs);

    void Work()
    {
        while (true)
        {
            IReadOnlyDictionary<BatteryPlace, int> now;
            lock (gate)
            {
                if (!pending)
                {
                    idle.Set();
                    return;
                }
                pending = false;
                now = wanted;
            }
            // Removing comes first: after changing from cable to Bluetooth, both places share the Bluetooth device.
            foreach (BatteryPlace gone in written.Keys.Except(now.Keys).ToArray())
            {
                Try(gone, null);
                written.Remove(gone);
            }
            foreach (var (place, percent) in now)
            {
                if (written.TryGetValue(place, out int old) && old == percent) continue;
                Try(place, percent);
                written[place] = percent; // also after a failure: the next change tries again, which is often enough
            }
        }
    }

    void Try(BatteryPlace place, int? percent)
    {
        string? why = null;
        try { if (write(place, percent)) return; }
        catch (Exception e) { why = $" (error {e.HResult & 0xFFFF})"; }
        if (toldFailure || percent is null) return;
        toldFailure = true;
        log.Warning($"The battery level couldn't be passed on to Windows{why}. The controller itself isn't affected.");
    }
}
