using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace WinSense.App;

/// <summary>Runs the two actions that need an administrator, through our own service program and a UAC prompt.</summary>
static class Elevated
{
    /// <returns>Null when it worked or the user said no, otherwise what to tell them.</returns>
    public static async Task<string?> RunAsync(Fix fix)
    {
        const int cancelledByUser = 1223;
        string program = Path.Combine(AppContext.BaseDirectory, "WinSense.Service.exe");
        const string reinstall = "Run WinSenseController-Setup.exe again to repair it.";
        if (!File.Exists(program)) return "Part of WinSenseController is missing. " + reinstall;
        try
        {
            using Process? p = Process.Start(new ProcessStartInfo(program, fix == Fix.RepairDriver ? "--repair-driver" : "--start-service") { UseShellExecute = true, Verb = "runas" });
            if (p is null) return reinstall;
            await p.WaitForExitAsync();
            return p.ExitCode switch
            {
                0 => null,
                3 => "The driver is installed. Restart the PC to finish.",
                _ => (fix == Fix.RepairDriver ? "The driver couldn't be repaired. " : "The service couldn't be started. ") + reinstall,
            };
        }
        catch (Win32Exception e) when (e.NativeErrorCode == cancelledByUser) { return null; }
        catch (Win32Exception e) { return $"Windows didn't allow it: {e.Message}"; }
    }
}
