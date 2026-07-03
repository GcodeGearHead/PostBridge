using System;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using PostBridge.Domain.Interfaces;

namespace PostBridge.Infrastructure.Transport;

/// <summary>Sends raw bytes to a network printer over TCP (typically JetDirect port 9100).</summary>
public sealed class NetworkRawTransport : IPrinterTransport
{
    private readonly string _host;
    private readonly int _port;

    public NetworkRawTransport(string host, int port)
    {
        _host = host;
        _port = port;
    }

    public async Task SendRawAsync(byte[] data, CancellationToken ct = default)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(_host, _port, ct);
        await using var stream = client.GetStream();
        await stream.WriteAsync(data, ct);
        await stream.FlushAsync(ct);
    }

    public async Task<bool> ProbeAsync(CancellationToken ct = default)
    {
        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            await client.ConnectAsync(_host, _port, cts.Token);
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }
}
