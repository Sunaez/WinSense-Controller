namespace WinSense.Core.Input;

public enum PadModel
{
    DualSense,
    DualSenseEdge,
    /// <summary>Both versions of the PS4 controller.</summary>
    DualShock4,
}

public static class PadModels
{
    public static string Name(this PadModel model) => model switch
    {
        PadModel.DualSenseEdge => "DualSense Edge",
        PadModel.DualShock4 => "DualShock 4",
        _ => "DualSense",
    };

    /// <summary>Whether this kind of controller has the button at all. The whole touchpad of a DualShock 4 counts as the left half.</summary>
    public static bool Has(this PadModel model, PadButton button) => button switch
    {
        PadButton.FnLeft or PadButton.FnRight or PadButton.BackLeft or PadButton.BackRight => model == PadModel.DualSenseEdge,
        PadButton.Mic or PadButton.TouchpadRight => model != PadModel.DualShock4,
        _ => true,
    };
}
