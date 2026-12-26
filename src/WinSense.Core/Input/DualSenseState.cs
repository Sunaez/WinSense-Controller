namespace WinSense.Core.Input;

/// <summary>Every digital button on the DualSense that can be remapped. The number is its bit in <see cref="DualSenseState.Buttons"/>.</summary>
public enum DualSenseButton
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
public struct DualSenseState
{
    public const int ButtonCount = 17;

    /// <summary>One bit per <see cref="DualSenseButton"/>.</summary>
    public uint Buttons;
    public byte LeftX, LeftY, RightX, RightY, LeftTrigger, RightTrigger;

    public readonly bool IsPressed(DualSenseButton button) => (Buttons & (1u << (int)button)) != 0;
}
