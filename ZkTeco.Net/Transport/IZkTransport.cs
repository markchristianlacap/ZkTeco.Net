// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net.Transport;

internal interface IZkTransport : IAsyncDisposable
{
    ValueTask ConnectAsync(CancellationToken cancellationToken);
    ValueTask SendAsync(ReadOnlyMemory<byte> packet, CancellationToken cancellationToken);
    ValueTask<byte[]> ReceiveAsync(CancellationToken cancellationToken);
}
