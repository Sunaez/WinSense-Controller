using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.ServiceProcess;
using Microsoft.Win32;

namespace WinSense.Service;

/// <summary>Runs as administrator, started by the app. Takes no input, so there is nothing for another program to misuse.</summary>
static partial class Repair
{
    const int Done = 0, Failed = 1, NeedsRestart = 3, RestartRequired = 3010;
    const uint NoChange = uint.MaxValue, Automatic = 2;
    const string DriverHash = "89220A7865076B342892F98865F3499FB7C4CFD673159E89D352C360FD014C6A";

    public static int StartService()
    {
        try
        {
            using var service = new ServiceController(WinSenseService.Name);
            if (!ChangeServiceConfig(service.ServiceHandle, NoChange, Automatic, NoChange, 0, 0, 0, 0, 0, 0, 0)) return Failed;
            if (service.Status == ServiceControllerStatus.Stopped) service.Start();
            service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
            return Done;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ServiceProcess.TimeoutException or System.ComponentModel.Win32Exception) { return Failed; }
    }

    /// <summary>Runs the official driver installer that our own installer left next to the program folder.</summary>
    public static int InstallDriver()
    {
        string file = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "driver", "ViGEmBus.exe"));
        try
        {
            // Kept open so that it can't be swapped between the check and the start.
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (Convert.ToHexString(SHA256.HashData(stream)) != DriverHash) return Failed;
            int code = Run(file, "/exenoui /qn /norestart");
            if (code == RestartRequired) return NeedsRestart;
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\ViGEmBus");
            return code == 0 && key is not null ? Done : Failed;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return Failed; }
    }

    static int Run(string file, string arguments)
    {
        using var p = Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = false, CreateNoWindow = true })!;
        p.WaitForExit();
        return p.ExitCode;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "ChangeServiceConfigW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChangeServiceConfig(SafeHandle service, uint type, uint start, uint errorControl,
        nint path, nint group, nint tag, nint dependencies, nint account, nint password, nint display);
}
