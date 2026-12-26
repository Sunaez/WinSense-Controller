using WinSense.Core.Input;
using WinSense.Core.Output;

namespace WinSense.Core.Config;

/// <summary>
/// Makes settings safe to use. Anything out of range goes back to its default and is listed in the problems.
/// The settings file is repaired this way; a message from the app is refused if there is any problem.
/// </summary>
public static class SettingsValidator
{
    public const int MaxDeadZone = 50, MinFullPress = 10, MaxIdleMinutes = 24 * 60, MaxGames = 50, MaxGameLength = 100;

    static readonly Settings Default = new();

    public static Settings Clean(Settings s, List<string> problems)
    {
        return s with
        {
            Version = Settings.CurrentVersion,
            LeftStickDeadZone = Range(s.LeftStickDeadZone, 0, MaxDeadZone, Default.LeftStickDeadZone, "left stick dead zone", problems),
            RightStickDeadZone = Range(s.RightStickDeadZone, 0, MaxDeadZone, Default.RightStickDeadZone, "right stick dead zone", problems),
            LeftTriggerDeadZone = Range(s.LeftTriggerDeadZone, 0, MaxDeadZone, Default.LeftTriggerDeadZone, "left trigger dead zone", problems),
            RightTriggerDeadZone = Range(s.RightTriggerDeadZone, 0, MaxDeadZone, Default.RightTriggerDeadZone, "right trigger dead zone", problems),
            TriggerFullPress = Range(s.TriggerFullPress, MinFullPress, 100, Default.TriggerFullPress, "full trigger press", problems),
            RumbleStrength = Range(s.RumbleStrength, 0, 100, Default.RumbleStrength, "rumble strength", problems),
            BluetoothIdleMinutes = Range(s.BluetoothIdleMinutes, 0, MaxIdleMinutes, Default.BluetoothIdleMinutes, "Bluetooth idle time", problems),
            LightBar = CleanLightBar(s.LightBar, problems),
            Buttons = CleanButtons(s.Buttons, problems),
            WarnGames = CleanGames(s.WarnGames, problems),
        };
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
    static Dictionary<DualSenseButton, XboxButton> CleanButtons(Dictionary<DualSenseButton, XboxButton>? buttons, List<string> problems)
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
