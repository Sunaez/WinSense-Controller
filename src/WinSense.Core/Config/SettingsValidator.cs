using WinSense.Core.Input;
using WinSense.Core.Output;

namespace WinSense.Core.Config;

/// <summary>
/// Makes settings safe to use. Anything out of range goes back to its default and is listed in the problems.
/// The settings file is repaired this way; a message from the app is refused if there is any problem.
/// </summary>
public static class SettingsValidator
{
    public const int MaxDeadZone = 50, MinFullPress = 10, MaxIdleMinutes = 24 * 60, MaxGames = 50, MaxGameLength = 100, MaxOwnTunings = 50;

    static readonly Settings Default = new();

    public static Settings Clean(Settings s, List<string> problems)
    {
        s = s.WithTuning(null, CleanTuning(s.TuningFor(null), problems));
        return s with
        {
            Version = Settings.CurrentVersion,
            Controllers = CleanControllers(s.Controllers, problems),
            RumbleStrength = Range(s.RumbleStrength, 0, 100, Default.RumbleStrength, "rumble strength", problems),
            BluetoothIdleMinutes = Range(s.BluetoothIdleMinutes, 0, MaxIdleMinutes, Default.BluetoothIdleMinutes, "Bluetooth idle time", problems),
            LightBar = CleanLightBar(s.LightBar, problems),
            Buttons = CleanButtons(s.Buttons, problems),
            WarnGames = CleanGames(s.WarnGames, problems),
        };
    }

    static PadTuning CleanTuning(PadTuning t, List<string> problems) => new()
    {
        LeftStickDeadZone = Range(t.LeftStickDeadZone, 0, MaxDeadZone, 0, "left stick dead zone", problems),
        RightStickDeadZone = Range(t.RightStickDeadZone, 0, MaxDeadZone, 0, "right stick dead zone", problems),
        LeftTriggerDeadZone = Range(t.LeftTriggerDeadZone, 0, MaxDeadZone, 0, "left trigger dead zone", problems),
        RightTriggerDeadZone = Range(t.RightTriggerDeadZone, 0, MaxDeadZone, 0, "right trigger dead zone", problems),
        TriggerFullPress = Range(t.TriggerFullPress, MinFullPress, 100, 100, "full trigger press", problems),
    };

    static Dictionary<string, PadTuning> CleanControllers(Dictionary<string, PadTuning>? controllers, List<string> problems)
    {
        var result = new Dictionary<string, PadTuning>();
        if (controllers is null)
        {
            problems.Add("The list of controllers was empty.");
            return result;
        }
        if (controllers.Count > MaxOwnTunings) problems.Add($"More than {MaxOwnTunings} controllers had their own settings.");
        foreach (var (key, tuning) in controllers.Take(MaxOwnTunings))
        {
            if (tuning is null || !PadKey.IsValid(key)) problems.Add("The settings of one controller weren't valid.");
            else result[key] = CleanTuning(tuning, problems);
        }
        return result;
    }

    static int Range(int value, int min, int max, int fallback, string name, List<string> problems)
    {
        if (value >= min && value <= max) return value;
        problems.Add($"The {name} was outside {min} to {max}.");
        return fallback;
    }

    static LightBar CleanLightBar(LightBar? bar, List<string> problems)
    {
        if (bar is null)
        {
            problems.Add("The light bar setting was empty.");
            return new LightBar();
        }
        return bar with { Brightness = Range(bar.Brightness, 0, 100, 100, "light bar brightness", problems) };
    }

    // Always returns an entry for every button. Buttons that aren't listed keep their standard meaning.
    static Dictionary<PadButton, XboxButton> CleanButtons(Dictionary<PadButton, XboxButton>? buttons, List<string> problems)
    {
        var result = Settings.StandardButtons();
        if (buttons is null)
        {
            problems.Add("The button layout was empty.");
            return result;
        }
        foreach (var (button, target) in buttons)
        {
            if (Enum.IsDefined(button) && Enum.IsDefined(target)) result[button] = target;
            else problems.Add("The button layout had a button that doesn't exist.");
        }
        // Before 0.5.0 the touchpad was one button, so both sides start with what it did.
        if (!buttons.ContainsKey(PadButton.TouchpadLeft)) result[PadButton.TouchpadLeft] = result[PadButton.Touchpad];
        if (!buttons.ContainsKey(PadButton.TouchpadRight)) result[PadButton.TouchpadRight] = result[PadButton.Touchpad];
        return result;
    }

    static string[] CleanGames(string[]? games, List<string> problems)
    {
        if (games is null)
        {
            problems.Add("The game list was empty.");
            return [];
        }
        if (games.Length > MaxGames) problems.Add($"The game list had more than {MaxGames} entries.");

        var result = new List<string>();
        foreach (string? game in games.Take(MaxGames))
        {
            string name = game?.Trim() ?? "";
            if (!IsFileName(name)) problems.Add("The game list had an entry that isn't a plain program name.");
            else if (!result.Contains(name, StringComparer.OrdinalIgnoreCase)) result.Add(name);
        }
        return [.. result];
    }

    static bool IsFileName(string name) =>
        name.Length is > 0 and <= MaxGameLength
        && name.Trim('.').Length > 0
        && !name.Any(c => char.IsControl(c) || "\\/:*?\"<>|".Contains(c));
}
