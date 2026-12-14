using System.Net;
using System.Net.Sockets;
using System.Text;

// A disposable cloud test only. Forward TLS unchanged and drop the
// engine's connection without changing the machine's network or the API client.
sealed class UploadCut : IDisposable
{
    readonly TcpListener listener = new(IPAddress.Loopback, 0);
    readonly CancellationTokenSource cancellation = new();
    public string Address => "http://" + listener.LocalEndpoint;
    public volatile bool Armed;
    long sent;
    public TaskCompletionSource Cut { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly bool microsoft;
    readonly string? downloadHost;
    public UploadCut(bool microsoft = false, string? downloadHost = null) { this.downloadHost = downloadHost; this.microsoft = microsoft; listener.Start(); _ = Listen(); }
    async Task Listen()
    {
        try
        {
            while (true) _ = Forward(await listener.AcceptTcpClientAsync(cancellation.Token));
        }
        catch (Exception) when (cancellation.IsCancellationRequested) { }
    }
    async Task Forward(TcpClient incoming)
    {
        using var source = incoming;
        using var dest = new TcpClient();
        var ct = cancellation.Token;
        using var close = ct.Register(() => { source.Dispose(); dest.Dispose(); });
        try
        {
            var input = source.GetStream();
            var header = new byte[8192];
            int length = 0;
            while (length < header.Length)
            {
                if (await input.ReadAsync(header.AsMemory(length, 1), ct) == 0) return;
                length++;
                if (length >= 4 && header.AsSpan(length - 4, 4).SequenceEqual("\r\n\r\n"u8)) break;
            }
            var parts = Encoding.ASCII.GetString(header, 0, length).Split(' ');
            if (parts.Length < 3 || parts[0] != "CONNECT" || !parts[1].EndsWith(":443", StringComparison.Ordinal)) return;
            string host = parts[1][..^4].ToLowerInvariant();
            if (Uri.CheckHostName(host) != UriHostNameType.Dns) return;
            if (microsoft)
            {
                if (host != downloadHost && host != "graph.microsoft.com" && !host.EndsWith(".1drv.com", StringComparison.Ordinal)
                   && !host.EndsWith(".sharepoint.com", StringComparison.Ordinal)
                   && !host.EndsWith(".onedrive.com", StringComparison.Ordinal)
                   && !host.EndsWith(".storage.live.com", StringComparison.Ordinal)) return;
            }
            else if (host != "www.googleapis.com") return;
            await dest.ConnectAsync(host, 443, ct);
            var output = dest.GetStream();
            await input.WriteAsync("HTTP/1.1 200 Connection Established\r\n\r\n"u8.ToArray(), ct);
            async Task Send()
            {
                byte[] buffer = new byte[16384];
                int n;
                while ((n = await input.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, n), ct);
                    if (Armed && Interlocked.Add(ref sent, n) >= 262144)
                    {
                        Dispose();
                        Cut.TrySetResult();
                        return;
                    }
                }
            }
            await await Task.WhenAny(Send(), output.CopyToAsync(input, ct));
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
    }
    public void Dispose() { cancellation.Cancel(); listener.Stop(); }
}