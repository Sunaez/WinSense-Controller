using System.Globalization;
using System.Text.RegularExpressions;

namespace WinSense.Core.Logging;

public enum LogLevel
{
    Info,
    Warning,
    Error,
}

/// <summary>One line of the log file, readable both by people and by the Logs page.</summary>
public sealed partial record LogEntry(DateTime Time, LogLevel Level, string Message, int Count = 1, DateTime LastTime = default)
{
    const string Full = "yyyy-MM-dd HH:mm:ss";

    /// <summary>When it last happened.</summary>
    public DateTime LastOrTime => Count > 1 ? LastTime : Time;

    public string Format()
    {
        string line = $"{Time.ToString(Full, CultureInfo.InvariantCulture)}  {Level,-7}  {Message}";
        return Count > 1 ? $"{line}  (x{Count}, last at {LastTime.ToString(Full, CultureInfo.InvariantCulture)})" : line;
    }

    public static bool TryParse(string line, out LogEntry entry)
    {
        entry = null!;
        Match m = Line().Match(line);
        if (!m.Success || !Date(m.Groups[1].Value, out DateTime time)) return false;

        LogLevel level = Enum.Parse<LogLevel>(m.Groups[2].Value);
        if (m.Groups[4].Success && int.TryParse(m.Groups[4].Value, out int count) && Date(m.Groups[5].Value, out DateTime last))
            entry = new LogEntry(time, level, m.Groups[3].Value, count, last);
        else
            entry = new LogEntry(time, level, m.Groups[3].Value);
        return true;
    }

    static bool Date(string text, out DateTime time) =>
        DateTime.TryParseExact(text, Full, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    [GeneratedRegex(@"^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)  (Info|Warning|Error) *  (.*?)(?:  \(x(\d+), last at (\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)\))?$")]
    private static partial Regex Line();
}
