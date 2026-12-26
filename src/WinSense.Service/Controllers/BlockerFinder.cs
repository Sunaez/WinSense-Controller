using System.Diagnostics;
using Microsoft.Win32;
using WinSense.Core;

namespace WinSense.Service.Controllers;

/// <summary>Works out which program is probably stopping us from opening the controller.</summary>
static class BlockerFinder
{
    public static bool HidHideInstalled
    {
        get
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\HidHide");
            return key is not null;
        }
    }

    public static string? Find(bool accessDenied)
    {
        // HidHide answers "access denied" to programs that aren't on its list.
        if (accessDenied && HidHideInstalled) return "HidHide";
        return KnownPrograms.Find(RunningPrograms(), blockersOnly: true).FirstOrDefault();
    }

    static List<string> RunningPrograms()
    {
        var names = new List<string>();
        foreach (Process p in Process.GetProcesses())
            using (p) names.Add(p.ProcessName);
        return names;
    }
}
