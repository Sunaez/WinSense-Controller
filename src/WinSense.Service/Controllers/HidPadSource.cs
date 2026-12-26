using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WinSense.Service.Windows;

namespace WinSense.Service.Controllers;

/// <summary>Finds and opens the DualSense and DualSense Edge.</summary>
sealed class HidPadSource : IPadSource
{
    const int UsbInputLength = 64;
    readonly Guid hid;

    public HidPadSource() => Native.HidD_GetHidGuid(out hid);

    public Guid InterfaceGuid => hid;

    public List<string> FindPads() => Native.FindDevices(hid).FindAll(IsDualSense);

    static bool IsDualSense(string path) =>
        path.Contains("054c", StringComparison.OrdinalIgnoreCase)
        && (path.Contains("0ce6", StringComparison.OrdinalIgnoreCase) || IsEdge(path));

    static bool IsEdge(string path) => path.Contains("0df2", StringComparison.OrdinalIgnoreCase);

    static SafeFileHandle Open(string path, uint access, uint share, out int error)
    {
        SafeFileHandle handle = Native.CreateFile(path, access, share, 0, Native.OpenExisting, Native.FlagOverlapped, 0);
        error = handle.IsInvalid ? Marshal.GetLastPInvokeError() : 0;
        return handle;
    }

    public unsafe OpenPad? Open(string path)
    {
        // Sole access stops games seeing the DualSense as a second controller.
        // If that is refused, share it, and as a last resort only read it (no rumble).
        const uint both = Native.GenericRead | Native.GenericWrite;
        bool shared = false, readOnly = false;
        string note = "";
        SafeFileHandle pad = Open(path, both, Native.ShareNone, out int first);
        if (pad.IsInvalid)
        {
            shared = true;
            pad = Open(path, both, Native.ShareReadWrite, out int second);
            note = $" It is shared with another program, so games may see two controllers (sole access gave error {first}).";
            if (pad.IsInvalid)
            {
                readOnly = true;
                pad = Open(path, Native.GenericRead, Native.ShareReadWrite, out int third);
                note = $" It could only be opened for reading, so there is no rumble (errors {first} and {second}).";
                if (pad.IsInvalid)
                    throw new PadBlockedException($"Windows would not open the DualSense, errors {first}, {second} and {third}.",
                        accessDenied: third == Native.ErrorAccessDenied);
            }
        }

        try
        {
            if (!Native.HidD_GetPreparsedData(pad, out nint parsed)) return Close(pad);
            Native.HidP_GetCaps(parsed, out Native.HidCaps caps);
            Native.HidD_FreePreparsedData(parsed);
            if (caps.UsagePage != 1 || caps.Usage != 5) return Close(pad); // not the gamepad part

            bool bluetooth = caps.InputLength != UsbInputLength;
            if (bluetooth)
            {
                // Reading the calibration report switches Bluetooth from basic to full reports.
                byte[] feature = new byte[Math.Max(64, (int)caps.FeatureLength)];
                feature[0] = 0x05;
                fixed (byte* f = feature) Native.HidD_GetFeature(pad, f, feature.Length);
            }
            return new OpenPad(pad, bluetooth, caps.InputLength, caps.OutputLength)
            {
                IsEdge = IsEdge(path),
                Shared = shared,
                ReadOnly = readOnly,
                Note = note,
            };
        }
        catch
        {
            pad.Dispose();
            throw;
        }
    }

    static OpenPad? Close(SafeFileHandle pad)
    {
        pad.Dispose();
        return null;
    }
}
