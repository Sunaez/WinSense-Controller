using WinSense.Core.Input;
using WinSense.Core.Output;

namespace WinSense.App;

/// <summary>The words for buttons, on both sides.</summary>
static class PadNames
{
    public static readonly Choice<XboxButton>[] Targets =
    [
        new("A", XboxButton.A), new("B", XboxButton.B), new("X", XboxButton.X), new("Y", XboxButton.Y),
        new("Left bumper", XboxButton.LeftBumper), new("Right bumper", XboxButton.RightBumper),
        new("Left trigger", XboxButton.LeftTrigger), new("Right trigger", XboxButton.RightTrigger),
        new("Left stick press", XboxButton.LeftStick), new("Right stick press", XboxButton.RightStick),
        new("D-pad up", XboxButton.DpadUp), new("D-pad down", XboxButton.DpadDown), new("D-pad left", XboxButton.DpadLeft), new("D-pad right", XboxButton.DpadRight),
        new("View", XboxButton.View), new("Menu", XboxButton.Menu), new("Xbox button", XboxButton.Xbox), new("Nothing", XboxButton.None),
    ];

    public static string Of(XboxButton b) => Targets.First(t => t.Value == b).Text;

    public static string Of(PadButton b, PadModel model) => b switch
    {
        PadButton.DpadUp => "D-pad up", PadButton.DpadDown => "D-pad down", PadButton.DpadLeft => "D-pad left", PadButton.DpadRight => "D-pad right",
        PadButton.Create => model == PadModel.DualShock4 ? "Share" : "Create",
        PadButton.PS => "PS button", PadButton.Mic => "Mic button",
        PadButton.L3 => "Left stick press", PadButton.R3 => "Right stick press",
        PadButton.TouchpadLeft or PadButton.Touchpad => model == PadModel.DualShock4 ? "Touchpad" : "Touchpad left",
        PadButton.TouchpadRight => "Touchpad right",
        PadButton.FnLeft => "Left Fn button", PadButton.FnRight => "Right Fn button",
        PadButton.BackLeft => "Left back button", PadButton.BackRight => "Right back button",
        _ => b.ToString(),
    };
}
