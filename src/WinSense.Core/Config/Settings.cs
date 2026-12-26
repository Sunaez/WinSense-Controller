using WinSense.Core.Input;
using WinSense.Core.Output;

namespace WinSense.Core.Config;

/// <summary>
/// Everything the user can change. The defaults behave exactly like the prototype. Treat it as read-only once shared:
/// the properties only have setters because the JSON generator loses the defaults of init-only ones when a field is missing.
/// </summary>
public sealed record Settings
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>False after a plain "Turn off", and stays false over a restart. Only the on/off message changes it.</summary>
    public bool Enabled { get; set; } = true;

    public int LeftStickDeadZone { get; set; }
    public int RightStickDeadZone { get; set; }
    public int LeftTriggerDeadZone { get; set; }
    public int RightTriggerDeadZone { get; set; }
    /// <summary>How far a trigger must be pulled, in percent, to count as fully pressed. 100 is normal, less is a hair trigger.</summary>
    public int TriggerFullPress { get; set; } = 100;
    public bool InvertLeftStick { get; set; }
    public bool InvertRightStick { get; set; }
    public bool SwapSticks { get; set; }
    public int RumbleStrength { get; set; } = 100;

    /// <summary>Work from the moment the PC turns on. When false, wait until somebody has signed in.</summary>
    public bool WorkBeforeSignIn { get; set; } = true;

    /// <summary>What each DualSense button does, including the touchpad click and the mic button.</summary>
    public Dictionary<DualSenseButton, XboxButton> Buttons { get; set; } = StandardButtons();

    public LightBar LightBar { get; set; } = new();

    /// <summary>Minutes before an unused Bluetooth controller is turned off. 0 means never.</summary>
    public int BluetoothIdleMinutes { get; set; }

    /// <summary>Ignore remapping and dead zones before sign-in and while the PC is locked.</summary>
    public bool StandardLayoutWhenLocked { get; set; } = true;

    public bool OpenTrayAtSignIn { get; set; } = true;
    public bool NotifyConnected { get; set; }
    public bool NotifyLowBattery { get; set; }
    public bool NotifyProblem { get; set; } = true;

    /// <summary>Program file names, such as "game.exe". They are only compared with running programs, never opened or run.</summary>
    public string[] WarnGames { get; set; } = [];

    public static Dictionary<DualSenseButton, XboxButton> StandardButtons() => new()
    {
        [DualSenseButton.DpadUp] = XboxButton.DpadUp,
        [DualSenseButton.DpadRight] = XboxButton.DpadRight,
        [DualSenseButton.DpadDown] = XboxButton.DpadDown,
        [DualSenseButton.DpadLeft] = XboxButton.DpadLeft,
        [DualSenseButton.Square] = XboxButton.X,
        [DualSenseButton.Cross] = XboxButton.A,
        [DualSenseButton.Circle] = XboxButton.B,
        [DualSenseButton.Triangle] = XboxButton.Y,
        [DualSenseButton.L1] = XboxButton.LeftBumper,
        [DualSenseButton.R1] = XboxButton.RightBumper,
        [DualSenseButton.Create] = XboxButton.View,
        [DualSenseButton.Options] = XboxButton.Menu,
        [DualSenseButton.L3] = XboxButton.LeftStick,
        [DualSenseButton.R3] = XboxButton.RightStick,
        [DualSenseButton.PS] = XboxButton.Xbox,
        [DualSenseButton.Touchpad] = XboxButton.View,
        [DualSenseButton.Mic] = XboxButton.None,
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
