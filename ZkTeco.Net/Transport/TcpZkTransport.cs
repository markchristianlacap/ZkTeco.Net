// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
using System.Buffers.Binary;
using System.Net.Sockets;
using ZkTeco.Net.Protocol;

namespace ZkTeco.Net.Transport;

internal sealed class TcpZkTransport(string host, int port, TimeSpan timeout) : IZkTransport
{
    private readonly TcpClient _client = new();
    private NetworkStream? _stream;

    public async ValueTask ConnectAsync(CancellationToken cancellationToken)
    {
        using var timeoutSource = CreateTimeout(cancellationToken);
        try
        {
            await _client.ConnectAsync(host, port, timeoutSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ZkNetworkException($"TCP connection to {host}:{port} timed out after {timeout}.", exception);
        }
        catch (SocketException exception)
        {
            throw new ZkNetworkException($"Could not connect to {host}:{port} over TCP.", exception);
        }

        _stream = _client.GetStream();
    }

    public async ValueTask SendAsync(ReadOnlyMemory<byte> packet, CancellationToken cancellationToken)
    {
        var stream = _stream ?? throw new InvalidOperationException("Transport is not connected.");
        using var timeoutSource = CreateTimeout(cancellationToken);
        var frame = ZkProtocol.CreateTcpFrame(packet.Span);
        await stream.WriteAsync(frame, timeoutSource.Token).ConfigureAwait(false);
        await stream.FlushAsync(timeoutSource.Token).ConfigureAwait(false);
    }

    public async ValueTask<byte[]> ReceiveAsync(CancellationToken cancellationToken)
    {
        var stream = _stream ?? throw new InvalidOperationException("Transport is not connected.");
        using var timeoutSource = CreateTimeout(cancellationToken);
        var envelope = new byte[8];
        await ReadExactlyAsync(stream, envelope, timeoutSource.Token).ConfigureAwait(false);

        var magic1 = BinaryPrimitives.ReadUInt16LittleEndian(envelope.AsSpan(0, 2));
        var magic2 = BinaryPrimitives.ReadUInt16LittleEndian(envelope.AsSpan(2, 2));
        if (magic1 != ZkProtocol.MachineTcpMagic1 || magic2 != ZkProtocol.MachineTcpMagic2)
        {
            throw new ZkProtocolException("TCP response has an invalid magic value.");
        }

        var length = BinaryPrimitives.ReadUInt32LittleEndian(envelope.AsSpan(4, 4));
        if (length < ZkProtocol.HeaderLength || length > 16 * 1024 * 1024)
        {
            throw new ZkProtocolException($"TCP response length {length} is invalid.");
        }

        var packet = new byte[checked((int)length)];
        var frame = new byte[8 + packet.Length];
        envelope.CopyTo(frame, 0);
        await ReadExactlyAsync(stream, packet, timeoutSource.Token).ConfigureAwait(false);
        packet.CopyTo(frame, 8);
        return ZkProtocol.ReadTcpFrame(frame);
    }

    public ValueTask DisposeAsync()
    {
        _stream?.Dispose();
        _client.Dispose();
        return ValueTask.CompletedTask;
    }

    private CancellationTokenSource CreateTimeout(CancellationToken cancellationToken)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        source.CancelAfter(timeout);
        return source;
    }

    private static async ValueTask ReadExactlyAsync(
        NetworkStream stream,
        Memory<byte> buffer,
        CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var received = await stream.ReadAsync(buffer[offset..], cancellationToken).ConfigureAwait(false);
            if (received == 0)
            {
                throw new ZkNetworkException("The device closed the TCP connection unexpectedly.");
            }

            offset += received;
        }
    }
}
