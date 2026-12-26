using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WinSense.Service.Windows;

/// <summary>Switches a Bluetooth controller off by asking the PC's Bluetooth radio to end the connection.</summary>
static unsafe partial class BluetoothPower
{
    const uint DisconnectDevice = 0x41000C;

    public static bool TurnOff(SafeFileHandle pad)
    {
        ulong address = Address(pad);
        if (address == 0) return false;

        int parameters = sizeof(int);
        nint search = BluetoothFindFirstRadio(&parameters, out nint radio);
        if (search == 0) return false;
        try
        {
            bool done = false;
            do
            {
                using var handle = new SafeFileHandle(radio, ownsHandle: true);
                int returned = 0;
                done |= Native.DeviceIoControl(handle, DisconnectDevice, &address, sizeof(ulong), null, 0, (nint)(&returned), null);
            }
            while (!done && BluetoothFindNextRadio(search, out radio));
            return done;
        }
        finally { BluetoothFindRadioClose(search); }
    }

    /// <summary>0 if it isn't known. Never log this: it identifies the controller.</summary>
    public static ulong Address(SafeFileHandle pad)
    {
        char* text = stackalloc char[128];
        return Native.HidD_GetSerialNumberString(pad, text, 126 * sizeof(char)) && TryParseAddress(new string(text), out ulong address) ? address : 0;
    }

    /// <summary>The serial number of a Bluetooth controller is its address, as 12 hex digits with or without separators.</summary>
    internal static bool TryParseAddress(string serial, out ulong address)
    {
        string digits = serial.Replace(":", "").Replace("-", "").Trim();
        address = 0;
        return digits.Length == 12 && ulong.TryParse(digits, System.Globalization.NumberStyles.AllowHexSpecifier, null, out address) && address != 0;
    }

    [LibraryImport("BluetoothApis.dll", SetLastError = true)]
    private static partial nint BluetoothFindFirstRadio(int* parameters, out nint radio);
    [LibraryImport("BluetoothApis.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BluetoothFindNextRadio(nint search, out nint radio);
    [LibraryImport("BluetoothApis.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BluetoothFindRadioClose(nint search);
}
