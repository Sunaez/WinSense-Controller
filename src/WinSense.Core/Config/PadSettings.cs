using WinSense.Core.Input;
using WinSense.Core.Output;

namespace WinSense.Core.Config;

/// <summary>Everything that can be set for one controller. The defaults behave exactly like the prototype.</summary>
public record PadSettings
{
    /// <summary>What the user calls this controller. Empty for the usual name. Only shown on this PC, never in a log or report.</summary>
    public string Name { get; set; } = "";

    public int LeftStickDeadZone { get; set; }
    public int RightStickDeadZone { get; set; }
    public int LeftTriggerDeadZone { get; set; }
    public int RightTriggerDeadZone { get; set; }
    /// <summary>How far a trigger must be pulled, in percent, to count as fully pressed. 100 is normal, less is a hair trigger.</summary>
    public int TriggerFullPress { get; set; } = 100;
    /// <summary>True limits the stick to a circle. False sends what it reports, which reaches further into the corners.</summary>
    public bool LeftStickCircular { get; set; }
    public bool RightStickCircular { get; set; }
    public bool InvertLeftStick { get; set; }
    public bool InvertRightStick { get; set; }
    public bool SwapSticks { get; set; }

    /// <summary>What each button and trigger does. Ones the controller doesn't have are in here too.</summary>
    public Dictionary<PadButton, XboxButton> Buttons { get; set; } = StandardButtons();

    /// <summary>Holding PS and pulling a trigger chooses its turbo speed. Never at the lock screen.</summary>
    public bool Turbo { get; set; } = true;

    public int RumbleStrength { get; set; } = 100;
    public LightBar LightBar { get; set; } = new();

    /// <summary>Minutes before it is turned off when unused, on Bluetooth only. 0 means never.</summary>
    public int BluetoothIdleMinutes { get; set; }

    /// <summary>Only these values, also when this is really a <see cref="Settings"/>.</summary>
    public PadSettings Plain() => new(this);

    /// <summary>Everything back to how it is without any changes, except the name. Stays what it is, so the rest of a <see cref="Settings"/> is kept.</summary>
    public PadSettings Standard()
    {
        var d = new PadSettings();
        return this with
        {
            LeftStickDeadZone = d.LeftStickDeadZone, RightStickDeadZone = d.RightStickDeadZone,
            LeftTriggerDeadZone = d.LeftTriggerDeadZone, RightTriggerDeadZone = d.RightTriggerDeadZone, TriggerFullPress = d.TriggerFullPress,
            LeftStickCircular = d.LeftStickCircular, RightStickCircular = d.RightStickCircular,
            InvertLeftStick = d.InvertLeftStick, InvertRightStick = d.InvertRightStick, SwapSticks = d.SwapSticks,
            Buttons = d.Buttons, Turbo = d.Turbo, RumbleStrength = d.RumbleStrength, LightBar = d.LightBar, BluetoothIdleMinutes = d.BluetoothIdleMinutes,
        };
    }

    /// <summary>A press of the touchpad without a known side does what the left side does.</summary>
    public PadSettings WithButton(PadButton button, XboxButton target)
    {
        var buttons = new Dictionary<PadButton, XboxButton>(Buttons) { [button] = target };
        if (button == PadButton.TouchpadLeft) buttons[PadButton.Touchpad] = target;
        return this with { Buttons = buttons };
    }

    public static Dictionary<PadButton, XboxButton> StandardButtons() => new()
    {
        [PadButton.DpadUp] = XboxButton.DpadUp,
        [PadButton.DpadRight] = XboxButton.DpadRight,
        [PadButton.DpadDown] = XboxButton.DpadDown,
        [PadButton.DpadLeft] = XboxButton.DpadLeft,
        [PadButton.Square] = XboxButton.X,
        [PadButton.Cross] = XboxButton.A,
        [PadButton.Circle] = XboxButton.B,
        [PadButton.Triangle] = XboxButton.Y,
        [PadButton.L1] = XboxButton.LeftBumper,
        [PadButton.R1] = XboxButton.RightBumper,
        [PadButton.Create] = XboxButton.View,
        [PadButton.Options] = XboxButton.Menu,
        [PadButton.L3] = XboxButton.LeftStick,
        [PadButton.R3] = XboxButton.RightStick,
        [PadButton.PS] = XboxButton.Xbox,
        [PadButton.Touchpad] = XboxButton.View,
        [PadButton.Mic] = XboxButton.None,
        [PadButton.TouchpadLeft] = XboxButton.View,
        [PadButton.TouchpadRight] = XboxButton.View,
        [PadButton.FnLeft] = XboxButton.None,
        [PadButton.FnRight] = XboxButton.None,
        [PadButton.BackLeft] = XboxButton.None,
        [PadButton.BackRight] = XboxButton.None,
        [PadButton.L2] = XboxButton.LeftTrigger,
        [PadButton.R2] = XboxButton.RightTrigger,
    };
}

public sealed record LightBar
{
    /// <summary>False leaves the light bar exactly as the controller sets it.</summary>
    public bool Change { get; set; }
    public byte Red { get; set; }
    public byte Green { get; set; }
    public byte Blue { get; set; } = 255;
    public int Brightness { get; set; } = 100;
}
