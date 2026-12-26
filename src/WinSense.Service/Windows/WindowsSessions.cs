using System.Runtime.InteropServices;

namespace WinSense.Service.Windows;

/// <summary>Finds out whether the person at the PC is looking at the sign-in or lock screen.</summary>
static unsafe partial class WindowsSessions
{
    const uint NoSession = 0xFFFFFFFF;
    const int SessionInfoEx = 25;
    // Offsets into WTSINFOEXW.
    const int FlagsAt = 16, UserNameAt = 86, InfoSize = 232;
    const int FlagUnlocked = 1;

    /// <summary>The session shown on the PC's own screen.</summary>
    public static uint Console => WTSGetActiveConsoleSessionId();

    /// <summary>True at the sign-in and lock screens, and also if Windows won't say.</summary>
    public static bool IsLocked()
    {
        uint session = Console;
        return session == NoSession || !Query(session, out bool signedIn, out bool unlocked) || !signedIn || !unlocked;
    }

    /// <summary>True if anyone is signed in, even if locked or switched away. Also true if Windows won't say.</summary>
    public static bool AnyoneSignedIn()
    {
        if (!WTSEnumerateSessions(0, 0, 1, out nint list, out int count)) return true;
        try
        {
            var sessions = (SessionInfo*)list;
            for (int i = 0; i < count; i++)
                if (!Query(sessions[i].Id, out bool signedIn, out _) || signedIn) return true;
            return false;
        }
        finally { WTSFreeMemory(list); }
    }

    static bool Query(uint session, out bool signedIn, out bool unlocked)
    {
        signedIn = unlocked = false;
        if (!WTSQuerySessionInformation(0, session, SessionInfoEx, out nint info, out int bytes)) return false;
        try
        {
            if (bytes < InfoSize || *(int*)info != 1) return false;
            unlocked = *(int*)(info + FlagsAt) == FlagUnlocked;
            signedIn = *(char*)(info + UserNameAt) != 0;
            return true;
        }
        finally { WTSFreeMemory(info); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SessionInfo
    {
        public uint Id;
        public nint StationName;
        public int State;
    }

    [LibraryImport("kernel32.dll")]
    private static partial uint WTSGetActiveConsoleSessionId();
    [LibraryImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSQuerySessionInformation(nint server, uint session, int infoClass, out nint buffer, out int bytes);
    [LibraryImport("wtsapi32.dll", EntryPoint = "WTSEnumerateSessionsW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSEnumerateSessions(nint server, int reserved, int version, out nint sessions, out int count);
    [LibraryImport("wtsapi32.dll")]
    private static partial void WTSFreeMemory(nint memory);
}
