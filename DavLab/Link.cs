using System.Net;
using System.Net.Sockets;

// Loopback-only transport fault injection. TLS terminates at the WebDAV server.
sealed class Link : IDisposable
{
    readonly TcpListener listener;
    readonly CancellationTokenSource stop = new();
    readonly IPEndPoint destination;
    public string Url => "https://" + listener.LocalEndpoint + "/";
    public TaskCompletionSource Held { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public volatile bool Armed;
    public volatile bool Finish;
    public TaskCompletionSource Cut { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    long sent;
    public Link(string address, int port = 0)
    {
        destination = IPEndPoint.Parse(address);
        listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        _ = Listen();
    }
    async Task Listen()
    {
        try
        {
            while (!stop.IsCancellationRequested)
                _ = Relay(await listener.AcceptTcpClientAsync(stop.Token));
        }
        catch (Exception) when (stop.IsCancellationRequested) { }
    }
    async Task Relay(TcpClient client)
    {
        using var inbound = client;
        using var remote = new TcpClient();
        using var registration = stop.Token.Register(() => { client.Dispose(); remote.Dispose(); });
        try
        {
            await remote.ConnectAsync(destination, stop.Token);
            var a = client.GetStream();
            var b = remote.GetStream();
            async Task Upload()
            {
                var buffer = new byte[16384];
                int n;
                while ((n = await a.ReadAsync(buffer, stop.Token)) > 0)
                {
                    await b.WriteAsync(buffer.AsMemory(0, n), stop.Token);
                    if (Armed && Interlocked.Add(ref sent, n) >= 262144)
                    {
                        Held.TrySetResult();
                        await Release.Task.WaitAsync(stop.Token);
                        if (Finish) { Armed = false; continue; }
                        stop.Cancel();
                        Cut.TrySetResult();
                        return;
                    }
                }
            }
            await await Task.WhenAny(Upload(), b.CopyToAsync(a, stop.Token));
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or SocketException or ObjectDisposedException) { }
    }
    public void Dispose()
    {
        stop.Cancel();
        listener.Stop();
    }
}
