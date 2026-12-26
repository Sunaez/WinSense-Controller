using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using WinSense.Core.Ipc;
using WinSense.Core.Logging;

namespace WinSense.Core;

public sealed record ReportFacts
{
    public DateTime Now { get; init; }
    public string AppVersion { get; init; } = "";
    public string WindowsVersion { get; init; } = "";
    public string DriverVersion { get; init; } = "";
    public string Sentence { get; init; } = "";
    /// <summary>Null when the service isn't running.</summary>
    public StatusReport? Status { get; init; }
    public bool HidHideInstalled { get; init; }
    public string[] Programs { get; init; } = [];
    public IReadOnlyList<LogEntry> Log { get; init; } = [];
    /// <summary>Names to blank out wherever they appear, such as the user's.</summary>
    public string[] Private { get; init; } = [];
}

/// <summary>The text of an exported report. Nothing that identifies the user or the controller goes in.</summary>
public static partial class ReportText
{
    const int MaxLines = 2000;

    public static string Build(ReportFacts f)
    {
        var text = new StringBuilder();
        void Add(string name, string value) => text.AppendLine($"{name + ":",-22}{value}");

        text.AppendLine("WinSenseController report").AppendLine();
        Add("Created", f.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        Add("App", f.AppVersion);
        Add("Service", f.Status?.Version ?? "not running");
        Add("Windows", f.WindowsVersion);
        Add("ViGEmBus driver", f.DriverVersion);
        Add("Status", f.Sentence);
        Add("Starts with Windows", f.Status is null ? "unknown" : f.Status.StartsWithWindows ? "yes" : "no");
        Add("HidHide", f.HidHideInstalled ? "installed" : "not installed");
        Add("Controller programs", f.Programs.Length == 0 ? "none running" : string.Join(", ", f.Programs));
        foreach (ControllerStatus c in f.Status?.Controllers ?? [])
            Add($"Controller {c.Id}", $"{(c.IsEdge ? "DualSense Edge" : "DualSense")}, {c.Connection}, battery {c.Battery} {c.BatteryPercent}%, " +
                $"rumble {(c.RumbleAvailable ? "available" : "not available")}{(c.Shared ? ", shared with another program" : "")}, connected for {c.ConnectedSeconds} s");

        text.AppendLine().AppendLine("Log, newest first").AppendLine();
        foreach (LogEntry e in f.Log.Reverse().Take(MaxLines)) text.AppendLine(e.Format());
        return Clean(text.ToString(), f.Private);
    }

    // The service never logs these. This is a second line of defence, for example against text in a Windows error.
    static string Clean(string text, string[] names)
    {
        text = UserFolder().Replace(text, "$1(user)");
        text = Address().Replace(text, "(address)");
        foreach (string name in names.Where(n => n.Length > 2))
            text = Regex.Replace(text, $@"(?<!\w){Regex.Escape(name)}(?!\w)", "(name)", RegexOptions.IgnoreCase);
        return text;
    }

    [GeneratedRegex(@"(\\Users\\)[^\\\r\n""]+", RegexOptions.IgnoreCase)]
    private static partial Regex UserFolder();

    [GeneratedRegex(@"\b(?:[0-9a-f]{2}[:-]){5}[0-9a-f]{2}\b|\b[0-9a-f]{12}\b", RegexOptions.IgnoreCase)]
    private static partial Regex Address();
}
