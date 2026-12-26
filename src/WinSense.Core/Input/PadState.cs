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
    Touchpad = 15,
    Mic = 16,
}

/// <summary>What the physical controller reported, before any mapping or dead zones.</summary>
public struct PadState
{
    public const int ButtonCount = 17;

    /// <summary>One bit per <see cref="PadButton"/>.</summary>
    public uint Buttons;
    public byte LeftX, LeftY, RightX, RightY, LeftTrigger, RightTrigger;

    public readonly bool IsPressed(PadButton button) => (Buttons & (1u << (int)button)) != 0;
}
