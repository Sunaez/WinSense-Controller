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

    readonly ushort[] targets = new ushort[DualSenseState.ButtonCount];
    readonly int leftStick, rightStick, leftTrigger, rightTrigger;

    public InputProfile(Settings settings)
    {
        foreach (var (button, target) in settings.Buttons)
            if ((uint)button < targets.Length) targets[(int)button] = XboxState.BitFor(target);
        leftStick = settings.LeftStickDeadZone;
        rightStick = settings.RightStickDeadZone;
        leftTrigger = settings.LeftTriggerDeadZone;
        rightTrigger = settings.RightTriggerDeadZone;
    }

    public XboxState Map(in DualSenseState s)
    {
        XboxState x = default;
        for (uint left = s.Buttons; left != 0; left &= left - 1)
        {
            int bit = BitOperations.TrailingZeroCount(left);
            if (bit < targets.Length) x.Buttons |= targets[bit];
        }
        DeadZone.Stick(s.LeftX, s.LeftY, leftStick, out x.LeftX, out x.LeftY);
        DeadZone.Stick(s.RightX, s.RightY, rightStick, out x.RightX, out x.RightY);
        x.LeftTrigger = DeadZone.Trigger(s.LeftTrigger, leftTrigger);
        x.RightTrigger = DeadZone.Trigger(s.RightTrigger, rightTrigger);
        return x;
    }
}
