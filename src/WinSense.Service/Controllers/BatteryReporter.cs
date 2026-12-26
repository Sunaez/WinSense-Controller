using WinSense.Core.Logging;

namespace WinSense.Service.Controllers;

/// <summary>
/// Passes the battery level of Bluetooth controllers on to Windows, for apps that show the batteries of all devices.
/// The writing happens in the background, because Windows may take its time and controllers must never wait for this.
/// </summary>
/// <param name="write">Sets the level in percent for an address, or removes it when null. False if that didn't work.</param>
sealed class BatteryReporter(Func<ulong, int?, bool> write, ILog log)
{
    readonly Lock gate = new();
    readonly Dictionary<ulong, int> written = []; // only touched by the one running worker
    readonly ManualResetEventSlim idle = new(true);
    IReadOnlyDictionary<ulong, int> wanted = new Dictionary<ulong, int>(); // guarded by gate
    bool pending;                                                          // guarded by gate
    bool toldFailure;

    /// <param name="levels">Everything that should be shown now. Anything missing is removed again.</param>
    public void Update(IReadOnlyDictionary<ulong, int> levels)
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
            IReadOnlyDictionary<ulong, int> now;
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
            foreach (ulong gone in written.Keys.Except(now.Keys).ToArray())
            {
                Try(gone, null);
                written.Remove(gone);
            }
            foreach (var (address, percent) in now)
            {
                if (written.TryGetValue(address, out int old) && old == percent) continue;
                Try(address, percent);
                written[address] = percent; // also after a failure: the next change tries again, which is often enough
            }
        }
    }

    void Try(ulong address, int? percent)
    {
        string? why = null;
        try { if (write(address, percent)) return; }
        catch (Exception e) { why = $" (error {e.HResult & 0xFFFF})"; }
        if (toldFailure || percent is null) return;
        toldFailure = true;
        log.Warning($"The battery level couldn't be passed on to Windows{why}. The controller itself isn't affected.");
    }
}
