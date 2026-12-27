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

    // A trigger that acts as a button is pressed half way to where it counts as fully pulled, and let go of a little
    // before that, so that holding it right at the edge doesn't press the button again and again.
    const int Press = 128, LetGo = 96;
    const uint L2 = 1u << (int)PadButton.L2, R2 = 1u << (int)PadButton.R2;

    readonly ushort[] targets = new ushort[PadState.ButtonCount];
    readonly uint pullLeft, pullRight; // the buttons that act as a trigger
    readonly XboxButton leftActs, rightActs;
    readonly int leftStick, rightStick, leftTrigger, rightTrigger, fullPress;
    readonly bool invertLeft, invertRight, circleLeft, circleRight, swap;

    public InputProfile(PadSettings settings)
    {
        foreach (var (button, target) in settings.Buttons)
        {
            if ((uint)button >= targets.Length) continue;
            targets[(int)button] = XboxState.BitFor(target);
            if (button == PadButton.L2) leftActs = target;
            else if (button == PadButton.R2) rightActs = target;
            else if (target == XboxButton.LeftTrigger) pullLeft |= 1u << (int)button;
            else if (target == XboxButton.RightTrigger) pullRight |= 1u << (int)button;
        }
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

    /// <summary>How far L2 or R2 is pulled, after its dead zone and full press.</summary>
    public byte Pull(in PadState s, bool right) =>
        right ? DeadZone.Trigger(s.RightTrigger, rightTrigger, fullPress) : DeadZone.Trigger(s.LeftTrigger, leftTrigger, fullPress);

    public XboxState Map(in PadState s)
    {
        uint none = 0;
        return Map(s, ref none);
    }

    /// <param name="held">Which triggers count as pressed when they act as a button. Pass the same one for every report.</param>
    public XboxState Map(in PadState s, ref uint held)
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
        if ((s.Buttons & pullLeft) != 0) x.LeftTrigger = 255;
        if ((s.Buttons & pullRight) != 0) x.RightTrigger = 255;
        Trigger(ref x, Pull(s, right: false), leftActs, L2, ref held);
        Trigger(ref x, Pull(s, right: true), rightActs, R2, ref held);
        return x;
    }

    static void Trigger(ref XboxState x, byte pull, XboxButton acts, uint bit, ref uint held)
    {
        if (pull >= ((held & bit) != 0 ? LetGo : Press)) held |= bit;
        else held &= ~bit;
        if (acts == XboxButton.LeftTrigger) x.LeftTrigger = Math.Max(x.LeftTrigger, pull);
        else if (acts == XboxButton.RightTrigger) x.RightTrigger = Math.Max(x.RightTrigger, pull);
        else if ((held & bit) != 0) x.Buttons |= XboxState.BitFor(acts);
    }
}
