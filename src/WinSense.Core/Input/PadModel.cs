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
}
