using System.Diagnostics;
using WinSense.Core.Config;
using WinSense.Core.Input;
using WinSense.Core.Output;
using WinSense.Service.Controllers;
using WinSense.Tests;

namespace WinSense.Service.Tests;

public sealed class PumpTests : IDisposable
{
    readonly ManualResetEvent stop = new(false);
    readonly FakeXbox xbox = new();
    readonly List<IDisposable> cleanup = [];
    PadPump pump = null!;
    Task<PumpEnd> running = null!;

    FakePad Start(bool bluetooth = false, bool listen = true, PadOptions? options = null, PadModel model = PadModel.DualSense)
    {
        var pad = new FakePad(bluetooth, listen, model);
        OpenPad opened = pad.Open();
        pump = new PadPump(opened, xbox, stop, options ?? PadOptions.Default, () => false);
        running = Task.Factory.StartNew(pump.Run, TaskCreationOptions.LongRunning);
        cleanup.AddRange([pad, opened]);
        return pad;
    }

    PumpEnd Stop()
    {
        stop.Set();
        Assert.True(running.Wait(3000), "The pump didn't stop.");
        return running.Result;
    }

    public void Dispose()
    {
        stop.Set();
        try { running?.Wait(3000); } catch (AggregateException) { }
        pump?.Dispose();
        cleanup.ForEach(d => d.Dispose());
    }

    [Theory]
    [InlineData(Kind.Usb), InlineData(Kind.Bluetooth), InlineData(Kind.BluetoothBasic)]
    [InlineData(Kind.Ds4Usb), InlineData(Kind.Ds4Bluetooth), InlineData(Kind.Ds4Basic)]
    public void Input_reaches_the_virtual_controller_and_repeats_are_not_sent(Kind kind)
    {
        FakePad pad = Start(Reports.IsBluetooth(kind), model: Reports.Model(kind));
        byte[] cross = Reports.Make(kind, lx: 200, a: 0x28);
        for (int i = 0; i < 5; i++) pad.Send(cross);
        pad.Send(Reports.Make(kind));

        XboxState first = xbox.Next();
        Assert.Equal((0x1000, 200 * 257 - 32768), (first.Buttons, first.LeftX));
        Assert.Equal(0, xbox.Next().Buttons);
        Assert.True(xbox.NothingMore());
        Assert.Equal(PumpEnd.Stopped, Stop());
    }

    [Fact]
    public void A_controller_that_goes_away_ends_the_pump()
    {
        FakePad pad = Start();
        pad.Send(Reports.Make(Kind.Usb));
        xbox.Next();
        pad.Dispose();
        Assert.True(running.Wait(3000));
        Assert.Equal(PumpEnd.Disconnected, running.Result);
    }

    [Theory]
    [InlineData(false), InlineData(true)]
    public void Rumble_reaches_the_controller_and_is_switched_off_at_the_end(bool bluetooth)
    {
        FakePad pad = Start(bluetooth);
        int length = bluetooth ? 547 : 48, at = bluetooth ? 3 : 1;
        xbox.GameRumbles(200, 100);
        byte[] on = pad.NextWritten()!;
        Assert.Equal(length, on.Length);
        Assert.Equal((3, 100, 200), (on[at], on[at + 2], on[at + 3]));
        if (bluetooth) Assert.Equal(Prototype.Crc(on, 74), BitConverter.ToUInt32(on, 74));

        xbox.GameRumbles(0, 0);
        byte[] off = pad.NextWritten()!;
        Assert.Equal((0, 0), (off[at + 2], off[at + 3]));

        xbox.GameRumbles(50, 50);
        Assert.NotNull(pad.NextWritten());
        Stop();
        byte[] last = pad.NextWritten()!;
        Assert.Equal((3, 0, 0), (last[at], last[at + 2], last[at + 3]));
    }

    [Fact]
    public void Nothing_is_written_to_the_controller_with_the_default_settings()
    {
        FakePad pad = Start(bluetooth: true);
        pad.Send(Reports.Make(Kind.Bluetooth));
        xbox.Next();
        Stop();
        Assert.Null(pad.NextWritten(200));
    }

    [Fact]
    public void Input_keeps_flowing_while_the_controller_does_not_accept_rumble()
    {
        FakePad pad = Start(listen: false);
        for (int i = 0; i < 4; i++) xbox.GameRumbles((byte)(100 + i), 0); // the first write now hangs
        var time = Stopwatch.StartNew();
        for (int i = 0; i < 50; i++)
        {
            pad.Send(Reports.Make(Kind.Usb, lx: (byte)(i * 5)));
            Assert.Equal(i * 5 * 257 - 32768, xbox.Next().LeftX);
        }
        Assert.InRange(time.ElapsedMilliseconds, 0, 450); // the prototype would wait 100 ms for each write
        Assert.Equal(PumpEnd.Stopped, Stop());
    }

    [Fact]
    public void Rumble_strength_and_test_rumble()
    {
        FakePad pad = Start(options: PadOptions.Default with { RumbleStrength = 50 });
        xbox.GameRumbles(200, 100);
        byte[] on = pad.NextWritten()!;
        Assert.Equal((50, 100), (on[3], on[4]));

        pump.TestRumble();
        on = pad.NextWritten()!;
        Assert.Equal((90, 90), (on[3], on[4]));
        on = pad.NextWritten()!; // ends by itself and goes back to what the game wanted
        Assert.Equal((50, 100), (on[3], on[4]));
    }

    [Fact]
    public void The_virtual_controller_may_refuse_input_for_a_moment()
    {
        FakePad pad = Start();
        xbox.FailNext = 5;
        byte[] report = Reports.Make(Kind.Usb, a: 0x28);
        for (int i = 0; i < 6; i++) pad.Send(report); // the same report must be sent again until it is accepted
        Assert.Equal(0x1000, xbox.Next().Buttons);
        Stop();
    }

    [Fact]
    public void A_virtual_controller_that_stays_broken_is_an_error()
    {
        FakePad pad = Start();
        xbox.FailNext = int.MaxValue;
        _ = Task.Run(() => { try { while (true) pad.Send(Reports.Make(Kind.Usb)); } catch (Exception) { } }, TestContext.Current.CancellationToken);
        var e = Assert.Throws<AggregateException>(() => running.Wait(10_000));
        Assert.Contains("stopped responding", e.InnerException!.Message);
    }

    [Fact]
    public void A_new_layout_applies_at_once_even_to_a_held_button()
    {
        FakePad pad = Start();
        pad.Send(Reports.Make(Kind.Usb, a: 0x28));
        Assert.Equal(0x1000, xbox.Next().Buttons);

        var buttons = Settings.StandardButtons();
        buttons[PadButton.Cross] = XboxButton.B;
        pump.SetOptions(PadOptions.Default with { Profile = new InputProfile(new Settings { Buttons = buttons }) });
        Assert.Equal(0x2000, xbox.Next().Buttons);
        pump.SetOptions(PadOptions.Default);
        Assert.Equal(0x1000, xbox.Next().Buttons);
    }

    [Fact]
    public void Light_bar_is_released_once_and_then_set()
    {
        FakePad pad = Start();
        pump.SetOptions(PadOptions.Default with { LightBar = new LightBar { Change = true, Red = 200, Green = 100, Blue = 0, Brightness = 50 } });
        byte[] release = pad.NextWritten()!, colour = pad.NextWritten()!;
        Assert.Equal((0x02, 0x02), (release[1 + 38], release[1 + 41]));
        Assert.Equal((0x04, 100, 50, 0), (colour[2], colour[45], colour[46], colour[47]));

        pump.SetOptions(PadOptions.Default with { LightBar = new LightBar { Change = true, Red = 1, Green = 2, Blue = 3 } });
        colour = pad.NextWritten()!;
        Assert.Equal((0x04, 1, 2, 3), (colour[2], colour[45], colour[46], colour[47]));
        Assert.Null(pad.NextWritten(200));
    }

    [Fact]
    public void Live_view_and_battery_follow_the_input()
    {
        FakePad pad = Start(bluetooth: true);
        pad.Send(Reports.Make(Kind.Bluetooth, lx: 1, ly: 2, rx: 3, ry: 4, l2: 5, r2: 250, a: 0x28, battery: 0x17));
        xbox.Next();
        Assert.True(SpinWait.SpinUntil(() => pump.Live.RightTrigger == 250, 1000));
        PadState live = pump.Live;
        Assert.Equal((1, 2, 3, 4, 5), (live.LeftX, live.LeftY, live.RightX, live.RightY, live.LeftTrigger));
        Assert.True(live.IsPressed(PadButton.Cross));
        Assert.Equal(new Battery(BatteryState.Charging, 75), pump.Battery);
    }

    [Theory]
    [InlineData(false), InlineData(true)]
    public void The_input_loop_allocates_nothing(bool turbo)
    {
        FakePad pad = Start(options: PadOptions.Default with { Turbo = turbo });
        xbox.Quiet = true;
        void SendMany(int from, int count)
        {
            for (int i = 0; i < count; i++) pad.Send(Reports.Make(Kind.Usb, lx: (byte)i, a: (byte)(i % 9)));
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref xbox.Submits) == from + count, 5000));
        }
        SendMany(0, 200); // warm up
        long before = xbox.AllocatedAtLastSubmit;
        SendMany(200, 2000);
        Assert.InRange(xbox.AllocatedAtLastSubmit - before, 0, 2000); // under a byte per report: only the runtime's own noise
    }

    [Fact]
    public void Driver_messages_are_byte_for_byte_the_prototypes()
    {
        // The prototype builds these with BitConverter; this is the same sequence written out.
        static byte[] Packet(int size, int second) => [.. BitConverter.GetBytes(size), .. BitConverter.GetBytes(second), .. new byte[size - 8]];
        byte[] actual = new byte[64];
        Array.Fill(actual, (byte)0xEE);

        Assert.Equal(8, ViGEmController.Packets.Simple(actual, 1));
        Assert.Equal(Packet(8, 1), actual[..8]);

        byte[] plug = Packet(16, 3);
        (plug[12], plug[13], plug[14], plug[15]) = (0x5E, 0x04, 0x8E, 0x02);
        Assert.Equal(16, ViGEmController.Packets.PlugIn(actual, 3));
        Assert.Equal(plug, actual[..16]);

        var s = new XboxState { Buttons = 0xF3A1, LeftTrigger = 7, RightTrigger = 9, LeftX = -32768, LeftY = 32767, RightX = -2, RightY = 300 };
        byte[] submit = [.. Packet(20, 2)[..8], .. BitConverter.GetBytes(s.Buttons), 7, 9, .. BitConverter.GetBytes(s.LeftX), .. BitConverter.GetBytes(s.LeftY),
            .. BitConverter.GetBytes(s.RightX), .. BitConverter.GetBytes(s.RightY)];
        Assert.Equal(20, ViGEmController.Packets.Submit(actual, 2, s));
        Assert.Equal(submit, actual[..20]);

        Assert.Equal(12, ViGEmController.Packets.Notify(actual, 2));
        Assert.Equal(Packet(12, 2), actual[..12]);
    }

    [Theory]
    [InlineData(false), InlineData(true)]
    public void A_dualshock_4_rumbles_and_stops_at_the_end(bool bluetooth)
    {
        FakePad pad = Start(bluetooth, model: PadModel.DualShock4);
        int length = bluetooth ? 547 : 32, at = bluetooth ? 3 : 1;
        xbox.GameRumbles(200, 100);
        byte[] on = pad.NextWritten()!;
        Assert.Equal((length, 0x01, 100, 200), (on.Length, on[at], on[at + 3], on[at + 4]));
        Stop();
        byte[] last = pad.NextWritten()!;
        Assert.Equal((0x01, 0, 0), (last[at], last[at + 3], last[at + 4]));
        Assert.Null(pad.NextWritten(200));
    }

    [Fact]
    public void A_number_is_shown_on_the_small_lights_and_then_left_alone()
    {
        FakePad pad = Start(options: PadOptions.Default with { Number = 2 });
        byte[] lights = pad.NextWritten()!;
        Assert.Equal((0x10, 0b01010), (lights[2], lights[1 + 43]));
        pump.SetOptions(PadOptions.Default with { Number = 2, RumbleStrength = 50 });
        pump.SetOptions(PadOptions.Default);
        Assert.Null(pad.NextWritten(200));
        pump.SetOptions(PadOptions.Default with { Number = 1 });
        Assert.Equal(0b00100, pad.NextWritten()![1 + 43]);
    }

    [Fact]
    public void A_dualshock_4_shows_its_number_as_a_colour_unless_one_was_chosen()
    {
        FakePad pad = Start(options: PadOptions.Default with { Number = 2 }, model: PadModel.DualShock4);
        Assert.Equal([0x02, 0, 0, 0, 0, 64, 0, 0], pad.NextWritten()![1..9]);
        var own = new LightBar { Change = true, Red = 1, Green = 2, Blue = 3 };
        pump.SetOptions(PadOptions.Default with { Number = 2, LightBar = own });
        Assert.Equal([0x02, 0, 0, 0, 0, 1, 2, 3], pad.NextWritten()![1..9]);
        pump.SetOptions(PadOptions.Default with { Number = 3, LightBar = own });
        Assert.Null(pad.NextWritten(200));
    }

    static (byte, byte, byte) Colour(byte[]? report) => report is null ? default : (report[1 + 44], report[1 + 45], report[1 + 46]);

    [Fact]
    public void Turbo_is_chosen_with_ps_and_a_trigger_flashes_and_pulses_the_trigger()
    {
        FakePad pad = Start(options: PadOptions.Default with { Turbo = true });
        pad.Send(Reports.Make(Kind.Usb));
        xbox.Next();
        pad.Send(Reports.Make(Kind.Usb, c: 0x01));
        pad.Send(Reports.Make(Kind.Usb, c: 0x01, r2: 255));
        pad.Send(Reports.Make(Kind.Usb));

        byte[] release = pad.NextWritten()!;
        Assert.Equal((0x02, 0x02), (release[1 + 38], release[1 + 41]));
        Assert.Equal((153, 0, 76), Colour(pad.NextWritten())); // one pink flash, then dark, then the usual blue
        Assert.Equal((0, 0, 0), Colour(pad.NextWritten()));
        Assert.Equal((0, 0, 64), Colour(pad.NextWritten()));
        Assert.Null(pad.NextWritten(300));
        Assert.True(xbox.NothingMore(0));                      // the game saw none of it

        // Only one report, so this also shows that the pulses don't depend on more of them.
        pad.Send(Reports.Make(Kind.Usb, r2: 255));
        var time = Stopwatch.StartNew();
        for (int i = 0; i < 16; i++) Assert.Equal(i % 2 == 0 ? 255 : 0, xbox.Next().RightTrigger);
        Assert.InRange(time.ElapsedMilliseconds, 850, 1100);   // the 16th change is due after 938 ms
        Assert.Equal((153, 0, 76), Colour(pad.NextWritten()));

        pump.SetOptions(PadOptions.Default);                   // as when the PC is locked
        Assert.Equal(255, LastSubmitted().RightTrigger);
        Assert.True(xbox.NothingMore(300));
        (byte, byte, byte) last = default;
        while (pad.NextWritten(700) is { } r) last = Colour(r);
        Assert.Equal((0, 0, 64), last);
    }

    XboxState LastSubmitted()
    {
        XboxState s = xbox.Next();
        Thread.Sleep(100);
        while (!xbox.NothingMore(0)) { }
        return s with { RightTrigger = xbox.Last.RightTrigger };
    }

    [Fact]
    public void After_turbo_a_chosen_colour_comes_back()
    {
        var own = new LightBar { Change = true, Red = 0, Green = 255, Blue = 0 };
        FakePad pad = Start(options: PadOptions.Default with { Turbo = true, LightBar = own }, model: PadModel.DualShock4);
        (byte, byte, byte) Next() => pad.NextWritten() is { } r ? (r[6], r[7], r[8]) : default;
        Assert.Equal((0, 255, 0), Next());
        pad.Send(Reports.Make(Kind.Ds4Usb));
        pad.Send(Reports.Make(Kind.Ds4Usb, c: 0x01));
        pad.Send(Reports.Make(Kind.Ds4Usb, c: 0x01, l2: 255));
        pad.Send(Reports.Make(Kind.Ds4Usb));
        Assert.Equal((0, 128, 255), Next());                   // a quarter of the way round from green
        Assert.Equal((0, 0, 0), Next());
        Assert.Equal((0, 255, 0), Next());

        // Three more steps end at off: that is the chosen colour, with no flash of its own.
        for (int i = 0; i < 3; i++)
        {
            pad.Send(Reports.Make(Kind.Ds4Usb, c: 0x01));
            pad.Send(Reports.Make(Kind.Ds4Usb, c: 0x01, l2: 255));
        }
        pad.Send(Reports.Make(Kind.Ds4Usb));
        (byte, byte, byte) last = (0, 255, 0);
        while (pad.NextWritten(700) is { } r) last = (r[6], r[7], r[8]);
        Assert.Equal((0, 255, 0), last);
    }

    [Theory]
    [InlineData(Kind.BluetoothBasic, true), InlineData(Kind.Ds4Basic, true), InlineData(Kind.Bluetooth, false), InlineData(Kind.Usb, false)]
    public void Full_reports_are_asked_for_again_when_only_basic_ones_come(Kind kind, bool asks)
    {
        FakePad pad = Start(Reports.IsBluetooth(kind), model: Reports.Model(kind));
        var time = Stopwatch.StartNew();
        while (time.ElapsedMilliseconds < 1500)
        {
            pad.Send(Reports.Make(kind));
            Thread.Sleep(20);
        }
        Assert.Equal(asks ? 1 : 0, Volatile.Read(ref pad.Asked));
    }
}
