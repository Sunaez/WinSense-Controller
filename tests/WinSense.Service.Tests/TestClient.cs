using System.IO.Pipes;
using WinSense.Core.Ipc;

namespace WinSense.Service.Tests;

sealed class TestClient : IDisposable
{
    readonly NamedPipeClientStream pipe;
    int id;

    public TestClient(string name)
    {
        // The same limited rights the app will ask for.
        pipe = new NamedPipeClientStream(".", name, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, PipeOptions.Asynchronous,
            System.Security.Principal.TokenImpersonationLevel.Anonymous, HandleInheritability.None);
        pipe.Connect(5000);
    }

    public static CancellationToken Soon(int ms = 5000) => new CancellationTokenSource(ms).Token;

    public async Task SendRawAsync(byte[] bytes) => await pipe.WriteAsync(bytes, Soon());

    /// <summary>Null when the service has closed the connection.</summary>
    public async Task<Response?> ReadAsync(int ms = 5000)
    {
        try { return await Protocol.ReadFrameAsync(pipe, Soon(ms)) is { } body ? Protocol.ParseResponse(body) : null; }
        catch (IOException) { return null; }
    }

    public async Task<Response> AskAsync(RequestType type, Func<Request, Request>? more = null)
    {
        var request = new Request { Id = ++id, Type = type };
        await SendRawAsync(Protocol.Encode(more?.Invoke(request) ?? request));
        while (true)
        {
            Response r = await ReadAsync() ?? throw new IOException("The service closed the connection.");
            if (r.Type == ResponseType.Input) continue;
            Assert.Equal(id, r.Id);
            return r;
        }
    }

    public void Dispose() => pipe.Dispose();
}
