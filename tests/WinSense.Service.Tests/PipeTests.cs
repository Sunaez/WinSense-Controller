using System.Diagnostics;
using System.Security.AccessControl;
using System.Text;
using WinSense.Core.Ipc;
using WinSense.Service.Ipc;
using WinSense.Service.Windows;

namespace WinSense.Service.Tests;

public sealed class PipeTests : IDisposable
{
    sealed class Handler : IPipeHandler
    {
        public int LiveCalls;
        public volatile bool Moving = true;

        public Task<Response> HandleAsync(Request request) => request.Type switch
        {
            RequestType.GetStatus => Task.FromResult(new Response { Type = ResponseType.Status, Status = new StatusReport { State = ServiceState.Waiting } }),
            RequestType.Reconnect => throw new InvalidOperationException("secret detail"),
            _ => Task.FromResult(new Response { Type = ResponseType.Ok }),
        };

        public LiveInput[] GetLive(uint? clientSession)
        {
            int n = Interlocked.Increment(ref LiveCalls);
            return [new LiveInput { Controller = 1 }, new LiveInput { Controller = 2, Buttons = Moving ? (uint)n : 0 }];
        }
    }

    readonly string name = "winsense-test-" + Guid.NewGuid().ToString("N");
    readonly Handler handler = new();
    readonly FakeLog log = new();
    readonly PipeServer server;

    public PipeTests()
    {
        server = new PipeServer(name, handler, log);
        server.Start();
    }

    public void Dispose() => server.Stop();

    [Fact]
    public async Task Several_apps_can_ask_at_once()
    {
        using TestClient a = new(name), b = new(name);
        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(ServiceState.Waiting, (await a.AskAsync(RequestType.GetStatus)).Status!.State);
            Assert.Equal(ServiceState.Waiting, (await b.AskAsync(RequestType.GetStatus)).Status!.State);
        }
    }

    [Fact]
    public async Task Bad_messages_get_an_error_and_are_cut_off_without_hurting_others()
    {
        using TestClient good = new(name);
        byte[] nonsense = Encoding.UTF8.GetBytes("{\"v\":1,\"type\":\"runProgram\",\"path\":\"cmd.exe\"}");
        using (TestClient bad = new(name))
        {
            await bad.SendRawAsync([.. BitConverter.GetBytes(nonsense.Length), .. nonsense]);
            Assert.Equal(ResponseType.Error, (await bad.ReadAsync())!.Type);
            Assert.Null(await bad.ReadAsync());
        }
        using (TestClient huge = new(name))
        {
            await huge.SendRawAsync([0xFF, 0xFF, 0xFF, 0x7F]);
            Assert.Null(await huge.ReadAsync());
        }
        using (TestClient partial = new(name)) await partial.SendRawAsync([10, 0, 0, 0, 1]);
        Assert.Equal(ResponseType.Status, (await good.AskAsync(RequestType.GetStatus)).Type);
    }

    [Fact]
    public async Task A_flood_of_requests_is_cut_off()
    {
        using TestClient client = new(name);
        byte[] ask = Protocol.Encode(new Request { Id = 1, Type = RequestType.GetStatus });
        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            for (int i = 0; i < 500; i++)
            {
                await client.SendRawAsync(ask);
                if (await client.ReadAsync() is null) throw new IOException();
            }
        });
    }

    [Fact]
    public async Task Failures_inside_the_service_are_reported_without_details()
    {
        using TestClient client = new(name);
        Response r = await client.AskAsync(RequestType.Reconnect);
        Assert.Equal(ResponseType.Error, r.Type);
        Assert.DoesNotContain("secret", r.Error);
        Assert.Equal(ResponseType.Status, (await client.AskAsync(RequestType.GetStatus)).Type);
    }

    [Fact]
    public async Task Live_input_is_limited_to_30_a_second_and_stops_when_asked()
    {
        using TestClient client = new(name);
        await client.AskAsync(RequestType.SubscribeInput, r => r with { Live = true });
        var time = Stopwatch.StartNew();
        int updates = 0;
        while (time.ElapsedMilliseconds < 2000)
            if ((await client.ReadAsync())!.Type == ResponseType.Input) updates++;
        Assert.InRange(updates, 20, 60);

        await client.AskAsync(RequestType.SubscribeInput, r => r with { Live = false });
        int calls = handler.LiveCalls;
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Equal(calls, handler.LiveCalls);
        await client.AskAsync(RequestType.SubscribeInput, r => r with { Live = true }); // and it can start again
        Response live = (await client.ReadAsync())!;
        Assert.Equal((ResponseType.Input, 2), (live.Type, live.Input!.Length)); // both controllers in one message
    }

    [Fact]
    public async Task Live_input_is_only_sent_when_it_changes()
    {
        handler.Moving = false;
        using TestClient client = new(name);
        await client.AskAsync(RequestType.SubscribeInput, r => r with { Live = true });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            for (int i = 0; i < 3; i++) await client.ReadAsync(400);
        });
    }

    [Fact]
    public async Task An_app_that_stops_reading_is_dropped_and_others_carry_on()
    {
        using TestClient stuck = new(name), good = new(name);
        await stuck.AskAsync(RequestType.SubscribeInput, r => r with { Live = true });
        var time = Stopwatch.StartNew();
        while (time.ElapsedMilliseconds < 5000)
        {
            Assert.Equal(ResponseType.Status, (await good.AskAsync(RequestType.GetStatus)).Type);
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }
        int calls = handler.LiveCalls;
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Equal(calls, handler.LiveCalls);
    }

    [Fact]
    public async Task One_session_cannot_take_every_connection()
    {
        var clients = Enumerable.Range(0, 6).Select(_ => new TestClient(name)).ToList();
        foreach (TestClient c in clients) await c.AskAsync(RequestType.GetStatus);
        using TestClient extra = new(name);
        Assert.Null(await extra.ReadAsync());
        clients.ForEach(c => c.Dispose());
        await Task.Delay(300, TestContext.Current.CancellationToken);
        using TestClient later = new(name);
        Assert.Equal(ResponseType.Status, (await later.AskAsync(RequestType.GetStatus)).Type);
    }

    [Fact]
    public void Another_program_cannot_be_mistaken_for_the_service()
    {
        Assert.SkipWhen(TestPc.IsWine, "Wine ignores the flag this relies on. Run it on Windows.");
        var log2 = new FakeLog();
        var second = new PipeServer(name, handler, log2);
        second.Start();
        Assert.True(SpinWait.SpinUntil(() => !log2.Lines.IsEmpty, 3000));
        Assert.Contains("can't connect", log2.Lines.First());
        second.Stop();
    }

    [Fact]
    public void Only_people_signed_in_at_this_pc_may_connect()
    {
        // Network refused; SYSTEM and administrators everything; signed-in people read and write, but not create.
        Assert.Equal("D:(D;;0x1f019f;;;NU)(A;;0x12019b;;;IU)(A;;0x1f019f;;;SY)(A;;0x1f019f;;;BA)",
            PipeListener.Permissions().GetSecurityDescriptorSddlForm(AccessControlSections.Access));
    }

    [Theory]
    [InlineData("a0b1c2d3e4f5", true), InlineData("A0:B1:C2:D3:E4:F5", true), InlineData("a0-b1-c2-d3-e4-f5", true)]
    [InlineData("", false), InlineData("000000000000", false), InlineData("a0b1c2d3e4", false), InlineData("not an addre", false)]
    public void Bluetooth_addresses_are_read_carefully(string serial, bool ok)
    {
        Assert.Equal(ok, BluetoothPower.TryParseAddress(serial, out ulong address));
        if (ok) Assert.Equal(0xA0B1C2D3E4F5UL, address);
    }
}
