using Microsoft.Win32;

namespace WinSense.Service;

/// <summary>
/// Remembers "off until restart". It lives in a registry key that Windows itself forgets when it restarts, so it also
/// survives the service being restarted in between, for example in the middle of a game.
/// </summary>
sealed class RestartFlag(string keyPath = @"SOFTWARE\WinSenseController")
{
    const string Volatile = "UntilRestart";

    public bool IsSet
    {
        get
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey($@"{keyPath}\{Volatile}");
            return key is not null;
        }
        set
        {
            using RegistryKey parent = Registry.LocalMachine.CreateSubKey(keyPath, writable: true);
            if (value) parent.CreateSubKey(Volatile, writable: true, RegistryOptions.Volatile).Dispose();
            else parent.DeleteSubKey(Volatile, throwOnMissingSubKey: false);
        }
    }
}
