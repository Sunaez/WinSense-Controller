using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WinSense.Service.Windows;

/// <summary>The Windows calls the prototype uses, with the same constants and layouts.</summary>
static unsafe partial class Native
{
    public const uint GenericRead = 0x80000000, GenericWrite = 0x40000000;
    public const uint ShareNone = 0, ShareReadWrite = 3;
    public const uint OpenExisting = 3, FlagOverlapped = 0x40000000;
    public const int ErrorAccessDenied = 5, ErrorSharingViolation = 32, ErrorIoPending = 997, ErrorTimeout = 1460;

    [StructLayout(LayoutKind.Sequential)]
    struct InterfaceData
    {
        public int Size;
        public Guid ClassGuid;
        public int Flags;
        public nint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct HidCaps
    {
        public ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength;
        fixed ushort rest[27];
    }

    // CM_NOTIFY_FILTER is 416 bytes: a 16-byte header, then a union sized for a 200-character device ID.
    [StructLayout(LayoutKind.Sequential, Size = 416)]
    public struct NotifyFilter
    {
        public int Size, Flags, FilterType, Reserved;
        public Guid ClassGuid;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    public delegate int NotifyCallback(nint notification, nint context, int action, nint data, int dataSize);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ReadFile(SafeFileHandle handle, void* buffer, int length, nint read, NativeOverlapped* overlapped);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool WriteFile(SafeFileHandle handle, void* buffer, int length, nint written, NativeOverlapped* overlapped);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeviceIoControl(SafeFileHandle handle, uint code, void* input, int inputLength, void* output, int outputLength, nint returned, NativeOverlapped* overlapped);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetOverlappedResult(SafeFileHandle handle, NativeOverlapped* overlapped, out int transferred, [MarshalAs(UnmanagedType.Bool)] bool wait);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CancelIoEx(SafeFileHandle handle, NativeOverlapped* overlapped);

    [LibraryImport("hid.dll")]
    public static partial void HidD_GetHidGuid(out Guid guid);
    [LibraryImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool HidD_GetPreparsedData(SafeFileHandle handle, out nint data);
    [LibraryImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool HidD_FreePreparsedData(nint data);
    [LibraryImport("hid.dll")]
    public static partial int HidP_GetCaps(nint data, out HidCaps caps);
    [LibraryImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool HidD_GetFeature(SafeFileHandle handle, byte* buffer, int length);

    [LibraryImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool HidD_GetSerialNumberString(SafeFileHandle handle, char* buffer, int bytes);

    [LibraryImport("cfgmgr32.dll")]
    public static partial int CM_Register_Notification(ref NotifyFilter filter, nint context, nint callback, out nint notification);
    [LibraryImport("cfgmgr32.dll")]
    public static partial int CM_Unregister_Notification(nint notification);

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int CM_Locate_DevNode(out uint node, string device, int flags);
    [LibraryImport("cfgmgr32.dll")]
    private static partial int CM_Get_Parent(out uint parent, uint node, int flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_IDW")]
    private static partial int CM_Get_Device_ID(uint node, char* buffer, int length, int flags);

    /// <summary>What a device is plugged into, nearest first, as Windows device IDs. Empty if Windows won't say.</summary>
    public static List<string> FindParents(string devicePath)
    {
        const int longestId = 200;
        var found = new List<string>();
        // \\?\hid#vid_...#instance#{interface} is the device HID\VID_...\instance.
        int end = devicePath.LastIndexOf('#');
        if (end < 4 || CM_Locate_DevNode(out uint node, devicePath[4..end].Replace('#', '\\'), 0) != 0) return found;
        char* text = stackalloc char[longestId + 1];
        while (found.Count < 8 && CM_Get_Parent(out node, node, 0) == 0 && CM_Get_Device_ID(node, text, longestId + 1, 0) == 0)
            found.Add(new string(text));
        return found;
    }

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", SetLastError = true)]
    private static partial nint SetupDiGetClassDevs(ref Guid guid, nint enumerator, nint parent, int flags);
    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiEnumDeviceInterfaces(nint set, nint info, ref Guid guid, int index, ref InterfaceData data);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiGetDeviceInterfaceDetail(nint set, ref InterfaceData data, void* detail, int size, out int required, nint info);
    [LibraryImport("setupapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiDestroyDeviceInfoList(nint set);

    /// <summary>Paths of every device currently present that exposes the given interface.</summary>
    public static List<string> FindDevices(Guid guid)
    {
        const int present = 0x02, deviceInterface = 0x10;
        var found = new List<string>();
        nint set = SetupDiGetClassDevs(ref guid, 0, 0, present | deviceInterface);
        if (set == -1) return found;
        try
        {
            for (int i = 0; ; i++)
            {
                var data = new InterfaceData { Size = sizeof(InterfaceData) };
                if (!SetupDiEnumDeviceInterfaces(set, 0, ref guid, i, ref data)) break;
                SetupDiGetDeviceInterfaceDetail(set, ref data, null, 0, out int needed, 0);
                if (needed <= 0) continue;
                byte* detail = (byte*)NativeMemory.AllocZeroed((nuint)needed + 2);
                try
                {
                    *(int*)detail = 8; // cbSize of the detail header on 64-bit
                    if (SetupDiGetDeviceInterfaceDetail(set, ref data, detail, needed, out _, 0))
                        found.Add(new string((char*)(detail + 4)));
                }
                finally { NativeMemory.Free(detail); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return found;
    }
}
