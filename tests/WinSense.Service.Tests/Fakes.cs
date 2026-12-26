using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WinSense.Core.Input;
using WinSense.Core.Logging;
using WinSense.Core.Output;
using WinSense.Service.Controllers;
using WinSense.Service.Windows;

namespace WinSense.Service.Tests;

/// <summary>Stands in for a controller: what the test sends is read by the service as input reports, and the other way round.</summary>
sealed partial class FakePad : IDisposable
{
    readonly NamedPipeServerStream device;
    readonly BlockingCollection<byte[]> written = [];
    readonly int outputLength;
    readonly bool bluetooth;
    readonly PadModel model;

    public string Path { get; } = @"\\.\pipe\winsense-test-" + Guid.NewGuid().ToString("N");

    /// <param name="listen">False leaves everything the service writes unread, like a controller that has stopped answering.</param>
    public FakePad(bool bluetooth = false, bool listen = true, PadModel model = PadModel.DualSense)
    {
        this.bluetooth = bluetooth;
        this.model = model;
        outputLength = bluetooth ? 547 : model == PadModel.DualShock4 ? 32 : 48;
        device = new NamedPipeServerStream(Path[9..], PipeDirection.InOut, 1, PipeTransmissionMode.Message, PipeOptions.Asynchronous, 0, 0);
        if (listen) new Thread(Listen) { IsBackground = true }.Start();
        else device.WaitForConnectionAsync();
    }

    // Like the real device, it can be opened again after the service has let go of it.
    void Listen()
    {
        byte[] buffer = new byte[1024];
        try
        {
            while (true)
            {
                device.WaitForConnection();
                try
                {
                    for (int count; (count = device.Read(buffer)) > 0;) written.Add(buffer[..count]);
                }
                catch (IOException) { }
                ClosedByService.Set();
                device.Disconnect();
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
    }

    public ulong Address { get; init; }
    public string? UsbDevice { get; init; }
    public int Asked;

    public ManualResetEventSlim ClosedByService { get; } = new();

    public void Send(byte[] report)
    {
        // The service can have opened its end a moment before this end notices.
        Assert.True(SpinWait.SpinUntil(() => device.IsConnected, 3000), "The service didn't open the controller.");
        device.Write(report);
    }

    /// <summary>The next report the service sent to the controller, or null if there is none in time.</summary>
    public byte[]? NextWritten(int timeoutMs = 3000) => written.TryTake(out byte[]? r, timeoutMs) ? r : null;

    public OpenPad Open(bool share = false)
    {
        SafeFileHandle handle = Native.CreateFile(Path, Native.GenericRead | Native.GenericWrite, 0, 0, Native.OpenExisting, Native.FlagOverlapped, 0);
        if (handle.IsInvalid) throw new PadBlockedException("Windows would not open the DualSense.", accessDenied: false);
        uint messages = 2;
        SetNamedPipeHandleState(handle, ref messages, 0, 0);
        return new OpenPad(handle, bluetooth, bluetooth ? 78 : 64, outputLength) { Model = model, Address = Address, UsbDevice = UsbDevice, Shared = share, AskForFullReports = () => Interlocked.Increment(ref Asked) };
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetNamedPipeHandleState(SafeFileHandle handle, ref uint mode, nint a, nint b);

    public void Dispose() => device.Dispose();
}

sealed class FakeXbox : IVirtualController
{
    readonly AutoResetEvent rumble = new(false);
    readonly BlockingCollection<XboxState> submitted = [];
    (byte, byte) level;

    public int FailNext;
    public long AllocatedAtLastSubmit;
    public int Submits;
    public XboxState Last;
    public bool Quiet;
    public volatile bool Unplugged;

    public WaitHandle RumbleChanged => rumble;
    public bool RumbleAvailable => true;

    public bool Submit(in XboxState state)
    {
        AllocatedAtLastSubmit = GC.GetAllocatedBytesForCurrentThread();
        Submits++;
        if (FailNext > 0)
        {
            FailNext--;
            return false;
        }
        Last = state;
        if (!Quiet) submitted.Add(state);
        return true;
    }

    public bool TryReadRumble(out byte big, out byte small)
    {
        lock (rumble) (big, small) = level;
        return true;
    }

    public void GameRumbles(byte big, byte small)
    {
        lock (rumble) level = (big, small);
        rumble.Set();
    }

    public XboxState Next(int timeoutMs = 3000)
    {
        Assert.True(submitted.TryTake(out XboxState s, timeoutMs), "Nothing reached the virtual controller.");
        return s;
    }

    public bool NothingMore(int timeoutMs = 200) => !submitted.TryTake(out _, timeoutMs);

    public void Dispose() => Unplugged = true;
}

sealed class FakeBus : IVirtualBus
{
    public volatile bool Installed = true;
    public ConcurrentQueue<FakeXbox> All { get; } = [];
    public BlockingCollection<FakeXbox> PluggedIn { get; } = [];
    public bool IsInstalled => Installed;
    public int Live => All.Count(x => !x.Unplugged);

    public IVirtualController PlugIn()
    {
        if (!Installed) throw new DriverMissingException();
        var x = new FakeXbox();
        All.Enqueue(x);
        PluggedIn.Add(x);
        return x;
    }

    public FakeXbox Next(int timeoutMs = 5000)
    {
        Assert.True(PluggedIn.TryTake(out FakeXbox? x, timeoutMs), "No virtual controller was plugged in.");
        return x;
    }
}

sealed class FakeSource : IPadSource
{
    public ConcurrentDictionary<string, FakePad> Pads { get; } = new();
    /// <summary>When set, opening fails with this instead.</summary>
    public volatile Exception? Refuse;
    public int Opens, Scans;

    public FakePad Add(bool bluetooth = false, ulong address = 0, PadModel model = PadModel.DualSense, string? usb = null)
    {
        var pad = new FakePad(bluetooth, model: model) { Address = address, UsbDevice = usb };
        Pads[pad.Path] = pad;
        return pad;
    }

    public void Remove(FakePad pad)
    {
        Pads.TryRemove(pad.Path, out _);
        pad.Dispose();
    }

    public List<string> FindPads()
    {
        Interlocked.Increment(ref Scans);
        return [.. Pads.Keys];
    }

    public OpenPad? Open(string path, bool share)
    {
        Interlocked.Increment(ref Opens);
        if (Refuse is { } e) throw e;
        return Pads.TryGetValue(path, out FakePad? pad) ? pad.Open(share) : throw new PadBlockedException("Gone.", false);
    }
}

sealed class FakeLog : ILog
{
    public ConcurrentQueue<string> Lines { get; } = [];
    public void Info(string message) => Lines.Enqueue("Info: " + message);
    public void Warning(string message) => Lines.Enqueue("Warning: " + message);
    public void Error(string message) => Lines.Enqueue("Error: " + message);
}
