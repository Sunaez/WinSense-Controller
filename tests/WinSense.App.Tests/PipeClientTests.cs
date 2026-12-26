using System.IO.Pipes;
using WinSense.Core.Ipc;
using Xunit;

namespace WinSense.App.Tests;

public class PipeClientTests
{
    readonly string name = "winsense-" + Guid.NewGuid().ToString("N");

    // Serves one connection: answers everything, sends live input when watched, and hangs up after `answers`.
    async Task<List<Request>> Serve(int answers)
    {
        var got = new List<Request>();
        using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await pipe.WaitForConnectionAsync();
        while (got.Count < answers && await Protocol.ReadFrameAsync(pipe, default) is { } body)
        {
            Request r = Protocol.ParseRequest(body, out string error) ?? throw new InvalidOperationException(error);
            got.Add(r);
            if (r.Type == RequestType.SubscribeInput) await pipe.WriteAsync(Protocol.Encode(new Response { Type = ResponseType.Input, Input = [new LiveInput { Controller = 1 }, new LiveInput { Controller = 2 }] }));
            await pipe.WriteAsync(Protocol.Encode(r.Type == RequestType.Reconnect
                ? new Response { Id = r.Id, Type = ResponseType.Error, Error = "No." }
                : new Response { Id = r.Id, Type = ResponseType.Status, Status = new StatusReport { State = ServiceState.Waiting } }));
        }
        await Task.Delay(200);
        return got;
    }

    [Fact]
    public async Task It_talks_recovers_after_a_restart_and_keeps_watching()
    {
        int live = 0;
        var client = new PipeClient(name);
        client.Input += i => { if (i is [_, { Controller: 2 }]) Interlocked.Increment(ref live); };

        Task<List<Request>> first = Serve(3);
        Response[] both = await Task.WhenAll(client.AskAsync(new Request { Type = RequestType.GetStatus }), client.AskAsync(new Request { Type = RequestType.SubscribeInput, Live = true }));
        Assert.Equal(ServiceState.Waiting, both[0].Status!.State);
        var refused = await Assert.ThrowsAsync<ProtocolException>(() => client.AskAsync(new Request { Type = RequestType.Reconnect }));
        Assert.Equal("No.", refused.Message);
        await first;

        await Task.Delay(200);
        await Assert.ThrowsAsync<ServiceUnavailableException>(() => client.AskAsync(new Request { Type = RequestType.GetStatus }));
        Task<List<Request>> second = Serve(2);
        await client.AskAsync(new Request { Type = RequestType.GetStatus });
        Assert.Contains(await second, r => r is { Type: RequestType.SubscribeInput, Live: true });
        Assert.Equal(2, live);
    }
}
