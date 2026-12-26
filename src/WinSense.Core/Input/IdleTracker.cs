namespace WinSense.Core.Input;

/// <summary>Decides whether the controller is being used. Ignores the small jitter of resting sticks.</summary>
public struct IdleTracker
{
    const int Jitter = 10;
    DualSenseState reference;
    long lastActive;

    public void Reset(long nowMs)
    {
        lastActive = nowMs;
        reference = default;
    }

    public void Update(in DualSenseState s, long nowMs)
    {
        bool moved = s.Buttons != reference.Buttons
            || Far(s.LeftX, reference.LeftX) || Far(s.LeftY, reference.LeftY)
            || Far(s.RightX, reference.RightX) || Far(s.RightY, reference.RightY)
            || Far(s.LeftTrigger, reference.LeftTrigger) || Far(s.RightTrigger, reference.RightTrigger);
        // A held button counts as use; a stick held still does not, or a worn stick would keep the controller on forever.
        if (!moved && s.Buttons == 0) return;
        if (moved) reference = s;
        lastActive = nowMs;
    }

    public readonly bool IsIdle(int minutes, long nowMs) => minutes > 0 && nowMs - lastActive >= minutes * 60_000L;

    static bool Far(byte a, byte b) => Math.Abs(a - b) > Jitter;
}
