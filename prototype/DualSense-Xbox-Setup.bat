<# : DualSense as Xbox controller - setup
@echo off
title DualSense to Xbox setup
set "SELF=%~f0"
net session >nul 2>&1
if errorlevel 1 (
  echo Asking Windows for administrator permission...
  powershell -NoProfile -Command "Start-Process -FilePath $env:SELF -Verb RunAs"
  exit /b
)
powershell -NoProfile -Command "& ([scriptblock]::Create([IO.File]::ReadAllText($env:SELF)))"
echo.
pause
exit /b
#>

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$name = 'DualSenseXbox'
$folder = Join-Path $env:ProgramFiles $name
$exe = Join-Path $folder "$name.exe"
$log = Join-Path $folder 'log.txt'

$source = @'
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace DualSenseXbox
{
    static class Native
    {
        public const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
        public const uint OPEN_EXISTING = 3, FILE_FLAG_OVERLAPPED = 0x40000000;
        public const int ERROR_IO_PENDING = 997;

        [StructLayout(LayoutKind.Sequential)]
        public struct InterfaceData
        {
            public int Size;
            public Guid ClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HidCaps
        {
            public ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)]
            public ushort[] Rest;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ReadFile(SafeFileHandle h, IntPtr buffer, int length, IntPtr read, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool WriteFile(SafeFileHandle h, IntPtr buffer, int length, IntPtr written, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr input, int inputLength, IntPtr output, int outputLength, IntPtr returned, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetOverlappedResult(SafeFileHandle h, IntPtr overlapped, out int transferred, bool wait);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CancelIoEx(SafeFileHandle h, IntPtr overlapped);

        [DllImport("hid.dll")]
        public static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        public static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        public static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")]
        public static extern int HidP_GetCaps(IntPtr data, out HidCaps caps);
        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        public static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buffer, int length);

        // CM_NOTIFY_FILTER is 416 bytes: a 16-byte header, then a union sized for a 200-character device ID.
        [StructLayout(LayoutKind.Sequential, Size = 416)]
        public struct NotifyFilter
        {
            public int Size, Flags, FilterType, Reserved;
            public Guid ClassGuid;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        public delegate int NotifyCallback(IntPtr notification, IntPtr context, int action, IntPtr data, int dataSize);
        [DllImport("cfgmgr32.dll")]
        public static extern int CM_Register_Notification(ref NotifyFilter filter, IntPtr context, NotifyCallback callback, out IntPtr notification);
        [DllImport("cfgmgr32.dll")]
        public static extern int CM_Unregister_Notification(IntPtr notification);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr SetupDiGetClassDevs(ref Guid guid, IntPtr enumerator, IntPtr parent, int flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid guid, int index, ref InterfaceData data);
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref InterfaceData data, IntPtr detail, int size, out int required, IntPtr info);
        [DllImport("setupapi.dll")]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        // Paths of every device currently present that exposes the given interface.
        public static List<string> FindDevices(Guid guid)
        {
            List<string> found = new List<string>();
            IntPtr set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (set == new IntPtr(-1)) return found;
            try
            {
                for (int i = 0; ; i++)
                {
                    InterfaceData data = new InterfaceData();
                    data.Size = Marshal.SizeOf(typeof(InterfaceData));
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data)) break;
                    int needed;
                    SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out needed, IntPtr.Zero);
                    if (needed <= 0) continue;
                    IntPtr detail = Marshal.AllocHGlobal(needed);
                    try
                    {
                        Marshal.WriteInt32(detail, 8); // cbSize of the detail header on 64-bit
                        int ignored;
                        if (SetupDiGetDeviceInterfaceDetail(set, ref data, detail, needed, out ignored, IntPtr.Zero))
                            found.Add(Marshal.PtrToStringUni(new IntPtr(detail.ToInt64() + 4)));
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return found;
        }
    }

    static class Log
    {
        static readonly object Gate = new object();
        static readonly string FilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "log.txt");
        static string last = "";

        public static void Write(string text)
        {
            lock (Gate)
            {
                if (text == last) return; // do not repeat the same retry message forever
                last = text;
                try
                {
                    FileInfo info = new FileInfo(FilePath);
                    if (info.Exists && info.Length > 200000) info.Delete();
                    File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text + "\r\n");
                }
                catch (Exception) { }
            }
        }
    }

    // One reusable asynchronous I/O slot with its own unmanaged buffer.
    sealed class IoSlot : IDisposable
    {
        public const int Failed = -1, StillPending = -2;
        public readonly ManualResetEvent Done = new ManualResetEvent(false);
        public readonly IntPtr Buffer;
        public int Error;
        readonly SafeFileHandle handle;
        readonly IntPtr overlapped;
        readonly int size;
        bool pending;

        public IoSlot(SafeFileHandle handle, int size)
        {
            this.handle = handle;
            this.size = size;
            Buffer = Marshal.AllocHGlobal(size);
            overlapped = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeOverlapped)));
        }

        void Prepare()
        {
            Cancel();
            Done.Reset();
            NativeOverlapped o = new NativeOverlapped();
            o.EventHandle = Done.SafeWaitHandle.DangerousGetHandle();
            Marshal.StructureToPtr(o, overlapped, false);
        }

        bool Started(bool ok, int error)
        {
            Error = ok ? 0 : error;
            pending = ok || error == Native.ERROR_IO_PENDING;
            return pending;
        }

        public bool Read()
        {
            Prepare();
            bool ok = Native.ReadFile(handle, Buffer, size, IntPtr.Zero, overlapped);
            return Started(ok, Marshal.GetLastWin32Error());
        }

        public bool Write(byte[] data)
        {
            Prepare();
            Marshal.Copy(data, 0, Buffer, data.Length);
            bool ok = Native.WriteFile(handle, Buffer, data.Length, IntPtr.Zero, overlapped);
            return Started(ok, Marshal.GetLastWin32Error());
        }

        public bool Control(uint code, byte[] data, bool wantsOutput)
        {
            Prepare();
            Marshal.Copy(data, 0, Buffer, data.Length);
            bool ok = Native.DeviceIoControl(handle, code, Buffer, data.Length,
                wantsOutput ? Buffer : IntPtr.Zero, wantsOutput ? data.Length : 0, IntPtr.Zero, overlapped);
            return Started(ok, Marshal.GetLastWin32Error());
        }

        // Bytes transferred, or Failed / StillPending.
        public int Finish(int timeoutMs)
        {
            if (!pending) return Failed;
            if (!Done.WaitOne(timeoutMs)) return StillPending;
            int count;
            bool ok = Native.GetOverlappedResult(handle, overlapped, out count, false);
            Error = ok ? 0 : Marshal.GetLastWin32Error();
            pending = false;
            return ok ? count : Failed;
        }

        public void Cancel()
        {
            if (!pending) return;
            int count;
            Native.CancelIoEx(handle, overlapped);
            Native.GetOverlappedResult(handle, overlapped, out count, true);
            pending = false;
        }

        public void Dispose()
        {
            Cancel();
            Marshal.FreeHGlobal(Buffer);
            Marshal.FreeHGlobal(overlapped);
            Done.Close();
        }
    }

    // Virtual Xbox 360 controller, talking directly to the ViGEmBus driver.
    // Interface constants come from ViGEmClient (MIT, Nefarius Software Solutions e.U. and Contributors).
    sealed class VirtualXbox : IDisposable
    {
        static readonly Guid BusGuid = new Guid("96E42B22-F5E9-42F8-B043-ED0F932F014F");
        const uint PLUGIN = 0x2AA004, UNPLUG = 0x2AA008, CHECK_VERSION = 0x2AA00C, WAIT_READY = 0x2AA010;
        const uint NOTIFY = 0x2AE804, SUBMIT = 0x2AA808;

        public readonly IoSlot Rumble;
        readonly SafeFileHandle bus;
        readonly IoSlot control;
        readonly int serial;

        public VirtualXbox()
        {
            List<string> paths = Native.FindDevices(BusGuid);
            if (paths.Count == 0) throw new Exception("The ViGEmBus driver is not installed or not running.");
            bus = Native.CreateFile(paths[0], Native.GENERIC_READ | Native.GENERIC_WRITE, 3, IntPtr.Zero,
                Native.OPEN_EXISTING, Native.FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            if (bus.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not open the ViGEmBus driver.");

            control = new IoSlot(bus, 64);
            Rumble = new IoSlot(bus, 64);
            try
            {
                if (!Call(CHECK_VERSION, Packet(8, 1)))
                    throw new Exception("ViGEmBus rejected the version check, error " + control.Error);

                // Another program may already own a slot number, so take the first free one.
                for (int s = 1; s <= 16 && serial == 0; s++)
                {
                    byte[] plug = Packet(16, s);          // bytes 8-11: target type 0 = Xbox 360
                    plug[12] = 0x5E; plug[13] = 0x04;     // Microsoft
                    plug[14] = 0x8E; plug[15] = 0x02;     // Xbox 360 controller
                    if (Call(PLUGIN, plug)) serial = s;
                }
                if (serial == 0) throw new Exception("Could not plug in the virtual controller, error " + control.Error);
                Call(WAIT_READY, Packet(8, serial)); // older drivers do not support this; harmless
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        static byte[] Packet(int size, int second)
        {
            byte[] p = new byte[size];
            BitConverter.GetBytes(size).CopyTo(p, 0);
            BitConverter.GetBytes(second).CopyTo(p, 4);
            return p;
        }

        bool Call(uint code, byte[] packet)
        {
            if (!control.Control(code, packet, false)) return false;
            int result = control.Finish(3000);
            if (result == IoSlot.StillPending) { control.Cancel(); control.Error = 1460; return false; }
            return result != IoSlot.Failed;
        }

        public bool Submit(PadState s)
        {
            byte[] p = Packet(20, serial);
            BitConverter.GetBytes(s.Buttons).CopyTo(p, 8);
            p[10] = s.LeftTrigger;
            p[11] = s.RightTrigger;
            BitConverter.GetBytes(s.LeftX).CopyTo(p, 12);
            BitConverter.GetBytes(s.LeftY).CopyTo(p, 14);
            BitConverter.GetBytes(s.RightX).CopyTo(p, 16);
            BitConverter.GetBytes(s.RightY).CopyTo(p, 18);
            return Call(SUBMIT, p);
        }

        public bool RequestRumble()
        {
            return Rumble.Control(NOTIFY, Packet(12, serial), true);
        }

        public void Dispose()
        {
            Rumble.Dispose();
            if (serial != 0) Call(UNPLUG, Packet(8, serial));
            control.Dispose();
            bus.Close();
        }
    }

    struct PadState
    {
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short LeftX, LeftY, RightX, RightY;

        static readonly ushort[] Dpad = { 0x1, 0x9, 0x8, 0xA, 0x2, 0x6, 0x4, 0x5 }; // clockwise from up

        public bool Same(PadState o)
        {
            return Buttons == o.Buttons && LeftTrigger == o.LeftTrigger && RightTrigger == o.RightTrigger
                && LeftX == o.LeftX && LeftY == o.LeftY && RightX == o.RightX && RightY == o.RightY;
        }

        public static bool Parse(byte[] r, int count, bool bluetooth, out PadState s)
        {
            s = new PadState();
            int sticks, triggers, buttons;
            if (!bluetooth && r[0] == 0x01 && count >= 11) { sticks = 1; triggers = 5; buttons = 8; }
            else if (bluetooth && r[0] == 0x31 && count >= 12) { sticks = 2; triggers = 6; buttons = 9; }
            else if (bluetooth && r[0] == 0x01 && count >= 10) { sticks = 1; triggers = 8; buttons = 5; } // basic mode
            else return false;

            s.LeftX = Axis(r[sticks]);
            s.LeftY = AxisFlipped(r[sticks + 1]);
            s.RightX = Axis(r[sticks + 2]);
            s.RightY = AxisFlipped(r[sticks + 3]);
            s.LeftTrigger = r[triggers];
            s.RightTrigger = r[triggers + 1];

            int a = r[buttons], b = r[buttons + 1], c = r[buttons + 2], x = 0;
            if ((a & 0x0F) < 8) x |= Dpad[a & 0x0F];
            if ((a & 0x10) != 0) x |= 0x4000; // Square    -> X
            if ((a & 0x20) != 0) x |= 0x1000; // Cross     -> A
            if ((a & 0x40) != 0) x |= 0x2000; // Circle    -> B
            if ((a & 0x80) != 0) x |= 0x8000; // Triangle  -> Y
            if ((b & 0x01) != 0) x |= 0x0100; // L1        -> LB
            if ((b & 0x02) != 0) x |= 0x0200; // R1        -> RB
            if ((b & 0x10) != 0) x |= 0x0020; // Create    -> View
            if ((b & 0x20) != 0) x |= 0x0010; // Options   -> Menu
            if ((b & 0x40) != 0) x |= 0x0040; // L3
            if ((b & 0x80) != 0) x |= 0x0080; // R3
            if ((c & 0x01) != 0) x |= 0x0400; // PS        -> Xbox button
            if ((c & 0x02) != 0) x |= 0x0020; // Touchpad click -> View
            s.Buttons = (ushort)x;
            return true;
        }

        static short Axis(byte v) { return (short)(v * 257 - 32768); }
        static short AxisFlipped(byte v) { return (short)(32767 - v * 257); }
    }

    // One physical DualSense paired with one virtual Xbox controller.
    sealed class Session
    {
        public volatile bool Finished;
        readonly string path;
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly Thread thread;
        int sequence;

        public Session(string path)
        {
            this.path = path;
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.AboveNormal;
            thread.Start();
        }

        public void Stop()
        {
            stop.Set();
            thread.Join(5000);
        }

        void Run()
        {
            try { Work(); }
            catch (Exception e) { Log.Write("Problem: " + e.Message); }
            Finished = true;
        }

        SafeFileHandle Open(uint access, uint share, out int error)
        {
            SafeFileHandle h = Native.CreateFile(path, access, share, IntPtr.Zero,
                Native.OPEN_EXISTING, Native.FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            error = Marshal.GetLastWin32Error();
            return h;
        }

        void Work()
        {
            // Sole access stops games seeing the DualSense as a second controller.
            // If that is refused, share it, and as a last resort only read it (no rumble).
            const uint both = Native.GENERIC_READ | Native.GENERIC_WRITE;
            string note = ".";
            int first, second = 0, third = 0;
            SafeFileHandle pad = Open(both, 0, out first);
            if (pad.IsInvalid)
            {
                note = " (sharing it with another program).";
                pad = Open(both, 3, out second);
            }
            if (pad.IsInvalid)
            {
                note = " (read-only, so no rumble).";
                pad = Open(Native.GENERIC_READ, 3, out third);
            }
            if (pad.IsInvalid)
                throw new Exception("Windows would not open the DualSense, errors " + first + "/" + second + "/" + third
                    + (third == 5 ? ". Something is blocking it, such as HidHide or reWASD." : ". Another program may be holding it."));

            using (pad)
            {
                Native.HidCaps caps;
                IntPtr parsed;
                if (!Native.HidD_GetPreparsedData(pad, out parsed)) return;
                Native.HidP_GetCaps(parsed, out caps);
                Native.HidD_FreePreparsedData(parsed);
                if (caps.UsagePage != 1 || caps.Usage != 5) return; // not the gamepad part

                bool bluetooth = caps.InputLength != 64;
                if (bluetooth)
                {
                    // Reading the calibration report switches Bluetooth from basic to full reports.
                    byte[] feature = new byte[Math.Max(64, (int)caps.FeatureLength)];
                    feature[0] = 0x05;
                    Native.HidD_GetFeature(pad, feature, feature.Length);
                }

                using (VirtualXbox xbox = new VirtualXbox())
                using (IoSlot read = new IoSlot(pad, caps.InputLength))
                using (IoSlot write = new IoSlot(pad, Math.Max(78, (int)caps.OutputLength)))
                {
                    Log.Write("DualSense connected by " + (bluetooth ? "Bluetooth" : "USB") + ", now acting as an Xbox controller" + note);
                    Pump(xbox, read, write, bluetooth, caps);
                    Log.Write("DualSense disconnected.");
                }
            }
        }

        void Pump(VirtualXbox xbox, IoSlot read, IoSlot write, bool bluetooth, Native.HidCaps caps)
        {
            byte[] report = new byte[caps.InputLength];
            PadState last = new PadState();
            bool sent = false, rumbling = false;
            int failures = 0;

            WaitHandle[] withRumble = { stop, read.Done, xbox.Rumble.Done };
            WaitHandle[] inputOnly = { stop, read.Done };
            WaitHandle[] waits = xbox.RequestRumble() ? withRumble : inputOnly;

            if (!read.Read()) return;
            while (true)
            {
                int which = WaitHandle.WaitAny(waits);
                if (which == 0) break;

                if (which == 1)
                {
                    int count = read.Finish(0);
                    if (count < 0) return; // controller switched off or unplugged
                    Marshal.Copy(read.Buffer, report, 0, Math.Min(count, report.Length));
                    if (!read.Read()) return;

                    PadState now;
                    if (!PadState.Parse(report, count, bluetooth, out now)) continue;
                    if (sent && now.Same(last)) continue;
                    if (xbox.Submit(now)) { last = now; sent = true; failures = 0; }
                    else
                    {
                        // The virtual pad may need a moment after being plugged in.
                        sent = false;
                        if (++failures > 100) throw new Exception("The virtual controller stopped responding.");
                        Thread.Sleep(20);
                    }
                }
                else
                {
                    if (xbox.Rumble.Finish(0) < 0) { waits = inputOnly; continue; }
                    byte big = Marshal.ReadByte(xbox.Rumble.Buffer, 8), small = Marshal.ReadByte(xbox.Rumble.Buffer, 9);
                    if (!xbox.RequestRumble()) waits = inputOnly;
                    SendRumble(write, bluetooth, caps.OutputLength, big, small);
                    rumbling = big != 0 || small != 0;
                }
            }
            if (rumbling) SendRumble(write, bluetooth, caps.OutputLength, 0, 0);
        }

        void SendRumble(IoSlot write, bool bluetooth, int outputLength, byte big, byte small)
        {
            byte[] p = new byte[Math.Max(outputLength, bluetooth ? 78 : 48)];
            int start = bluetooth ? 3 : 1;
            p[0] = (byte)(bluetooth ? 0x31 : 0x02);
            p[start] = 0x03;         // standard rumble on
            p[start + 2] = small;
            p[start + 3] = big;
            if (bluetooth)
            {
                p[1] = (byte)(sequence << 4);
                p[2] = 0x10;
                sequence = (sequence + 1) & 15;
                BitConverter.GetBytes(Crc(p, 74)).CopyTo(p, 74);
            }
            if (write.Write(p) && write.Finish(100) == IoSlot.StillPending) write.Cancel();
        }

        // Standard CRC-32 over the 0xA2 Bluetooth output header followed by the report.
        static uint Crc(byte[] data, int length)
        {
            uint crc = Step(0xFFFFFFFF, 0xA2);
            for (int i = 0; i < length; i++) crc = Step(crc, data[i]);
            return ~crc;
        }

        static uint Step(uint crc, byte value)
        {
            crc ^= value;
            for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            return crc;
        }
    }

    sealed class Service : ServiceBase
    {
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly AutoResetEvent wake = new AutoResetEvent(true);
        Native.NotifyCallback deviceChanged; // kept in a field so it is never garbage collected
        volatile bool reconnect;
        Thread thread;

        Service()
        {
            ServiceName = "DualSenseXbox";
            CanShutdown = true;
            CanHandlePowerEvent = true;
        }

        static void Main() { ServiceBase.Run(new Service()); }

        protected override void OnStart(string[] args)
        {
            stop.Reset();
            thread = new Thread(Watch);
            thread.IsBackground = true;
            thread.Start();
        }

        protected override void OnStop()
        {
            stop.Set();
            if (thread != null) thread.Join(8000);
        }

        protected override void OnShutdown() { OnStop(); }

        // Waking from sleep, hibernate or a Fast Startup boot: rebuild every connection.
        protected override bool OnPowerEvent(PowerBroadcastStatus status)
        {
            if (status == PowerBroadcastStatus.ResumeAutomatic) { reconnect = true; wake.Set(); }
            return true;
        }

        void Watch()
        {
            Log.Write("Service started, waiting for a DualSense.");
            Dictionary<string, Session> sessions = new Dictionary<string, Session>();
            Guid hid;
            Native.HidD_GetHidGuid(out hid);

            // Windows tells us the instant a controller connects, so we reach it before other programs do.
            Native.NotifyFilter filter = new Native.NotifyFilter();
            filter.Size = Marshal.SizeOf(typeof(Native.NotifyFilter));
            filter.ClassGuid = hid;
            deviceChanged = delegate { wake.Set(); return 0; };
            IntPtr notification;
            bool notified = Native.CM_Register_Notification(ref filter, IntPtr.Zero, deviceChanged, out notification) == 0;

            WaitHandle[] waits = { stop, wake };
            while (WaitHandle.WaitAny(waits, 1000) != 0) // the timeout retries anything that failed
            {
                try
                {
                    if (reconnect)
                    {
                        reconnect = false;
                        foreach (Session s in sessions.Values) s.Stop();
                    }
                    foreach (string key in new List<string>(sessions.Keys))
                        if (sessions[key].Finished) sessions.Remove(key);

                    foreach (string path in Native.FindDevices(hid))
                    {
                        string p = path.ToLowerInvariant();
                        bool dualSense = p.Contains("054c") && (p.Contains("0ce6") || p.Contains("0df2"));
                        if (dualSense && !sessions.ContainsKey(p) && sessions.Count < 4) sessions[p] = new Session(path);
                    }
                }
                catch (Exception e) { Log.Write("Problem: " + e.Message); }
            }

            if (notified) Native.CM_Unregister_Notification(notification);
            foreach (Session s in sessions.Values) s.Stop();
            Log.Write("Service stopped.");
        }
    }
}
'@

function Test-Driver { Test-Path 'HKLM:\SYSTEM\CurrentControlSet\Services\ViGEmBus' }

function Install-Driver {
    if (Test-Driver) { Write-Host 'ViGEmBus driver: already installed.'; return }
    $url = 'https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe'
    $expected = '89220A7865076B342892F98865F3499FB7C4CFD673159E89D352C360FD014C6A'
    $work = Join-Path $folder 'driver'
    New-Item -ItemType Directory -Force -Path $work | Out-Null
    $file = Join-Path $work 'ViGEmBus_1.22.0.exe'
    Write-Host 'Downloading the ViGEmBus driver (6 MB) from its official GitHub page...'
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri $url -OutFile $file -UseBasicParsing
    if ((Get-FileHash -Path $file -Algorithm SHA256).Hash -ne $expected) {
        Remove-Item $file
        throw 'The driver download did not match its published checksum, so it was deleted and not run.'
    }
    Write-Host 'Click through the driver installer that opens now. If it offers to restart, choose No for the moment.'
    Start-Process -FilePath $file -Wait
    if (-not (Test-Driver)) { throw 'The ViGEmBus driver was not installed, so setup stopped.' }
}

function Allow-InHidHide {
    if (-not (Test-Path 'HKLM:\SYSTEM\CurrentControlSet\Services\HidHide')) { return }
    $cli = Get-ChildItem -Path "$env:ProgramFiles\Nefarius*" -Filter 'HidHideCLI.exe' -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $cli) {
        Write-Host "HidHide is installed but its command tool was not found. Open HidHide and add this under Applications: $exe" -ForegroundColor Yellow
        return
    }
    & $cli.FullName --app-reg $exe | Out-Host
    $allowed = (& $cli.FullName --app-list | Out-String)
    if ($allowed -like "*$name.exe*") {
        Write-Host 'HidHide found: this service is now on its allowed list.'
    } else {
        Write-Host "HidHide found, but the service could not be added. Close HidHide if it is open and install again, or add this under Applications: $exe" -ForegroundColor Yellow
    }
}

function Stop-Ours {
    $service = Get-Service -Name $name -ErrorAction SilentlyContinue
    if ($service -and $service.Status -ne 'Stopped') {
        Stop-Service -Name $name -Force
        $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(20))
        Start-Sleep -Seconds 1
    }
    return $service
}

function Install-Ours {
    if (Get-Process -Name 'DS4Windows' -ErrorAction SilentlyContinue) {
        Write-Host 'DS4Windows is running. Close it, and turn off its run at startup option, or the two will clash.' -ForegroundColor Yellow
        Read-Host 'Press Enter once it is closed'
    }
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
    Install-Driver
    $existing = Stop-Ours

    Write-Host 'Building the service...'
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (-not (Test-Path $compiler)) { throw 'The C# compiler that normally comes with Windows was not found.' }
    $code = Join-Path $folder "$name.cs"
    [IO.File]::WriteAllText($code, $source)
    & $compiler /nologo /target:exe /platform:x64 /optimize+ "/out:$exe" /reference:System.ServiceProcess.dll $code | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'The build failed. Copy the error lines above and send them to Claude.' }

    if (-not $existing) {
        New-Service -Name $name -BinaryPathName ('"' + $exe + '"') -DisplayName 'DualSense as Xbox controller' -Description 'Makes a DualSense act as an Xbox 360 controller from startup, before sign-in.' -StartupType Automatic | Out-Null
    }
    Set-Service -Name $name -StartupType Automatic
    & sc.exe failure $name reset= 86400 actions= restart/2000/restart/5000/restart/30000 | Out-Null
    Allow-InHidHide
    if (Test-Path $log) { Remove-Item $log }
    Start-Service -Name $name
    Write-Host ''
    Write-Host 'Installed. Turn the DualSense on now if it is off (press the PS button).' -ForegroundColor Green
    Start-Sleep -Seconds 6
    Show-Status
}

function Show-Status {
    $service = Get-Service -Name $name -ErrorAction SilentlyContinue
    if (-not $service) { Write-Host 'Not installed.'; return }
    Write-Host "Service: $($service.Status), startup: $($service.StartType)"
    $hidhide = Test-Path 'HKLM:\SYSTEM\CurrentControlSet\Services\HidHide'
    Write-Host "ViGEmBus installed: $(Test-Driver), HidHide installed: $hidhide"
    $others = Get-Process -Name 'DS4Windows', 'DSX*', 'reWASD*', 'InputMapper*', 'steam' -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name -Unique
    if ($others) { Write-Host "Other controller programs running: $($others -join ', ')" }
    if (Test-Path $log) { Get-Content $log -Tail 15 | Out-Host }
}

function Switch-Ours {
    $service = Get-Service -Name $name -ErrorAction SilentlyContinue
    if (-not $service) { Write-Host 'Not installed.'; return }
    if ($service.Status -eq 'Running') {
        Stop-Ours | Out-Null
        Set-Service -Name $name -StartupType Manual
        Write-Host 'Off. The controller is a normal DualSense again until you turn this back on.'
    } else {
        Set-Service -Name $name -StartupType Automatic
        Start-Service -Name $name
        Write-Host 'On, and it will start with the PC.'
    }
}

function Uninstall-Ours {
    if (Stop-Ours) { & sc.exe delete $name | Out-Null }
    if (Test-Path $folder) { Remove-Item $folder -Recurse -Force }
    Write-Host 'Removed. The ViGEmBus driver is still there in case other programs use it.'
    Write-Host 'You can remove that too from Settings, Apps, Installed apps.'
}

try {
    Write-Host 'DualSense as Xbox controller'
    Write-Host ''
    Write-Host '  1  Install or update'
    Write-Host '  2  Turn on / off'
    Write-Host '  3  Show status'
    Write-Host '  4  Uninstall'
    Write-Host ''
    $choice = Read-Host 'Type a number and press Enter'
    switch ($choice) {
        '1' { Install-Ours }
        '2' { Switch-Ours }
        '3' { Show-Status }
        '4' { Uninstall-Ours }
        default { Write-Host 'Nothing changed.' }
    }
} catch {
    Write-Host ''
    Write-Host "Stopped: $($_.Exception.Message)" -ForegroundColor Red
}
