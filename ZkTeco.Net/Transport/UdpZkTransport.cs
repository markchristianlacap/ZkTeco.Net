// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
using System.Net;
using System.Net.Sockets;

namespace ZkTeco.Net.Transport;

internal sealed class UdpZkTransport(string host, int port, TimeSpan timeout) : IZkTransport
{
    private readonly UdpClient _client = new(AddressFamily.InterNetwork);

    public ValueTask ConnectAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _client.Connect(host, port);
        return ValueTask.CompletedTask;
    }

    public async ValueTask SendAsync(ReadOnlyMemory<byte> packet, CancellationToken cancellationToken)
    {
        using var timeoutSource = CreateTimeout(cancellationToken);
        await _client.SendAsync(packet, timeoutSource.Token).ConfigureAwait(false);
    }

    public async ValueTask<byte[]> ReceiveAsync(CancellationToken cancellationToken)
    {
        using var timeoutSource = CreateTimeout(cancellationToken);
        UdpReceiveResult response;
        try
        {
            response = await _client.ReceiveAsync(timeoutSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ZkNetworkException($"No UDP response was received within {timeout}.", exception);
        }

        return response.Buffer;
    }

    public ValueTask DisposeAsync()
    {
        _client.Dispose();
        return ValueTask.CompletedTask;
    }

    private CancellationTokenSource CreateTimeout(CancellationToken cancellationToken)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        source.CancelAfter(timeout);
        return source;
    }
}
