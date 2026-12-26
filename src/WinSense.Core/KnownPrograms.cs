namespace WinSense.Core;

/// <summary>Programs that also handle controllers, recognised by process name.</summary>
public static class KnownPrograms
{
    // Most likely to block first. Steam shares the controller, so it is only listed in reports.
    static readonly (string Process, bool Prefix, string Name, bool CanBlock)[] All =
    [
        ("DualSenseXbox", false, "the earlier DualSense Xbox service", true),
        ("DS4Windows", false, "DS4Windows", true),
        ("DSX", true, "DSX", true),
        ("reWASD", true, "reWASD", true),
        ("InputMapper", true, "InputMapper", true),
        ("steam", false, "Steam", false),
    ];

    /// <param name="processNames">Names without ".exe", as Windows lists them.</param>
    public static IEnumerable<string> Find(IEnumerable<string> processNames, bool blockersOnly)
    {
        var running = processNames.ToList();
        return from known in All
               where known.CanBlock || !blockersOnly
               where running.Any(p => known.Prefix
                   ? p.StartsWith(known.Process, StringComparison.OrdinalIgnoreCase)
                   : p.Equals(known.Process, StringComparison.OrdinalIgnoreCase))
               select known.Name;
    }
}
