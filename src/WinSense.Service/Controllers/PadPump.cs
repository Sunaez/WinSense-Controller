using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Output;
using WinSense.Service.Windows;

namespace WinSense.Service.Controllers;

/// <summary>The settings a running controller needs. Replaced as a whole when something changes.</summary>
sealed record PadOptions(InputProfile Profile, int RumbleStrength, LightBar LightBar, int IdleMinutes)
{
    public static readonly PadOptions Default = new(InputProfile.Standard, 100, new LightBar(), 0);
}

enum PumpEnd
{
    /// <summary>We were asked to stop.</summary>
    Stopped,
    /// <summary>The controller was switched off or unplugged.</summary>
    Disconnected,
}

/// <summary>
/// Moves input from the DualSense to the virtual controller, and rumble back. Everything runs on one thread. Writing to
/// the DualSense never makes input wait, because Bluetooth can take a long time to accept a report.
/// </summary>
sealed class PadPump : IDisposable
{
    const int WriteTimeoutMs = 500, WriteAttempts = 3, SubmitAttempts = 100;
    const int TestRumbleMs = 600;
    const byte TestRumbleLevel = 180;

    enum Sending { Nothing, Rumble, LightBarRelease, LightBarColour }

    readonly OpenPad pad;
    readonly IVirtualController xbox;
    readonly WaitHandle stop;
    readonly Func<bool> turnOffPad;
    readonly IoSlot read, write;
    readonly AutoResetEvent command = new(false);
    readonly byte[] report;
    readonly int outputLength;

    // Set by other threads, followed by signalling the command event.
    volatile PadOptions options;
    volatile bool testRequested;

    // Written here and read by other threads.
    int battery;
    long liveButtons, liveAxes;

    // Only touched by the pump thread.
    DualSenseState raw;
    XboxState last;
    IdleTracker idle;
    bool haveInput, sent;
    int submitFailures, writeFailures, sequence;
    Sending sending;
    long writeDeadline, testUntil, nextIdleCheck;
    byte gameBig, gameSmall;
    bool rumbleDue, releaseDue, colourDue, rumbling;
    LightBar light = new();

    /// <param name="turnOffPad">Switches a Bluetooth controller off. Returns false if that isn't possible.</param>
    public PadPump(OpenPad pad, IVirtualController xbox, WaitHandle stop, PadOptions options, Func<bool> turnOffPad)
    {
        this.pad = pad;
        this.xbox = xbox;
        this.stop = stop;
        this.options = options;
        this.turnOffPad = turnOffPad;
        report = new byte[pad.InputLength];
        outputLength = OutputReport.Length(pad.OutputLength, pad.Bluetooth);
        read = new IoSlot(pad.Handle, pad.InputLength);
        write = new IoSlot(pad.Handle, outputLength);
    }

    public Battery Battery
    {
        get
        {
            int value = Volatile.Read(ref battery);
            return new Battery((BatteryState)(value >> 8), value & 0xFF);
        }
    }

    public bool RumbleAvailable => !pad.ReadOnly && xbox.RumbleAvailable;

    /// <summary>The latest state, for the app's live view. A mix of two neighbouring reports is possible and harmless.</summary>
    public DualSenseState Live
    {
        get
        {
            ulong axes = (ulong)Interlocked.Read(ref liveAxes);
            return new DualSenseState
            {
                Buttons = (uint)Interlocked.Read(ref liveButtons),
                LeftX = (byte)axes, LeftY = (byte)(axes >> 8), RightX = (byte)(axes >> 16), RightY = (byte)(axes >> 24),
                LeftTrigger = (byte)(axes >> 32), RightTrigger = (byte)(axes >> 40),
            };
        }
    }

    public void SetOptions(PadOptions value)
    {
        options = value;
        command.Set();
    }

    public void TestRumble()
    {
        testRequested = true;
        command.Set();
    }

    public PumpEnd Run()
    {
        idle.Reset(Environment.TickCount64);
        ApplyLightBar(first: true);

        WaitHandle[] inputOnly = [stop, read.Done, command, write.Done];
        WaitHandle[] withRumble = [stop, read.Done, command, write.Done, xbox.RumbleChanged];
        WaitHandle[] waits = xbox.RumbleAvailable ? withRumble : inputOnly;

        if (!read.Read()) return PumpEnd.Disconnected;
        while (true)
        {
            int which = WaitHandle.WaitAny(waits, NextTimeout(Environment.TickCount64));
            long now = Environment.TickCount64;
            switch (which)
            {
                case 0:
                    StopMotors();
                    return PumpEnd.Stopped;
                case 1:
                    if (!OnInput(now)) return PumpEnd.Disconnected;
                    break;
                case 2:
                    OnCommand(now);
                    break;
                case 3:
                    OnWritten(write.FinishSignalled() >= 0);
                    break;
                case 4:
                    if (xbox.TryReadRumble(out byte big, out byte small))
                    {
                        (gameBig, gameSmall) = (big, small);
                        rumbleDue = true;
                    }
                    if (!xbox.RumbleAvailable) waits = inputOnly;
                    break;
            }

            if (write.Pending && now >= writeDeadline)
            {
                write.Cancel();
                OnWritten(false);
            }
            if (testUntil != 0 && now >= testUntil)
            {
                testUntil = 0;
                rumbleDue = true;
            }
            SendNext(now);
            if (now >= nextIdleCheck) CheckIdle(now);
        }
    }

    // How long the thread may sleep if nothing happens.
    int NextTimeout(long now)
    {
        long next = long.MaxValue;
        if (write.Pending) next = writeDeadline;
        if (testUntil != 0) next = Math.Min(next, testUntil);
        if (pad.Bluetooth && options.IdleMinutes > 0) next = Math.Min(next, nextIdleCheck);
        return next == long.MaxValue ? Timeout.Infinite : (int)Math.Clamp(next - now, 0, 60_000);
    }

    bool OnInput(long now)
    {
        int count = read.FinishSignalled();
        if (count < 0) return false; // controller switched off or unplugged
        read.Buffer[..count].CopyTo(report);
        if (!read.Read()) return false;

        if (!ReportParser.TryParse(report.AsSpan(0, count), pad.Bluetooth, out DualSenseState state, out Battery level)) return true;
        raw = state;
        haveInput = true;
        Submit();

        idle.Update(state, now);
        Volatile.Write(ref battery, (int)level.State << 8 | level.Percent);
        Interlocked.Exchange(ref liveButtons, state.Buttons);
        Interlocked.Exchange(ref liveAxes, state.LeftX | (long)state.LeftY << 8 | (long)state.RightX << 16 | (long)state.RightY << 24
            | (long)state.LeftTrigger << 32 | (long)state.RightTrigger << 40);
        return true;
    }

    void Submit()
    {
        XboxState now = options.Profile.Map(raw);
        if (sent && now == last) return;
        if (xbox.Submit(now))
        {
            last = now;
            sent = true;
            submitFailures = 0;
            return;
        }
        // The virtual pad may need a moment after being plugged in.
        sent = false;
        if (++submitFailures > SubmitAttempts) throw new InvalidOperationException("The virtual controller stopped responding.");
        stop.WaitOne(20);
    }

    void OnCommand(long now)
    {
        if (testRequested)
        {
            testRequested = false;
            testUntil = now + TestRumbleMs;
            rumbleDue = true;
        }
        if (haveInput) Submit(); // a held button follows a new layout at once
        if (rumbling) rumbleDue = true;
        ApplyLightBar(first: false);
    }

    void ApplyLightBar(bool first)
    {
        LightBar wanted = options.LightBar;
        if (!first && wanted == light) return;
        // Once "leave unchanged" is chosen, the controller sets its own colour again the next time it connects.
        if (wanted.Change)
        {
            releaseDue |= !light.Change;
            colourDue = true;
        }
        light = wanted;
    }

    // One report at a time. The latest rumble always wins, so a stop can't get stuck behind older values.
    void SendNext(long now)
    {
        if (pad.ReadOnly || write.Pending) return;
        Span<byte> buffer = write.Buffer;
        if (rumbleDue)
        {
            rumbleDue = false;
            sending = Sending.Rumble;
            (byte big, byte small) = testUntil != 0 ? (TestRumbleLevel, TestRumbleLevel) : (gameBig, gameSmall);
            big = OutputReport.Scale(big, options.RumbleStrength);
            small = OutputReport.Scale(small, options.RumbleStrength);
            rumbling = big != 0 || small != 0;
            OutputReport.WriteRumble(buffer, pad.Bluetooth, ref sequence, big, small);
        }
        else if (releaseDue)
        {
            releaseDue = false;
            sending = Sending.LightBarRelease;
            OutputReport.WriteLightBarRelease(buffer, pad.Bluetooth, ref sequence);
        }
        else if (colourDue)
        {
            colourDue = false;
            sending = Sending.LightBarColour;
            OutputReport.WriteLightBar(buffer, pad.Bluetooth, ref sequence, OutputReport.Scale(light.Red, light.Brightness),
                OutputReport.Scale(light.Green, light.Brightness), OutputReport.Scale(light.Blue, light.Brightness));
        }
        else
        {
            return;
        }

        writeDeadline = now + WriteTimeoutMs;
        if (!write.Write(outputLength)) OnWritten(false);
    }

    void OnWritten(bool ok)
    {
        Sending what = sending;
        sending = Sending.Nothing;
        if (ok)
        {
            writeFailures = 0;
            return;
        }
        if (++writeFailures >= WriteAttempts)
        {
            writeFailures = 0; // give up on this one
            return;
        }
        if (what == Sending.Rumble) rumbleDue = true;
        if (what == Sending.LightBarRelease) releaseDue = true;
        if (what == Sending.LightBarColour) colourDue = true;
    }

    void CheckIdle(long now)
    {
        nextIdleCheck = now + 5000;
        if (!pad.Bluetooth || !idle.IsIdle(options.IdleMinutes, now)) return;
        turnOffPad();          // if it worked, the next read fails and the session ends
        idle.Reset(now);       // if not, try again after the same time
    }

    void StopMotors()
    {
        if (pad.ReadOnly) return;
        bool unsure = write.Pending && sending == Sending.Rumble;
        if (write.Finish(100) == IoSlot.StillPending) write.Cancel();
        if (!rumbling && !unsure) return;
        OutputReport.WriteRumble(write.Buffer, pad.Bluetooth, ref sequence, 0, 0);
        if (write.Write(outputLength) && write.Finish(100) == IoSlot.StillPending) write.Cancel();
    }

    public void Dispose()
    {
        write.Dispose();
        read.Dispose();
        command.Dispose();
    }
}
