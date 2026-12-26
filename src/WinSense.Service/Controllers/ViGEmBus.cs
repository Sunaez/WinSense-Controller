using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WinSense.Core.Output;
using WinSense.Service.Windows;

namespace WinSense.Service.Controllers;

/// <summary>
/// Virtual Xbox 360 controllers, talking directly to the ViGEmBus driver.
/// Interface constants come from ViGEmClient (MIT, Nefarius Software Solutions e.U. and Contributors).
/// </summary>
sealed class ViGEmBus : IVirtualBus
{
    public static readonly Guid Interface = new("96E42B22-F5E9-42F8-B043-ED0F932F014F");

    public bool IsInstalled => Native.FindDevices(Interface).Count > 0;

    public IVirtualController PlugIn()
    {
        List<string> paths = Native.FindDevices(Interface);
        if (paths.Count == 0) throw new DriverMissingException();
        SafeFileHandle bus = Native.CreateFile(paths[0], Native.GenericRead | Native.GenericWrite, Native.ShareReadWrite, 0,
            Native.OpenExisting, Native.FlagOverlapped, 0);
        int error = Marshal.GetLastPInvokeError();
        if (bus.IsInvalid) throw new Win32Exception(error, $"Could not open the ViGEmBus driver, error {error}.");
        return new ViGEmController(bus);
    }
}

sealed class ViGEmController : IVirtualController
{
    const uint PlugInCode = 0x2AA004, UnplugCode = 0x2AA008, CheckVersionCode = 0x2AA00C, WaitReadyCode = 0x2AA010;
    const uint NotifyCode = 0x2AE804, SubmitCode = 0x2AA808;
    const int LastSerial = 16;

    readonly SafeFileHandle bus;
    readonly IoSlot control, rumble;
    readonly int serial;
    bool disposed;

    public WaitHandle RumbleChanged => rumble.Done;
    public bool RumbleAvailable { get; private set; }

    public ViGEmController(SafeFileHandle bus)
    {
        this.bus = bus;
        control = new IoSlot(bus, 64);
        rumble = new IoSlot(bus, 64);
        try
        {
            if (!Call(CheckVersionCode, Packets.Simple(control.Buffer, 1)))
                throw new InvalidOperationException($"ViGEmBus rejected the version check, error {control.Error}.");

            // Another program may already own a slot number, so take the first free one.
            for (int s = 1; s <= LastSerial && serial == 0; s++)
                if (Call(PlugInCode, Packets.PlugIn(control.Buffer, s))) serial = s;
            if (serial == 0) throw new InvalidOperationException($"Could not plug in the virtual controller, error {control.Error}.");

            Call(WaitReadyCode, Packets.Simple(control.Buffer, serial)); // older drivers do not support this; harmless
            RumbleAvailable = RequestRumble();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    bool Call(uint code, int length)
    {
        if (!control.Control(code, length, wantsOutput: false)) return false;
        int result = control.Finish(3000);
        if (result == IoSlot.StillPending) control.Cancel();
        return result >= 0;
    }

    public bool Submit(in XboxState state) => Call(SubmitCode, Packets.Submit(control.Buffer, serial, state));

    // The driver answers this only when a game changes the rumble.
    bool RequestRumble() => rumble.Control(NotifyCode, Packets.Notify(rumble.Buffer, serial), wantsOutput: true);

    public bool TryReadRumble(out byte big, out byte small)
    {
        big = small = 0;
        if (rumble.FinishSignalled() < 0)
        {
            RumbleAvailable = false;
            return false;
        }
        (big, small) = Packets.ReadNotify(rumble.Buffer);
        RumbleAvailable = RequestRumble();
        return true;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        rumble.Dispose();
        if (serial != 0) Call(UnplugCode, Packets.Simple(control.Buffer, serial));
        control.Dispose();
        bus.Dispose();
    }

    /// <summary>The driver's messages. Each starts with its own size and the controller's serial number.</summary>
    internal static class Packets
    {
        static int Header(Span<byte> p, int size, int second)
        {
            p[..size].Clear();
            BinaryPrimitives.WriteInt32LittleEndian(p, size);
            BinaryPrimitives.WriteInt32LittleEndian(p[4..], second);
            return size;
        }

        public static int Simple(Span<byte> p, int second) => Header(p, 8, second);

        public static int PlugIn(Span<byte> p, int serial)
        {
            int size = Header(p, 16, serial);  // bytes 8-11: target type 0 = Xbox 360
            BinaryPrimitives.WriteUInt16LittleEndian(p[12..], 0x045E); // Microsoft
            BinaryPrimitives.WriteUInt16LittleEndian(p[14..], 0x028E); // Xbox 360 controller
            return size;
        }

        public static int Submit(Span<byte> p, int serial, in XboxState s)
        {
            int size = Header(p, 20, serial);
            BinaryPrimitives.WriteUInt16LittleEndian(p[8..], s.Buttons);
            p[10] = s.LeftTrigger;
            p[11] = s.RightTrigger;
            BinaryPrimitives.WriteInt16LittleEndian(p[12..], s.LeftX);
            BinaryPrimitives.WriteInt16LittleEndian(p[14..], s.LeftY);
            BinaryPrimitives.WriteInt16LittleEndian(p[16..], s.RightX);
            BinaryPrimitives.WriteInt16LittleEndian(p[18..], s.RightY);
            return size;
        }

        public static int Notify(Span<byte> p, int serial) => Header(p, 12, serial);

        public static (byte Big, byte Small) ReadNotify(ReadOnlySpan<byte> p) => (p[8], p[9]);
    }
}
