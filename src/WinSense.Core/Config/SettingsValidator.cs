using WinSense.Core.Input;
using WinSense.Core.Output;

namespace WinSense.Core.Config;

/// <summary>
/// Makes settings safe to use. Anything out of range goes back to its default and is listed in the problems.
/// The settings file is repaired this way; a message from the app is refused if there is any problem.
/// </summary>
public static class SettingsValidator
{
    public const int MaxDeadZone = 50, MinFullPress = 10, MaxIdleMinutes = 24 * 60, MaxGames = 50, MaxGameLength = 100, MaxNameLength = 30;

    public static Settings Clean(Settings s, List<string> problems)
    {
        Settings clean = (Settings)CleanPad(s, problems);
        return clean with
        {
            Version = Settings.CurrentVersion,
            Name = "", // a name belongs to one controller
            Controllers = CleanControllers(s, clean, problems),
            WarnGames = CleanGames(s.WarnGames, problems),
        };
    }

    // Stays what it is, so this also works for the controller settings inside Settings.
    static PadSettings CleanPad(PadSettings p, List<string> problems) => p with
    {
        Name = CleanName(p.Name, problems),
        LeftStickDeadZone = Range(p.LeftStickDeadZone, 0, MaxDeadZone, 0, "left stick dead zone", problems),
        RightStickDeadZone = Range(p.RightStickDeadZone, 0, MaxDeadZone, 0, "right stick dead zone", problems),
        LeftTriggerDeadZone = Range(p.LeftTriggerDeadZone, 0, MaxDeadZone, 0, "left trigger dead zone", problems),
        RightTriggerDeadZone = Range(p.RightTriggerDeadZone, 0, MaxDeadZone, 0, "right trigger dead zone", problems),
        TriggerFullPress = Range(p.TriggerFullPress, MinFullPress, 100, 100, "full trigger press", problems),
        RumbleStrength = Range(p.RumbleStrength, 0, 100, 100, "rumble strength", problems),
        BluetoothIdleMinutes = Range(p.BluetoothIdleMinutes, 0, MaxIdleMinutes, 0, "Bluetooth idle time", problems),
        LightBar = CleanLightBar(p.LightBar, problems),
        Buttons = CleanButtons(p.Buttons, problems),
    };

    static Dictionary<string, PadSettings> CleanControllers(Settings s, Settings shared, List<string> problems)
    {
        var result = new Dictionary<string, PadSettings>();
        if (s.Controllers is null)
        {
            problems.Add("The list of controllers was empty.");
            return result;
        }
        if (s.Controllers.Count > Settings.MaxControllers) problems.Add($"More than {Settings.MaxControllers} controllers had their own settings.");
        foreach (var (key, own) in s.Controllers.Take(Settings.MaxControllers))
        {
            if (own is null || !PadKey.IsValid(key))
            {
                problems.Add("The settings of one controller weren't valid.");
                continue;
            }
            // Version 1 only kept these five for each controller. The rest was the same for all of them.
            PadSettings all = s.Version > 1 ? own : shared.Plain() with
            {
                LeftStickDeadZone = own.LeftStickDeadZone, RightStickDeadZone = own.RightStickDeadZone,
                LeftTriggerDeadZone = own.LeftTriggerDeadZone, RightTriggerDeadZone = own.RightTriggerDeadZone, TriggerFullPress = own.TriggerFullPress,
            };
            result[key] = CleanPad(all, problems);
        }
        return result;
    }

    static int Range(int value, int min, int max, int fallback, string name, List<string> problems)
    {
        if (value >= min && value <= max) return value;
        problems.Add($"The {name} was outside {min} to {max}.");
        return fallback;
    }

    static string CleanName(string? name, List<string> problems)
    {
        string clean = name?.Trim() ?? "";
        if (clean.Length <= MaxNameLength && !clean.Any(char.IsControl)) return clean;
        problems.Add($"The name of a controller was longer than {MaxNameLength} characters or had something in it that can't be shown.");
        return "";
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
        var result = PadSettings.StandardButtons();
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
