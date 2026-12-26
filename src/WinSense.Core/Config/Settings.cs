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

    // These five are for every controller without an entry in Controllers.
    public int LeftStickDeadZone { get; set; }
    public int RightStickDeadZone { get; set; }
    public int LeftTriggerDeadZone { get; set; }
    public int RightTriggerDeadZone { get; set; }
    /// <summary>How far a trigger must be pulled, in percent, to count as fully pressed. 100 is normal, less is a hair trigger.</summary>
    public int TriggerFullPress { get; set; } = 100;

    /// <summary>Controllers with their own dead zones and trigger response, by <see cref="PadKey"/>.</summary>
    public Dictionary<string, PadTuning> Controllers { get; set; } = [];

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

    /// <summary>Holding PS and pulling a trigger chooses its turbo speed. Never at the lock screen.</summary>
    public bool Turbo { get; set; } = true;

    /// <summary>Tell Windows the battery level of the controllers, for apps that show the batteries of all devices.</summary>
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

    public bool HasOwnTuning(string? key) => key is not null && Controllers.ContainsKey(key);

    /// <summary>What applies to a controller. Null means one without its own settings.</summary>
    public PadTuning TuningFor(string? key) => key is not null && Controllers.TryGetValue(key, out PadTuning? own) ? own : new PadTuning
    {
        LeftStickDeadZone = LeftStickDeadZone, RightStickDeadZone = RightStickDeadZone,
        LeftTriggerDeadZone = LeftTriggerDeadZone, RightTriggerDeadZone = RightTriggerDeadZone, TriggerFullPress = TriggerFullPress,
    };

    public Settings WithTuning(string? key, PadTuning t) => key is not null ? this with { Controllers = new(Controllers) { [key] = t } } : this with
    {
        LeftStickDeadZone = t.LeftStickDeadZone, RightStickDeadZone = t.RightStickDeadZone,
        LeftTriggerDeadZone = t.LeftTriggerDeadZone, RightTriggerDeadZone = t.RightTriggerDeadZone, TriggerFullPress = t.TriggerFullPress,
    };

    public Settings WithoutTuning(string key)
    {
        var rest = new Dictionary<string, PadTuning>(Controllers);
        rest.Remove(key);
        return this with { Controllers = rest };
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
