using WinSense.Core.Input;

namespace WinSense.Core.Output;

/// <summary>
/// Turbo for the triggers. Holding PS and pulling L2 or R2 steps that trigger through off, 8, 12 and 20 presses a second.
/// Used by one thread, once for every report, and it never allocates. All times are in milliseconds from a steady clock.
/// </summary>
public sealed class Turbo
{
    /// <summary>Presses a second for each step.</summary>
    public static ReadOnlySpan<int> Rates => [0, 8, 12, 20];

    /// <summary>What the light bar should show instead of its normal colour.</summary>
    public enum Light { Normal, Dark, Slow, Medium, Fast }

    // A firm pull counts, and it must be let go of properly before the next one.
    const int Pull = 100, Release = 40;
    // Games start to count a trigger as pulled here.
    const int InUse = 30;
    // PS waits for a possible trigger pull. A tap is sent when it is let go of, a long hold after a second.
    const int HoldMs = 1000, TapMs = 60;
    // Three flashes a second at most, because faster ones can be harmful to people with photosensitive epilepsy.
    const int BlinkMs = 340, LitMs = 170, PauseMs = 510, LingerMs = 600;

    struct Side
    {
        public int Step;
        public bool Pulled, Hidden, Firing;
        public long Since;
    }

    Side left, right;
    bool started, psDown, psSent, psUsed;
    long psSince, tapUntil;
    int shownStep = -1; // the step just chosen, while its flashes last
    long shownSince;
    int usedStep; // the step in use, or used a moment ago
    long usedSince, usedUntil;

    public int LeftRate => Rates[left.Step];
    public int RightRate => Rates[right.Step];

    /// <summary>True while something changes with time, so waiting for the next report isn't enough.</summary>
    public bool Busy => shownStep >= 0 || usedStep != 0 || left.Firing || right.Firing || psDown || tapUntil != 0;

    /// <summary>Everything off, as after connecting.</summary>
    public void Reset()
    {
        (left, right) = (default, default);
        (started, psDown, psSent, psUsed) = (false, false, false, false);
        (psSince, tapUntil, shownStep, usedStep) = (0, 0, -1, 0);
    }

    /// <summary>Before mapping: notices the PS and trigger combination and keeps it from the game.</summary>
    public void Before(ref PadState s, long now)
    {
        const uint ps = 1u << (int)PadButton.PS;
        bool down = (s.Buttons & ps) != 0;
        if (down && !psDown)
        {
            // Already held when this began, for example to connect the controller. That press isn't ours.
            (psUsed, psSent, psSince, tapUntil) = (false, !started, now, 0);
        }
        else if (!down && psDown && !psUsed && !psSent)
        {
            tapUntil = now + TapMs;
        }
        psDown = down;
        started = true;

        Watch(ref left, ref s.LeftTrigger, now);
        Watch(ref right, ref s.RightTrigger, now);

        // PS together with another button is a shortcut in some programs, so then it goes through at once.
        if (down && !psUsed && ((s.Buttons & ~ps) != 0 || now - psSince >= HoldMs)) psSent = true;
        if (tapUntil != 0 && now >= tapUntil) tapUntil = 0;
        if ((down && psSent) || tapUntil != 0) s.Buttons |= ps;
        else s.Buttons &= ~ps;
    }

    void Watch(ref Side side, ref byte trigger, long now)
    {
        if (trigger <= Release)
        {
            side.Pulled = false;
            side.Hidden = psDown; // a trigger that was already pulled before PS stays with the game
        }
        else if (side.Hidden && !side.Pulled && trigger >= Pull)
        {
            side.Pulled = true;
            if (psDown)
            {
                psUsed = true;
                side.Step = (side.Step + 1) % Rates.Length;
                // Off shows nothing but the normal colour, at once.
                if (side.Step == 0) (shownStep, usedUntil) = (-1, now);
                else (shownStep, shownSince) = (side.Step, now);
            }
        }
        if (side.Hidden) trigger = 0;
    }

    /// <summary>Also before mapping, so it works whatever the trigger acts as: lets go of a held one and pulls it again at the chosen speed.</summary>
    public void Repeat(ref PadState s, InputProfile profile, long now)
    {
        Fire(ref left, ref s.LeftTrigger, profile.Pull(s, right: false), now);
        Fire(ref right, ref s.RightTrigger, profile.Pull(s, right: true), now);
    }

    /// <param name="pull">What is left of it after the dead zone.</param>
    static void Fire(ref Side side, ref byte trigger, byte pull, long now)
    {
        if (side.Step == 0 || pull <= InUse)
        {
            side.Firing = false;
            return;
        }
        if (!side.Firing) (side.Firing, side.Since) = (true, now);
        if (((now - side.Since) * 2 * Rates[side.Step] / 1000 & 1) != 0) trigger = 0;
    }

    /// <summary>
    /// The step is shown by colour and by the number of flashes: 1 for the slowest and 3 for the fastest. Once when it is
    /// chosen, and again and again while it is in use. Off is the normal colour.
    /// </summary>
    public Light LightAt(long now)
    {
        if (shownStep >= 0)
        {
            long t = now - shownSince;
            if (t < shownStep * BlinkMs) return Blink(shownStep, t);
            shownStep = -1;
        }
        if (left.Firing || right.Firing)
        {
            // With both in use, the one pulled last is shown.
            int step = left.Firing && (!right.Firing || left.Since > right.Since) ? left.Step : right.Step;
            if (step != usedStep) (usedStep, usedSince) = (step, now);
            usedUntil = now + LingerMs; // so tapping the trigger quickly doesn't make the light flash quickly
        }
        else if (now >= usedUntil)
        {
            usedStep = 0;
        }
        return usedStep == 0 ? Light.Normal : Blink(usedStep, (now - usedSince) % (usedStep * BlinkMs + PauseMs));
    }

    static Light Blink(int step, long t) => t < step * BlinkMs && t % BlinkMs < LitMs ? Light.Dark + step : Light.Dark;
}
