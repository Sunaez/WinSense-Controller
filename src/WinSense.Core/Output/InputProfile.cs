using System.Numerics;
using WinSense.Core.Config;
using WinSense.Core.Input;

namespace WinSense.Core.Output;

/// <summary>
/// Turns a DualSense state into an Xbox state. Built once from the settings and never changed afterwards, so the input
/// thread can use it without locks or allocations.
/// </summary>
public sealed class InputProfile
{
    /// <summary>Exactly what the prototype does. Also used at the lock screen.</summary>
    public static readonly InputProfile Standard = new(new Settings());

    readonly ushort[] targets = new ushort[PadState.ButtonCount];
    readonly int leftStick, rightStick, leftTrigger, rightTrigger, fullPress;
    readonly bool invertLeft, invertRight, swap;

    /// <param name="key">The controller it is for, see <see cref="PadKey"/>.</param>
    public InputProfile(Settings settings, string? key = null)
    {
        PadTuning tuning = settings.TuningFor(key);
        foreach (var (button, target) in settings.Buttons)
            if ((uint)button < targets.Length) targets[(int)button] = XboxState.BitFor(target);
        leftStick = tuning.LeftStickDeadZone;
        rightStick = tuning.RightStickDeadZone;
        leftTrigger = tuning.LeftTriggerDeadZone;
        rightTrigger = tuning.RightTriggerDeadZone;
        fullPress = tuning.TriggerFullPress;
        invertLeft = settings.InvertLeftStick;
        invertRight = settings.InvertRightStick;
        swap = settings.SwapSticks;
    }

    public XboxState Map(in PadState s)
    {
        XboxState x = default;
        for (uint left = s.Buttons; left != 0; left &= left - 1)
        {
            int bit = BitOperations.TrailingZeroCount(left);
            if (bit < targets.Length) x.Buttons |= targets[bit];
        }
        DeadZone.Stick(s.LeftX, s.LeftY, leftStick, out x.LeftX, out x.LeftY);
        DeadZone.Stick(s.RightX, s.RightY, rightStick, out x.RightX, out x.RightY);
        if (invertLeft) x.LeftY = (short)~x.LeftY; // swaps the two ends exactly, with no overflow at -32768
        if (invertRight) x.RightY = (short)~x.RightY;
        if (swap) (x.LeftX, x.LeftY, x.RightX, x.RightY) = (x.RightX, x.RightY, x.LeftX, x.LeftY);
        x.LeftTrigger = DeadZone.Trigger(s.LeftTrigger, leftTrigger, fullPress);
        x.RightTrigger = DeadZone.Trigger(s.RightTrigger, rightTrigger, fullPress);
        return x;
    }
}
