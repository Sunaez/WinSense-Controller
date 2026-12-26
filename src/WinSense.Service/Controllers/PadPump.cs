using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Output;
using WinSense.Service.Windows;

namespace WinSense.Service.Controllers;

/// <summary>The settings a running controller needs. Replaced as a whole when something changes.</summary>
sealed record PadOptions(InputProfile Profile, int RumbleStrength, LightBar LightBar, int IdleMinutes)
{
    /// <summary>The controller number to show on the lights. 0 leaves them unchanged.</summary>
    public int Number { get; init; }

    /// <summary>Whether PS and a trigger choose a turbo speed. False also ends any turbo in use.</summary>
    public bool Turbo { get; init; }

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
/// Moves input from the real controller to the virtual one, and rumble back. Everything runs on one thread. Writing to
/// the real one never makes input wait, because Bluetooth can take a long time to accept a report.
/// </summary>
sealed class PadPump : IDisposable
{
    const int WriteTimeoutMs = 500, WriteAttempts = 3, SubmitAttempts = 100;
    const int TestRumbleMs = 600, BusyMs = 10;
    const int BasicRetryMs = 3000, BasicRetries = 5;
    const byte TestRumbleLevel = 180;

    enum Sending { Nothing, Rumble, LightBarRelease, LightBarColour, Number }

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
    PadState raw;
    XboxState last;
    IdleTracker idle;
    bool haveInput, sent;
    int submitFailures, writeFailures, sequence;
    Sending sending;
    long writeDeadline, testUntil, nextIdleCheck;
    byte gameBig, gameSmall;
    bool rumbleDue, releaseDue, colourDue, numberDue, rumbling;
    LightBar light = new();
    int number;
    readonly Turbo turbo = new();
    Turbo.Light turboLight;
    LightBar colour = new(); // what the controller was last told to show
    int basicRetries;
    long nextBasicRetry;

    // The controller can't be asked for its own colour, so blue, which is what it normally shows, stands in for it.
    static readonly LightBar Usual = new() { Change = true, Blue = 64 };
    // Indexed by Turbo.Light. Different in brightness as well as colour, and no strong red.
    static readonly LightBar[] TurboColours =
    [
        Usual, new() { Change = true, Blue = 0 }, new() { Change = true, Green = 160, Blue = 0 },
        new() { Change = true, Red = 200, Green = 110, Blue = 0 }, new() { Change = true, Red = 110, Blue = 200 },
        new() { Change = true, Red = 130, Green = 130, Blue = 130 },
    ];

    // A DualShock 4 has no number lights, so it gets the colours a PS4 uses for players 1 to 4, not too bright.
    static readonly LightBar[] NumberColours =
    [
        new() { Change = true, Blue = 64 }, new() { Change = true, Red = 64, Blue = 0 },
        new() { Change = true, Green = 64, Blue = 0 }, new() { Change = true, Red = 64, Blue = 48 },
    ];

    /// <param name="turnOffPad">Switches a Bluetooth controller off. Returns false if that isn't possible.</param>
    public PadPump(OpenPad pad, IVirtualController xbox, WaitHandle stop, PadOptions options, Func<bool> turnOffPad)
    {
        this.pad = pad;
        this.xbox = xbox;
        this.stop = stop;
        this.options = options;
        this.turnOffPad = turnOffPad;
        report = new byte[pad.InputLength];
        outputLength = OutputReport.Length(pad.Model, pad.OutputLength, pad.Bluetooth);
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
    public PadState Live
    {
        get
        {
            ulong axes = (ulong)Interlocked.Read(ref liveAxes);
            return new PadState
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
        ApplyLights(first: true);

        WaitHandle[] inputOnly = [stop, read.Done, command, write.Done];
        WaitHandle[] withRumble = [stop, read.Done, command, write.Done, xbox.RumbleChanged];
        WaitHandle[] waits = xbox.RumbleAvailable ? withRumble : inputOnly;

        if (!read.Read()) return PumpEnd.Disconnected;
        SendNext(Environment.TickCount64);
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
            if (which == WaitHandle.WaitTimeout && turbo.Busy && haveInput) Submit();
            UpdateTurboLight();
            SendNext(now);
            if (now >= nextIdleCheck) CheckIdle(now);
        }
    }

    // How long the thread may sleep if nothing happens.
    int NextTimeout(long now)
    {
        // Reports normally arrive far more often than this. It only matters if the controller goes quiet.
        long next = turbo.Busy ? now + BusyMs : long.MaxValue;
        if (write.Pending) next = Math.Min(next, writeDeadline);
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

        if (!ReportParser.TryParse(report.AsSpan(0, count), pad.Model, pad.Bluetooth, out PadState state, out Battery level)) return true;
        state.KeepTouchpadSide(raw);
        raw = state;
        haveInput = true;
        Submit();
        if (pad.Bluetooth && report[0] == 0x01) AskForFullReports(now);

        idle.Update(state, now);
        Volatile.Write(ref battery, (int)level.State << 8 | level.Percent);
        Interlocked.Exchange(ref liveButtons, state.Buttons);
        Interlocked.Exchange(ref liveAxes, state.LeftX | (long)state.LeftY << 8 | (long)state.RightX << 16 | (long)state.RightY << 24
            | (long)state.LeftTrigger << 32 | (long)state.RightTrigger << 40);
        return true;
    }

    void Submit()
    {
        PadOptions use = options;
        XboxState now;
        if (use.Turbo)
        {
            long time = Steady;
            PadState state = raw;
            turbo.Before(ref state, time);
            now = use.Profile.Map(state);
            turbo.After(ref now, time);
        }
        else
        {
            turbo.Reset();
            now = use.Profile.Map(raw);
        }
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

    // Finer than Environment.TickCount64, which moves in steps of about 16 ms and is too coarse for 20 presses a second.
    static long Steady => System.Diagnostics.Stopwatch.GetTimestamp() / (System.Diagnostics.Stopwatch.Frequency / 1000);

    // The basic report has no battery level and only comes when the first request for full ones got lost.
    // Asking can take a moment over Bluetooth, so it happens in the background.
    void AskForFullReports(long now)
    {
        if (pad.AskForFullReports is not { } ask || basicRetries >= BasicRetries || now < nextBasicRetry) return;
        nextBasicRetry = now + BasicRetryMs;
        if (basicRetries++ == 0) nextBasicRetry = now + 1000; // the first full reports may already be on their way
        else ThreadPool.UnsafeQueueUserWorkItem(_ => { try { ask(); } catch (ObjectDisposedException) { } }, null);
    }

    void UpdateTurboLight()
    {
        Turbo.Light now = turbo.LightAt(Steady);
        if (now == turboLight) return;
        turboLight = now;
        if (!pad.ReadOnly) SetColour();
    }

    // The turbo flashes come first, then the colour that was asked for. Without either, the controller's usual one.
    void SetColour()
    {
        LightBar next = turboLight != Turbo.Light.Normal ? TurboColours[(int)turboLight] : light.Change ? light : Usual;
        releaseDue |= !colour.Change && pad.Model != PadModel.DualShock4;
        colour = next;
        colourDue = true;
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
        ApplyLights(first: false);
    }

    void ApplyLights(bool first)
    {
        PadOptions now = options;
        bool ds4 = pad.Model == PadModel.DualShock4;
        if (now.Number != number)
        {
            number = now.Number;
            numberDue = number != 0 && !ds4;
        }
        // On a DualShock 4 a colour the user chose matters more than the number.
        LightBar wanted = ds4 && number != 0 && !now.LightBar.Change ? NumberColours[(number - 1) & 3] : now.LightBar;
        if (!first && wanted == light) return;
        // Once "leave unchanged" is chosen, the controller sets its own colour again the next time it connects.
        light = wanted;
        if (wanted.Change) SetColour();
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
            OutputReport.WriteRumble(buffer, pad.Model, pad.Bluetooth, ref sequence, big, small);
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
            OutputReport.WriteLightBar(buffer, pad.Model, pad.Bluetooth, ref sequence, OutputReport.Scale(colour.Red, colour.Brightness),
                OutputReport.Scale(colour.Green, colour.Brightness), OutputReport.Scale(colour.Blue, colour.Brightness));
        }
        else if (numberDue)
        {
            numberDue = false;
            sending = Sending.Number;
            OutputReport.WriteNumber(buffer, pad.Bluetooth, ref sequence, number);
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
        if (what == Sending.Number) numberDue = number != 0;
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
        OutputReport.WriteRumble(write.Buffer, pad.Model, pad.Bluetooth, ref sequence, 0, 0);
        if (write.Write(outputLength) && write.Finish(100) == IoSlot.StillPending) write.Cancel();
    }

    public void Dispose()
    {
        write.Dispose();
        read.Dispose();
        command.Dispose();
    }
}
