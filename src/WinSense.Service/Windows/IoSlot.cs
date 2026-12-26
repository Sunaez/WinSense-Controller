using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WinSense.Service.Windows;

/// <summary>
/// One reusable asynchronous I/O slot with its own unmanaged buffer, so reading and writing allocate nothing.
/// Used by one thread at a time.
/// </summary>
sealed unsafe class IoSlot : IDisposable
{
    public const int Failed = -1, StillPending = -2;

    readonly SafeFileHandle handle;
    readonly NativeOverlapped* overlapped;
    readonly byte* buffer;
    readonly int size;
    bool disposed;

    /// <summary>Signalled when the operation has finished and <see cref="Finish"/> should be called.</summary>
    public ManualResetEvent Done { get; } = new(false);
    public int Error { get; private set; }
    public bool Pending { get; private set; }

    public IoSlot(SafeFileHandle handle, int size)
    {
        this.handle = handle;
        this.size = size;
        buffer = (byte*)NativeMemory.AllocZeroed((nuint)size);
        overlapped = (NativeOverlapped*)NativeMemory.AllocZeroed((nuint)sizeof(NativeOverlapped));
    }

    /// <summary>The buffer. Only touch it while nothing is pending.</summary>
    public Span<byte> Buffer => new(buffer, size);

    void Prepare()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        Cancel(); // the event is always reset by whatever ended the last operation
        *overlapped = default;
        overlapped->EventHandle = Done.SafeWaitHandle.DangerousGetHandle();
    }

    bool Started(bool ok)
    {
        Error = ok ? 0 : Marshal.GetLastPInvokeError();
        Pending = ok || Error == Native.ErrorIoPending;
        if (!Pending) Done.Reset(); // a failed start must not look like a finished operation
        return Pending;
    }

    public bool Read()
    {
        Prepare();
        return Started(Native.ReadFile(handle, buffer, size, 0, overlapped));
    }

    /// <summary>Sends the first bytes of the buffer.</summary>
    public bool Write(int length)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, size);
        Prepare();
        return Started(Native.WriteFile(handle, buffer, length, 0, overlapped));
    }

    /// <summary>Sends the first bytes of the buffer to a driver, which may answer into the same bytes.</summary>
    public bool Control(uint code, int length, bool wantsOutput)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, size);
        Prepare();
        return Started(Native.DeviceIoControl(handle, code, buffer, length, wantsOutput ? buffer : null, wantsOutput ? length : 0, 0, overlapped));
    }

    /// <summary>Bytes transferred, or <see cref="Failed"/> or <see cref="StillPending"/>.</summary>
    public int Finish(int timeoutMs)
    {
        if (!Pending) return Failed;
        return Done.WaitOne(timeoutMs) ? FinishSignalled() : StillPending;
    }

    /// <summary>The same, for when a wait has already returned <see cref="Done"/>. Saves asking Windows twice for every report.</summary>
    public int FinishSignalled()
    {
        if (!Pending) return Failed;
        bool ok = Native.GetOverlappedResult(handle, overlapped, out int count, false);
        Error = ok ? 0 : Marshal.GetLastPInvokeError();
        Pending = false;
        Done.Reset(); // or a wait on several handles would keep returning this one
        return ok ? count : Failed;
    }

    public void Cancel()
    {
        if (!Pending) return;
        Native.CancelIoEx(handle, overlapped);
        // Windows owns the buffer until the operation has really ended.
        Native.GetOverlappedResult(handle, overlapped, out _, true);
        Pending = false;
        Done.Reset();
    }

    public void Dispose()
    {
        if (disposed) return;
        Cancel();
        disposed = true;
        NativeMemory.Free(buffer);
        NativeMemory.Free(overlapped);
        Done.Dispose();
    }
}
