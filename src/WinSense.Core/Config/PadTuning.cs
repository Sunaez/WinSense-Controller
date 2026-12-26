namespace WinSense.Core.Config;

/// <summary>The dead zones and trigger response of one controller.</summary>
public sealed record PadTuning
{
    public int LeftStickDeadZone { get; set; }
    public int RightStickDeadZone { get; set; }
    public int LeftTriggerDeadZone { get; set; }
    public int RightTriggerDeadZone { get; set; }
    /// <summary>How far a trigger must be pulled, in percent, to count as fully pressed. 100 is normal, less is a hair trigger.</summary>
    public int TriggerFullPress { get; set; } = 100;
}
