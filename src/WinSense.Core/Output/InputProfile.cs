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
    public static readonly InputProfile Standard = new(new PadSettings());

    readonly ushort[] targets = new ushort[PadState.ButtonCount];
    readonly int leftStick, rightStick, leftTrigger, rightTrigger, fullPress;
    readonly bool invertLeft, invertRight, circleLeft, circleRight, swap;

    public InputProfile(PadSettings settings)
    {
        foreach (var (button, target) in settings.Buttons)
            if ((uint)button < targets.Length) targets[(int)button] = XboxState.BitFor(target);
        leftStick = settings.LeftStickDeadZone;
        rightStick = settings.RightStickDeadZone;
        leftTrigger = settings.LeftTriggerDeadZone;
        rightTrigger = settings.RightTriggerDeadZone;
        fullPress = settings.TriggerFullPress;
        invertLeft = settings.InvertLeftStick;
        invertRight = settings.InvertRightStick;
        circleLeft = settings.LeftStickCircular;
        circleRight = settings.RightStickCircular;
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
        if (circleLeft) DeadZone.Circle(ref x.LeftX, ref x.LeftY);
        if (circleRight) DeadZone.Circle(ref x.RightX, ref x.RightY);
        if (invertLeft) x.LeftY = (short)~x.LeftY; // swaps the two ends exactly, with no overflow at -32768
        if (invertRight) x.RightY = (short)~x.RightY;
        if (swap) (x.LeftX, x.LeftY, x.RightX, x.RightY) = (x.RightX, x.RightY, x.LeftX, x.LeftY);
        x.LeftTrigger = DeadZone.Trigger(s.LeftTrigger, leftTrigger, fullPress);
        x.RightTrigger = DeadZone.Trigger(s.RightTrigger, rightTrigger, fullPress);
        return x;
    }
}
