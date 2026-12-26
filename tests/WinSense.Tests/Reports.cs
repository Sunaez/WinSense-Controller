using WinSense.Core.Input;

namespace WinSense.Tests;

/// <summary>Builds input reports for tests. The three kinds put the same data in different places.</summary>
public enum Kind { Usb, Bluetooth, BluetoothBasic }

static class Reports
{
    public static bool IsBluetooth(Kind kind) => kind != Kind.Usb;

    /// <param name="a">D-pad and face buttons. 8 means the D-pad is released.</param>
    public static byte[] Make(Kind kind, byte lx = 128, byte ly = 128, byte rx = 128, byte ry = 128, byte l2 = 0, byte r2 = 0,
        byte a = 8, byte b = 0, byte c = 0, byte battery = 0)
    {
        byte[] r = new byte[kind == Kind.Usb ? 64 : 78];
        (int sticks, int triggers, int buttons) = kind switch
        {
            Kind.Usb => (1, 5, 8),
            Kind.Bluetooth => (2, 6, 9),
            _ => (1, 8, 5),
        };
        r[0] = kind == Kind.Bluetooth ? (byte)0x31 : (byte)0x01;
        r[sticks] = lx; r[sticks + 1] = ly; r[sticks + 2] = rx; r[sticks + 3] = ry;
        r[triggers] = l2; r[triggers + 1] = r2;
        r[buttons] = a; r[buttons + 1] = b; r[buttons + 2] = c;
        if (kind == Kind.Usb) r[53] = battery;
        if (kind == Kind.Bluetooth) r[54] = battery;
        return r;
    }

    public static DualSenseState Parse(Kind kind, byte[] report, out Battery battery)
    {
        Assert.True(ReportParser.TryParse(report, IsBluetooth(kind), out DualSenseState s, out battery));
        return s;
    }

    public static DualSenseState Parse(Kind kind, byte[] report) => Parse(kind, report, out _);
}
