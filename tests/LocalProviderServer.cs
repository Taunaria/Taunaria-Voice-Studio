using System.Net;
using System.Net.Sockets;
using System.Text;
using TVS.ElevenLabs;

namespace TVS.Tests;

internal sealed class LocalProviderServer : IAsyncDisposable
{
    internal sealed record Request(string Method, string Path, string Body, bool Authenticated);
    internal sealed record Reply(byte[] Bytes, string Type = "application/json", int Code = 200,
        string ExtraHeaders = "")
    {
        public static Reply Json(string json) => new(Encoding.UTF8.GetBytes(json));
    }

    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    private readonly Task serve;
    private readonly Queue<Reply> replies = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<Request> requests = new();

    internal string FakeKey { get; } = Guid.NewGuid().ToString("N");
    internal int KeyReads { get; private set; }
    internal Request[] Requests => requests.ToArray();
    internal TaskCompletionSource Received { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal Guid Project { get; } = Guid.NewGuid();

    internal LocalProviderServer()
    {
        listener.Start();
        serve = Serve(stop.Token);
    }

    internal ElevenLabsClient Client(TimeSpan? timeout = null, Func<Guid, string>? key = null, BillingContext? billing = null) =>
        new(Project, ((IPEndPoint)listener.LocalEndpoint).Port, key ?? (id =>
        {
            KeyReads++;
            return id == Project ? FakeKey : "";
        }), timeout ?? TimeSpan.FromSeconds(5), billing);

    internal void Enqueue(Reply response) { lock (replies) replies.Enqueue(response); }

    private async Task Serve(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            using var socket = await listener.AcceptTcpClientAsync(token);
            using var stream = socket.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            var first = (await reader.ReadLineAsync(token))!.Split(' ');
            int size = 0;
            bool authenticated = false;
            while (await reader.ReadLineAsync(token) is { Length: > 0 } line)
            {
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    size = int.Parse(line.Split(':')[1]);
                if (line == "xi-api-key: " + FakeKey) authenticated = true;
            }
            // The client's JSON encoder escapes non-ASCII input.
            var body = new char[size];
            if (size > 0 && await reader.ReadBlockAsync(body, token) != size) throw new EndOfStreamException();
            requests.Enqueue(new(first[0], first[1], new string(body), authenticated));
            Received.TrySetResult();

            Reply? reply;
            lock (replies) replies.TryDequeue(out reply);
            if (reply is null)
            {
                await Task.Delay(Timeout.Infinite, token);
                return;
            }
            if (reply.Code == 0) continue; // Request received, connection dropped before a response.
            string header = $"HTTP/1.1 {reply.Code} Test\r\nContent-Type: {reply.Type}\r\n" +
                $"Content-Length: {reply.Bytes.Length}\r\nConnection: close\r\n{reply.ExtraHeaders}\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(header), token);
            await stream.WriteAsync(reply.Bytes, token);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        listener.Stop();
        try { await serve; }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally { stop.Dispose(); }
    }
}
