using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using WinSense.Core.Ipc;

namespace WinSense.App;

/// <summary>The service can't be reached at all, as opposed to refusing something.</summary>
sealed class ServiceUnavailableException() : Exception("The background service isn't running.");

interface IServiceClient
{
    /// <exception cref="ServiceUnavailableException">There is no answer.</exception>
    /// <exception cref="ProtocolException">The service refused, with the reason in plain words.</exception>
    Task<Response> AskAsync(Request request);

    /// <summary>Live input of every controller while it is asked for. Raised on any thread. Empty means there is nothing to show.</summary>
    event Action<LiveInput[]>? Input;
}

/// <summary>One connection to the service, opened when needed and opened again after a failure.</summary>
sealed class PipeClient(string pipeName = Protocol.PipeName) : IServiceClient
{
    const int ConnectMs = 700, AnswerMs = 15_000;

    readonly SemaphoreSlim gate = new(1);
    Connection? connection;
    int lastId;
    bool watching;

    public event Action<LiveInput[]>? Input;

    public async Task<Response> AskAsync(Request request)
    {
        bool subscribing = request.Type == RequestType.SubscribeInput;
        if (subscribing) watching = false; // so a new connection doesn't ask for it a second time
        Connection link = await ConnectAsync().ConfigureAwait(false);
        Response answer = await link.AskAsync(request with { Id = Interlocked.Increment(ref lastId) }).ConfigureAwait(false);
        if (subscribing && answer.Type != ResponseType.Error) watching = request.Live ?? false;
        return answer.Type == ResponseType.Error ? throw new ProtocolException(answer.Error ?? "The service couldn't do that.") : answer;
    }

    async Task<Connection> ConnectAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (connection is { Ended: false }) return connection;
            var pipe = new NamedPipeClientStream(".", pipeName, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize,
                PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous, HandleInheritability.None);
            try { await pipe.ConnectAsync(ConnectMs).ConfigureAwait(false); }
            catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                throw new ServiceUnavailableException();
            }
            connection = new Connection(pipe, input => Input?.Invoke(input));
            // The service restarted while the Controllers page was open.
            if (watching) _ = connection.AskAsync(new Request { Type = RequestType.SubscribeInput, Live = true, Id = Interlocked.Increment(ref lastId) })
                .ContinueWith(t => t.Exception, TaskScheduler.Default);
            return connection;
        }
        finally { gate.Release(); }
    }

    sealed class Connection
    {
        readonly NamedPipeClientStream pipe;
        readonly Action<LiveInput[]> input;
        readonly SemaphoreSlim sending = new(1);
        readonly ConcurrentDictionary<int, TaskCompletionSource<Response>> waiting = new();
        volatile bool ended;

        public bool Ended => ended;

        public Connection(NamedPipeClientStream pipe, Action<LiveInput[]> input)
        {
            (this.pipe, this.input) = (pipe, input);
            _ = ReadAsync();
        }

        public async Task<Response> AskAsync(Request request)
        {
            var answer = new TaskCompletionSource<Response>(TaskCreationOptions.RunContinuationsAsynchronously);
            waiting[request.Id] = answer;
            if (ended) End(); // it may have ended before the line above
            try
            {
                using var timeout = new CancellationTokenSource(AnswerMs);
                await sending.WaitAsync(timeout.Token).ConfigureAwait(false);
                try { await pipe.WriteAsync(Protocol.Encode(request), timeout.Token).ConfigureAwait(false); }
                finally { sending.Release(); }
                return await answer.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or InvalidOperationException)
            {
                End();
                throw new ServiceUnavailableException();
            }
            finally { waiting.TryRemove(request.Id, out _); }
        }

        async Task ReadAsync()
        {
            try
            {
                while (await Protocol.ReadFrameAsync(pipe, default).ConfigureAwait(false) is { } body)
                {
                    Response response = Protocol.ParseResponse(body);
                    if (response is { Type: ResponseType.Input, Input: { } live }) input(live);
                    else if (waiting.TryRemove(response.Id, out var answer)) answer.TrySetResult(response);
                }
            }
            catch (Exception e) when (e is IOException or ProtocolException or ObjectDisposedException or InvalidOperationException or OperationCanceledException) { }
            End();
        }

        void End()
        {
            ended = true;
            pipe.Dispose();
            foreach (var answer in waiting.Values) answer.TrySetException(new ServiceUnavailableException());
        }
    }
}
