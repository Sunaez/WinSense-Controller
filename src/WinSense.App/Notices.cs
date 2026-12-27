using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Ipc;

namespace WinSense.App;

sealed record Notice(string Title, string Text);

/// <summary>Decides when something is worth telling the user, once, from one status to the next.</summary>
sealed class Notices
{
    const int Low = 15, Recovered = 30, ProblemAfter = 2;

    readonly HashSet<int> connected = [], toldLow = [];
    HashSet<string> games = new(StringComparer.OrdinalIgnoreCase);
    bool started;
    int problemSeen;

    /// <param name="running">Names of running programs with ".exe". Only needed when there are games to warn about.</param>
    public List<Notice> Next(StatusReport? status, Settings settings, IEnumerable<string> running)
    {
        var result = new List<Notice>();
        ControllerStatus[] pads = status?.Controllers ?? [];

        foreach (ControllerStatus c in pads)
        {
            if (connected.Add(c.Id) && started && settings.NotifyConnected)
                result.Add(new("Controller connected", $"{StatusText.Name(c, pads.Length, settings)}, {StatusText.Connection(c)}, battery {StatusText.Battery(c)}"));
            bool draining = c.Battery == BatteryState.Discharging;
            if (draining && c.BatteryPercent <= Low)
            {
                if (toldLow.Add(c.Id) && settings.NotifyLowBattery) result.Add(new("Controller battery is low", $"{StatusText.Name(c, pads.Length, settings)} has about {c.BatteryPercent}% left."));
            }
            else if (!draining || c.BatteryPercent >= Recovered) toldLow.Remove(c.Id);
        }
        connected.RemoveWhere(id => pads.All(c => c.Id != id));
        toldLow.RemoveWhere(id => pads.All(c => c.Id != id));

        // Connecting can fail for a moment and then work, so only a problem that lasts counts.
        StatusText text = StatusText.For(status);
        problemSeen = text.Mark is Mark.Attention or Mark.Error ? problemSeen + 1 : 0;
        if (problemSeen == ProblemAfter && settings.NotifyProblem) result.Add(new(text.Sentence, text.Detail ?? "Open WinSenseController for help."));

        var now = new HashSet<string>(settings.WarnGames.Intersect(running, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        if (status is { State: not ServiceState.Off })
            foreach (string game in now.Except(games, StringComparer.OrdinalIgnoreCase))
                result.Add(new($"{game} may not allow this", "Close the game, turn WinSenseController off, then start the game again."));
        games = now;
        started = true;
        return result;
    }
}
