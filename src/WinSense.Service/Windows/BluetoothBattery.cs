using System.Runtime.InteropServices;
using WinSense.Service.Controllers;

namespace WinSense.Service.Windows;

/// <summary>
/// Sets the battery level that Windows keeps for a device. Windows fills this in for Bluetooth devices that report their
/// battery in a standard way, which PlayStation controllers don't, and battery apps read it from here.
/// </summary>
static unsafe partial class BluetoothBattery
{
    const int TypeEmpty = 0, TypeByte = 3;

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey
    {
        public Guid Set;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct DeviceInfo
    {
        public int Size;
        public Guid Class;
        public uint Instance;
        public nint Reserved;
    }

    static PropertyKey Level = new() { Set = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), Id = 2 };

    /// <param name="percent">Null removes the level again.</param>
    /// <returns>False if Windows knows neither device or refused the change.</returns>
    public static bool Write(BatteryPlace place, int? percent)
    {
        bool done = place.Address != 0 && Write("BTHENUM", Paired(place.Address), percent);
        if (place.UsbDevice is { } usb) done |= Write("USB", usb, percent);
        return done;
    }

    // Followed by one more part that is different on every PC.
    static string Paired(ulong address) => $@"BTHENUM\DEV_{address:X12}\";

    static bool Write(string kind, string device, int? percent) => WithDevice(kind, device, (nint set, ref DeviceInfo info) =>
    {
        byte value = (byte)Math.Clamp(percent ?? 0, 0, 100);
        return percent is null
            ? SetupDiSetDeviceProperty(set, ref info, ref Level, TypeEmpty, null, 0, 0)
            : SetupDiSetDeviceProperty(set, ref info, ref Level, TypeByte, &value, 1, 0);
    });

    internal static int? Read(ulong address) => Read("BTHENUM", Paired(address));

    internal static int? Read(string kind, string device)
    {
        int? level = null;
        WithDevice(kind, device, (nint set, ref DeviceInfo info) =>
        {
            byte value;
            if (!SetupDiGetDeviceProperty(set, ref info, ref Level, out int type, &value, 1, out _, 0) || type != TypeByte) return false;
            level = value;
            return true;
        });
        return level;
    }

    delegate bool Use(nint set, ref DeviceInfo info);

    /// <summary>Finds the entry Windows has for the device as a whole, rather than for one of its functions.</summary>
    static bool WithDevice(string kind, string wanted, Use use)
    {
        const int allClasses = 0x04, longestId = 200;
        nint set = SetupDiGetClassDevs(0, kind, 0, allClasses);
        if (set == -1) return false;
        try
        {
            bool done = false;
            char* id = stackalloc char[longestId + 1];
            var info = new DeviceInfo { Size = sizeof(DeviceInfo) };
            for (int i = 0; SetupDiEnumDeviceInfo(set, i, ref info); i++)
                if (SetupDiGetDeviceInstanceId(set, ref info, id, longestId + 1, 0) && new string(id).StartsWith(wanted, StringComparison.OrdinalIgnoreCase))
                    done |= use(set, ref info);
            return done;
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint SetupDiGetClassDevs(nint classGuid, string enumerator, nint parent, int flags);
    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiEnumDeviceInfo(nint set, int index, ref DeviceInfo info);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInstanceIdW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiGetDeviceInstanceId(nint set, ref DeviceInfo info, char* id, int length, nint required);
    [LibraryImport("setupapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiDestroyDeviceInfoList(nint set);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiSetDevicePropertyW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiSetDeviceProperty(nint set, ref DeviceInfo info, ref PropertyKey key, int type, byte* value, int size, int flags);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDevicePropertyW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiGetDeviceProperty(nint set, ref DeviceInfo info, ref PropertyKey key, out int type, byte* value, int size, out int required, int flags);
}
