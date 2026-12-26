using System.ComponentModel;
using System.IO.Pipes;
using WinSense.Core.Ipc;
using WinSense.Core.Logging;

namespace WinSense.Service.Ipc;

/// <summary>What the pipe can ask of the service.</summary>
interface IPipeHandler
{
    /// <summary>Answers a request that has already been checked. The Id is filled in by the caller.</summary>
    Task<Response> HandleAsync(Request request);

    /// <summary>Null when there is nothing to show, or when this client must not see it.</summary>
    LiveInput? GetLive(int controller, uint? clientSession);
}

/// <summary>
/// Talks to the app. Every client is untrusted: messages are size-limited and fully checked, and a client that stops
/// reading or misbehaves is dropped. Nothing here can hold up controller input.
/// </summary>
sealed class PipeServer(string name, IPipeHandler handler, ILog log)
{
    const int SendTimeoutMs = 2000, LiveIntervalMs = 35, RetryMs = 10_000;
    const int MaxRequestsPerSecond = 50, MaxPerSession = 6;

    readonly CancellationTokenSource stopping = new();
    readonly Dictionary<uint, int> perSession = [];
    Task accepting = Task.CompletedTask;

    public void Start() => accepting = Task.Run(AcceptAsync);

    public void Stop()
    {
        stopping.Cancel();
        accepting.Wait(3000);
    }

    async Task AcceptAsync()
    {
        CancellationToken cancel = stopping.Token;
        NamedPipeServerStream? listening = null;
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                try
                {
                    listening ??= PipeListener.Create(name, first: true);
                    await listening.WaitForConnectionAsync(cancel).ConfigureAwait(false);
                    NamedPipeServerStream connected = listening;
                    listening = null;
                    // Have the next one ready before serving this one, so the name is never free for another program to take.
                    try { listening = await NextAsync(cancel).ConfigureAwait(false); }
                    finally { _ = ServeAsync(connected, cancel); }
                }
                catch (Exception e) when (e is IOException or Win32Exception)
                {
                    listening?.Dispose();
                    listening = null;
                    log.Error($"The app can't connect to the service at the moment (error {(e as Win32Exception)?.NativeErrorCode ?? e.HResult & 0xFFFF}). The controller isn't affected.");
                    await Task.Delay(RetryMs, cancel).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) { }
        finally { listening?.Dispose(); }
    }

    async Task<NamedPipeServerStream> NextAsync(CancellationToken cancel)
    {
        const int allInUse = 231;
        while (true)
        {
            try { return PipeListener.Create(name, first: false); }
            catch (Win32Exception e) when (e.NativeErrorCode == allInUse) { await Task.Delay(200, cancel).ConfigureAwait(false); }
        }
    }

    async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken cancel)
    {
        uint? session = PipeListener.ClientSession(pipe);
        uint key = session ?? uint.MaxValue;
        bool counted = false;
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var client = new Client(pipe, ended.Token);
        Task live = Task.CompletedTask;
        try
        {
            lock (perSession)
            {
                int now = perSession.GetValueOrDefault(key);
                if (now >= MaxPerSession) return;
                perSession[key] = now + 1;
                counted = true;
            }

            long second = 0;
            int requests = 0;
            while (await Protocol.ReadFrameAsync(pipe, ended.Token).ConfigureAwait(false) is { } body)
            {
                if (Environment.TickCount64 / 1000 is var t && t != second) (second, requests) = (t, 0);
                if (++requests > MaxRequestsPerSecond) return;

                if (Protocol.ParseRequest(body, out string error) is not { } request)
                {
                    await client.SendAsync(new Response { Type = ResponseType.Error, Error = error }).ConfigureAwait(false);
                    return; // our own app never sends these
                }

                Response response;
                if (request.Type == RequestType.SubscribeInput)
                {
                    client.Watching = request.Controller!.Value;
                    if (client.Watching == 0) await live.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    else if (live.IsCompleted) live = LiveAsync(client, session, ended);
                    response = new Response { Type = ResponseType.Ok };
                }
                else
                {
                    response = await HandleAsync(request).ConfigureAwait(false);
                }
                await client.SendAsync(response with { Id = request.Id }).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is IOException or ProtocolException or OperationCanceledException or ObjectDisposedException) { }
        catch (Exception e) { log.Error("Problem while talking to the app: " + e.Message); }
        finally
        {
            ended.Cancel();
            await live.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (counted) lock (perSession) perSession[key]--;
            await pipe.DisposeAsync().ConfigureAwait(false);
        }
    }

    async Task<Response> HandleAsync(Request request)
    {
        try { return await handler.HandleAsync(request).ConfigureAwait(false); }
        catch (Exception e)
        {
            log.Error($"Problem while answering the app: {e.Message}");
            return new Response { Type = ResponseType.Error, Error = "The service couldn't do that. The log has the details." };
        }
    }

    // At most 30 updates a second, and only when something has changed.
    async Task LiveAsync(Client client, uint? session, CancellationTokenSource connection)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(LiveIntervalMs));
            LiveInput? last = null;
            while (client.Watching is var controller && controller != 0)
            {
                // Controller 0 tells the app that there is nothing to show right now.
                LiveInput now = handler.GetLive(controller, session) ?? new LiveInput();
                if (now != last) await client.SendAsync(new Response { Type = ResponseType.Input, Input = now }).ConfigureAwait(false);
                last = now;
                await timer.WaitForNextTickAsync(connection.Token).ConfigureAwait(false);
            }
        }
        catch
        {
            await connection.CancelAsync().ConfigureAwait(false); // the client went away or stopped reading
            throw;
        }
    }

    sealed class Client(NamedPipeServerStream pipe, CancellationToken ended)
    {
        readonly SemaphoreSlim sending = new(1);
        volatile int watching;

        /// <summary>The controller shown live, or 0.</summary>
        public int Watching { get => watching; set => watching = value; }

        /// <summary>Gives up on, and thereby ends, a client that isn't reading.</summary>
        public async Task SendAsync(Response response)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ended);
            timeout.CancelAfter(SendTimeoutMs);
            await sending.WaitAsync(timeout.Token).ConfigureAwait(false);
            try { await pipe.WriteAsync(Protocol.Encode(response), timeout.Token).ConfigureAwait(false); }
            finally { sending.Release(); }
        }
    }
}
