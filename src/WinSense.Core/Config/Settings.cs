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

    /// <summary>What each button does, including the touchpad click and the mic button.</summary>
    public Dictionary<PadButton, XboxButton> Buttons { get; set; } = StandardButtons();

    public LightBar LightBar { get; set; } = new();

    /// <summary>With two or more controllers, show each one's number on its lights.</summary>
    public bool ShowNumbers { get; set; } = true;

    /// <summary>Tell Windows the battery level of Bluetooth controllers, for apps that show the batteries of all devices.</summary>
    public bool ReportBattery { get; set; } = true;

    /// <summary>Let other programs use the controller too. Battery apps can then read it, but games may see two controllers.</summary>
    public bool ShareController { get; set; }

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
