using Microsoft.Win32.SafeHandles;
using WinSense.Core.Input;
using WinSense.Core.Output;

namespace WinSense.Service.Controllers;

/// <summary>A virtual Xbox controller. Keeps the driver behind it replaceable.</summary>
interface IVirtualController : IDisposable
{
    /// <summary>Signalled when a game has changed the rumble. Then call <see cref="TryReadRumble"/>.</summary>
    WaitHandle RumbleChanged { get; }

    /// <summary>False if the driver can't report rumble. Input still works.</summary>
    bool RumbleAvailable { get; }

    /// <summary>False if the driver refused it. That can happen briefly right after plugging in.</summary>
    bool Submit(in XboxState state);

    /// <summary>False if rumble is no longer available.</summary>
    bool TryReadRumble(out byte big, out byte small);
}

/// <summary>Creates virtual controllers.</summary>
interface IVirtualBus
{
    bool IsInstalled { get; }

    /// <exception cref="DriverMissingException">The driver isn't installed or isn't running.</exception>
    IVirtualController PlugIn();
}

/// <summary>Finds and opens real controllers.</summary>
interface IPadSource
{
    /// <summary>Device paths of the controllers present now. Never log these: they can identify a device.</summary>
    List<string> FindPads();

    /// <summary>Null if the device isn't the gamepad part of the controller.</summary>
    /// <param name="share">Let other programs use it too.</param>
    /// <exception cref="PadBlockedException">Windows wouldn't open it.</exception>
    OpenPad? Open(string path, bool share);
}

sealed record OpenPad(SafeFileHandle Handle, bool Bluetooth, int InputLength, int OutputLength) : IDisposable
{
    public PadModel Model { get; init; }
    /// <summary>The same over USB and Bluetooth, and 0 if it isn't known. Never log this: it identifies the controller.</summary>
    public ulong Address { get; init; }
    /// <summary>What it is plugged into Windows as, when on a cable. Never log this either.</summary>
    public string? UsbDevice { get; init; }
    /// <summary>For Bluetooth: asks again for the reports that have everything in them. May take a moment.</summary>
    public Action? AskForFullReports { get; init; }
    /// <summary>Other programs can use it too, so games may see two controllers.</summary>
    public bool Shared { get; init; }
    /// <summary>Input only, so no rumble or light bar.</summary>
    public bool ReadOnly { get; init; }
    /// <summary>Plain English detail about how it was opened, for the log. Empty when all is well.</summary>
    public string Note { get; init; } = "";

    public void Dispose() => Handle.Dispose();
}

sealed class DriverMissingException() : Exception("The ViGEmBus driver is not installed or not running.");

sealed class PadBlockedException(string message, bool accessDenied) : Exception(message)
{
    /// <summary>True for "access denied", which points to a filter such as HidHide rather than another program holding it.</summary>
    public bool AccessDenied { get; } = accessDenied;
}
