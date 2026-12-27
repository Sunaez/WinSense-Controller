namespace WinSense.Core.Input;

/// <summary>Every digital button that can be remapped, named as on the DualSense. On a DualShock 4 Create is called Share, and there is no mic button. The number is its bit in <see cref="PadState.Buttons"/>.</summary>
public enum PadButton
{
    DpadUp = 0,
    DpadRight = 1,
    DpadDown = 2,
    DpadLeft = 3,
    Square = 4,
    Cross = 5,
    Circle = 6,
    Triangle = 7,
    L1 = 8,
    R1 = 9,
    Create = 10,
    Options = 11,
    L3 = 12,
    R3 = 13,
    PS = 14,
    /// <summary>A press of the touchpad when the controller doesn't say where the finger is. It does what the left side does.</summary>
    Touchpad = 15,
    Mic = 16,
    /// <summary>DualSense only, like the right side. With a finger on both sides, both count.</summary>
    TouchpadLeft = 17,
    TouchpadRight = 18,
    /// <summary>DualSense Edge only, like the next three: the small button below the left stick.</summary>
    FnLeft = 19,
    FnRight = 20,
    /// <summary>The paddle or half dome at the back.</summary>
    BackLeft = 21,
    BackRight = 22,
    /// <summary>The triggers are here to have a place in the layout. How far they are pulled is in <see cref="PadState.LeftTrigger"/>, and their bits are never set.</summary>
    L2 = 23,
    R2 = 24,
}

/// <summary>What the physical controller reported, before any mapping or dead zones.</summary>
public struct PadState
{
    public const int ButtonCount = 25;

    /// <summary>One bit per <see cref="PadButton"/>.</summary>
    public uint Buttons;
    public byte LeftX, LeftY, RightX, RightY, LeftTrigger, RightTrigger;

    const uint TouchpadBits = 1u << (int)PadButton.Touchpad | 1u << (int)PadButton.TouchpadLeft | 1u << (int)PadButton.TouchpadRight;

    /// <summary>A finger sliding across the touchpad during a press doesn't change which side was pressed.</summary>
    public void KeepTouchpadSide(in PadState before)
    {
        if ((Buttons & TouchpadBits) != 0 && (before.Buttons & TouchpadBits) != 0)
            Buttons = (Buttons & ~TouchpadBits) | (before.Buttons & TouchpadBits);
    }

    public readonly bool IsPressed(PadButton button) => (Buttons & (1u << (int)button)) != 0;
}
