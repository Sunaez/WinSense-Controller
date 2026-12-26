using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WinSense.Core.Input;
using WinSense.Service.Windows;

namespace WinSense.Service.Controllers;

/// <summary>Finds and opens the DualSense, DualSense Edge and DualShock 4.</summary>
sealed class HidPadSource : IPadSource
{
    const int UsbInputLength = 64;
    readonly Guid hid;

    public HidPadSource() => Native.HidD_GetHidGuid(out hid);

    public Guid InterfaceGuid => hid;

    public List<string> FindPads() => Native.FindDevices(hid).FindAll(p => Identify(p) is not null);

    /// <summary>Null for anything that isn't a supported controller.</summary>
    internal static PadModel? Identify(string path)
    {
        bool Has(string id) => path.Contains(id, StringComparison.OrdinalIgnoreCase);
        int vendor = path.IndexOf("054c", StringComparison.OrdinalIgnoreCase);
        if (vendor < 0) return null;
        // Both kinds of path have it: "vid_054c&pid_0ce6" for USB and "vid&0002054c_pid&0ce6" for Bluetooth.
        int product = path.IndexOf("pid", vendor, StringComparison.OrdinalIgnoreCase) + 4;
        switch (product >= 4 && product + 4 <= path.Length ? path.Substring(product, 4).ToLowerInvariant() : "")
        {
            case "0ce6": return PadModel.DualSense;
            case "0df2": return PadModel.DualSenseEdge;
            case "05c4" or "09cc": return PadModel.DualShock4;
        }
        return Has("0ce6") ? PadModel.DualSense : Has("0df2") ? PadModel.DualSenseEdge : null; // as loose as the prototype
    }

    /// <summary>
    /// Programs such as DS4Windows can create DualShock 4 controllers that don't exist. Those belong to that program, so
    /// leave them alone. They hang directly off a made-up device, while real ones lead to a USB hub or a Bluetooth radio.
    /// </summary>
    internal static bool IsVirtual(IEnumerable<string> parents)
    {
        string? above = parents.FirstOrDefault(p => !p.StartsWith(@"HID\", StringComparison.OrdinalIgnoreCase) && !p.StartsWith(@"USB\VID_", StringComparison.OrdinalIgnoreCase));
        return above?.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase) ?? false;
    }

    /// <summary>The controller as a whole. Its gamepad part is one of several below it.</summary>
    internal static string? FindUsbDevice(IEnumerable<string> parents) =>
        parents.TakeWhile(p => !p.StartsWith(@"USB\ROOT", StringComparison.OrdinalIgnoreCase))
            .LastOrDefault(p => p.StartsWith(@"USB\VID_054C&PID_", StringComparison.OrdinalIgnoreCase));

    static SafeFileHandle Open(string path, uint access, uint share, out int error)
    {
        SafeFileHandle handle = Native.CreateFile(path, access, share, 0, Native.OpenExisting, Native.FlagOverlapped, 0);
        error = handle.IsInvalid ? Marshal.GetLastPInvokeError() : 0;
        return handle;
    }

    public OpenPad? Open(string path, bool share)
    {
        PadModel model = Identify(path) ?? PadModel.DualSense;
        List<string> parents = Native.FindParents(path);
        if (model == PadModel.DualShock4 && IsVirtual(parents)) return null;

        // Sole access stops games seeing the real one as a second controller.
        // If that is refused, share it, and as a last resort only read it (no rumble).
        const uint both = Native.GenericRead | Native.GenericWrite;
        bool shared = share, readOnly = false;
        string note = share ? " It is shared with other programs, as set." : "";
        SafeFileHandle pad = Open(path, both, share ? Native.ShareReadWrite : Native.ShareNone, out int first);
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
                    throw new PadBlockedException($"Windows would not open the {model.Name()}, errors {first}, {second} and {third}.",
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
            // Reading the calibration report switches Bluetooth from basic to full reports.
            void AskForFullReports()
            {
                ReadFeature(pad, caps, 0x05);
                if (model == PadModel.DualShock4) ReadFeature(pad, caps, 0x02); // some only react to this one
            }
            if (bluetooth) ReadFeature(pad, caps, 0x05);
            return new OpenPad(pad, bluetooth, caps.InputLength, caps.OutputLength)
            {
                Model = model,
                Address = bluetooth ? BluetoothPower.Address(pad) : UsbAddress(ReadFeature(pad, caps, model == PadModel.DualShock4 ? (byte)0x12 : (byte)0x09)),
                UsbDevice = bluetooth ? null : FindUsbDevice(parents),
                AskForFullReports = bluetooth ? AskForFullReports : null,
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

    static unsafe byte[] ReadFeature(SafeFileHandle pad, in Native.HidCaps caps, byte report)
    {
        byte[] feature = GC.AllocateArray<byte>(Math.Max(64, (int)caps.FeatureLength), pinned: true);
        feature[0] = report;
        fixed (byte* f = feature) return Native.HidD_GetFeature(pad, f, feature.Length) ? feature : [];
    }

    /// <summary>The pairing report has the Bluetooth address after the report ID, last byte first.</summary>
    internal static ulong UsbAddress(ReadOnlySpan<byte> pairing)
    {
        ulong address = 0;
        for (int i = 6; i >= 1 && pairing.Length > 6; i--) address = address << 8 | pairing[i];
        return address;
    }

    static OpenPad? Close(SafeFileHandle pad)
    {
        pad.Dispose();
        return null;
    }
}
