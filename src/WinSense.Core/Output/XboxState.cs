namespace WinSense.Core.Output;

/// <summary>What a DualSense button can be mapped to.</summary>
public enum XboxButton
{
    None = 0,
    DpadUp,
    DpadDown,
    DpadLeft,
    DpadRight,
    Menu,
    View,
    LeftStick,
    RightStick,
    LeftBumper,
    RightBumper,
    Xbox,
    A,
    B,
    X,
    Y,
    /// <summary>The triggers have no bit of their own. A button pulls them all the way.</summary>
    LeftTrigger,
    RightTrigger,
}

/// <summary>The state of the virtual Xbox 360 controller, in the units the driver expects.</summary>
public struct XboxState : IEquatable<XboxState>
{
    public ushort Buttons;
    public byte LeftTrigger, RightTrigger;
    public short LeftX, LeftY, RightX, RightY;

    public readonly bool Equals(XboxState o) =>
        Buttons == o.Buttons && LeftTrigger == o.LeftTrigger && RightTrigger == o.RightTrigger
        && LeftX == o.LeftX && LeftY == o.LeftY && RightX == o.RightX && RightY == o.RightY;

    public override readonly bool Equals(object? obj) => obj is XboxState o && Equals(o);
    public override readonly int GetHashCode() => HashCode.Combine(Buttons, LeftTrigger, RightTrigger, LeftX, LeftY, RightX, RightY);
    public static bool operator ==(XboxState a, XboxState b) => a.Equals(b);
    public static bool operator !=(XboxState a, XboxState b) => !a.Equals(b);

    /// <summary>The bit each button uses in <see cref="Buttons"/>. 0 for the triggers, which are values.</summary>
    public static ushort BitFor(XboxButton button) => button switch
    {
        XboxButton.DpadUp => 0x0001,
        XboxButton.DpadDown => 0x0002,
        XboxButton.DpadLeft => 0x0004,
        XboxButton.DpadRight => 0x0008,
        XboxButton.Menu => 0x0010,
        XboxButton.View => 0x0020,
        XboxButton.LeftStick => 0x0040,
        XboxButton.RightStick => 0x0080,
        XboxButton.LeftBumper => 0x0100,
        XboxButton.RightBumper => 0x0200,
        XboxButton.Xbox => 0x0400,
        XboxButton.A => 0x1000,
        XboxButton.B => 0x2000,
        XboxButton.X => 0x4000,
        XboxButton.Y => 0x8000,
        _ => 0,
    };
}
