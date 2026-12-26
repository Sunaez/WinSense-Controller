namespace WinSense.Service.Controllers;

/// <summary>
/// Notices one controller that is connected by cable and by Bluetooth at the same time, so that games don't get two.
/// Only that combination counts: cheap copies often share one address, and two of those are still two controllers.
/// </summary>
sealed class ConnectedPads
{
    readonly List<(ulong Address, bool Bluetooth)> used = []; // guarded by itself

    /// <summary>False if the same controller is already in use over its other connection.</summary>
    public bool TryUse(ulong address, bool bluetooth)
    {
        lock (used)
        {
            if (IsUsedOtherwise(address, bluetooth)) return false;
            used.Add((address, bluetooth));
            return true;
        }
    }

    public void Release(ulong address, bool bluetooth)
    {
        lock (used) used.Remove((address, bluetooth));
    }

    /// <param name="address">0 when the controller didn't tell us.</param>
    public bool IsUsedOtherwise(ulong address, bool bluetooth)
    {
        lock (used) return address != 0 && used.Contains((address, !bluetooth));
    }
}
