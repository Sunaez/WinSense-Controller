using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using WinSense.Core;
using WinSense.Core.Ipc;
using WinSense.Core.Logging;

namespace WinSense.App;

/// <summary>Collects what the exported report needs about this PC.</summary>
static class PcFacts
{
    public static string Report(StatusReport? status, string sentence, List<LogEntry> log)
    {
        string[] running = [.. Process.GetProcesses().Select(p => { using (p) return p.ProcessName; })];
        return ReportText.Build(new ReportFacts
        {
            Now = DateTime.Now,
            AppVersion = typeof(PcFacts).Assembly.GetName().Version?.ToString(3) ?? "unknown",
            WindowsVersion = Windows(),
            DriverVersion = Driver(),
            Sentence = sentence,
            Status = status,
            HidHideInstalled = ServiceExists("HidHide"),
            Programs = [.. KnownPrograms.Find(running, blockersOnly: false)],
            Log = log,
            Private = [Environment.UserName, Environment.MachineName],
        });
    }

    static string Windows()
    {
        using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        Version v = Environment.OSVersion.Version;
        return $"Windows {(v.Build >= 22000 ? "11" : v.Major)} {key?.GetValue("DisplayVersion")} (build {v.Build}.{key?.GetValue("UBR")})";
    }

    static string Driver()
    {
        if (!ServiceExists("ViGEmBus")) return "not installed";
        string file = Path.Combine(Environment.SystemDirectory, "drivers", "ViGEmBus.sys");
        return File.Exists(file) ? FileVersionInfo.GetVersionInfo(file).FileVersion ?? "installed" : "installed, version unknown";
    }

    static bool ServiceExists(string name)
    {
        using RegistryKey? key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{name}");
        return key is not null;
    }
}
