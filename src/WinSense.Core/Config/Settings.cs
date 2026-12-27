using WinSense.Core.Input;

namespace WinSense.Core.Config;

/// <summary>
/// Everything the user can change. The controller settings directly in here are for controllers that have none of their
/// own yet. Treat it as read-only once shared: the properties only have setters because the JSON generator loses the
/// defaults of init-only ones when a field is missing.
/// </summary>
public sealed record Settings : PadSettings
{
    public const int CurrentVersion = 3;
    /// <summary>Keeps the settings well within the size of one message.</summary>
    public const int MaxControllers = 20;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>False after a plain "Turn off", and stays false over a restart. Only the on/off message changes it.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Controllers with their own settings, by <see cref="PadKey"/>, the longest known first.</summary>
    public Dictionary<string, PadSettings> Controllers { get; set; } = [];

    /// <summary>Work from the moment the PC turns on. When false, wait until somebody has signed in.</summary>
    public bool WorkBeforeSignIn { get; set; } = true;

    /// <summary>Ignore changed buttons, sticks and triggers before sign-in and while the PC is locked.</summary>
    public bool StandardLayoutWhenLocked { get; set; } = true;

    /// <summary>With two or more controllers, show each one's number on its lights.</summary>
    public bool ShowNumbers { get; set; } = true;

    /// <summary>Tell Windows the battery level of the controllers, for apps that show the batteries of all devices.</summary>
    public bool ReportBattery { get; set; } = true;

    /// <summary>Let other programs use the controller too. Battery apps can then read it, but games may see two controllers.</summary>
    public bool ShareController { get; set; }

    public bool OpenTrayAtSignIn { get; set; } = true;
    public bool NotifyConnected { get; set; }
    public bool NotifyLowBattery { get; set; }
    public bool NotifyProblem { get; set; } = true;

    /// <summary>Program file names, such as "game.exe". They are only compared with running programs, never opened or run.</summary>
    public string[] WarnGames { get; set; } = [];

    /// <summary>The name the user gave a controller, or null.</summary>
    public string? NameOf(string? key) => key is not null && Controllers.TryGetValue(key, out PadSettings? own) && own.Name.Length > 0 ? own.Name : null;

    /// <param name="key">The controller, or null for one that can't be told apart from others.</param>
    public PadSettings For(string? key) => key is not null && Controllers.TryGetValue(key, out PadSettings? own) ? own : this;

    /// <summary>Changes one controller, which from then on has its own settings. Null changes those for controllers without.</summary>
    public Settings With(string? key, Func<PadSettings, PadSettings> change)
    {
        if (key is null) return (Settings)change(this);
        var all = new Dictionary<string, PadSettings>(Controllers);
        if (!all.ContainsKey(key) && all.Count >= MaxControllers) all.Remove(all.Keys.First());
        all[key] = change(For(key).Plain());
        return this with { Controllers = all };
    }
}
