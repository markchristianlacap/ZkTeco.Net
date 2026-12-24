// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
using System.Buffers.Binary;
using System.Text;
using PyZk.Net.Protocol;
using PyZk.Net.Transport;

namespace PyZk.Net.Tests;

public sealed class ZkClientTests
{
    [Fact]
    public async Task ConnectAndReadFirmware_UsesSessionAndReplySequence()
    {
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, sessionId: 0x1234, replyId: 0),
            MakeResponse(ZkCommand.AckOk, sessionId: 0x1234, replyId: 1, Encoding.ASCII.GetBytes("Ver 6.60\0")));
        await using var client = CreateClient(transport);

        await client.ConnectAsync();
        var firmware = await client.GetFirmwareVersionAsync();

        Assert.Equal("Ver 6.60", firmware);
        Assert.Equal((ushort)0x1234, client.SessionId);
        var readVersion = ZkProtocol.ParsePacket(transport.SentPackets[1]);
        Assert.Equal(ZkCommand.GetVersion, readVersion.Command);
        Assert.Equal((ushort)0x1234, readVersion.SessionId);
        Assert.Equal((ushort)1, readVersion.ReplyId);
    }

    [Fact]
    public async Task Connect_WhenDeviceRequestsAuthentication_SendsScrambledPassword()
    {
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckUnauthorized, sessionId: 0x1234, replyId: 0),
            MakeResponse(ZkCommand.AckOk, sessionId: 0x1234, replyId: 1));
        await using var client = CreateClient(transport, password: 123456);

        await client.ConnectAsync();

        var authRequest = ZkProtocol.ParsePacket(transport.SentPackets[1]);
        Assert.Equal(ZkCommand.Authenticate, authRequest.Command);
        Assert.Equal(ZkProtocol.CreateCommunicationKey(123456, 0x1234), authRequest.Data);
        Assert.True(client.IsConnected);
    }

    [Fact]
    public async Task GetSerialNumber_SendsNulTerminatedOptionName()
    {
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, sessionId: 5, replyId: 0),
            MakeResponse(ZkCommand.AckOk, sessionId: 5, replyId: 1, Encoding.ASCII.GetBytes("~SerialNumber=ABC123\0")));
        await using var client = CreateClient(transport);
        await client.ConnectAsync();

        var serial = await client.GetSerialNumberAsync();

        Assert.Equal("ABC123", serial);
        Assert.Equal(Encoding.ASCII.GetBytes("~SerialNumber\0"), ZkProtocol.ParsePacket(transport.SentPackets[1]).Data);
    }

    [Fact]
    public async Task GetTime_DecodesPackedDeviceTime()
    {
        var packedTime = EncodeTime(new DateTime(2026, 12, 24, 13, 14, 15));
        var data = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(data, packedTime);
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, sessionId: 1, replyId: 0),
            MakeResponse(ZkCommand.AckOk, sessionId: 1, replyId: 1, data));
        await using var client = CreateClient(transport);
        await client.ConnectAsync();

        var actual = await client.GetTimeAsync();

        Assert.Equal(new DateTime(2026, 12, 24, 13, 14, 15), actual);
        Assert.Equal(DateTimeKind.Unspecified, actual.Kind);
    }

    [Fact]
    public async Task GetMemoryInfo_MapsProtocolCounters()
    {
        var words = new int[23];
        words[4] = 101;
        words[6] = 202;
        words[8] = 303;
        words[12] = 404;
        words[14] = 505;
        words[15] = 606;
        words[16] = 707;
        words[17] = 808;
        words[18] = 909;
        words[19] = 1001;
        words[20] = 1111;
        words[22] = 1313;
        var data = new byte[words.Length * sizeof(int)];
        for (var index = 0; index < words.Length; index++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(index * 4, 4), words[index]);
        }

        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, sessionId: 1, replyId: 0),
            MakeResponse(ZkCommand.AckOk, sessionId: 1, replyId: 1, data));
        await using var client = CreateClient(transport);
        await client.ConnectAsync();

        var memory = await client.GetMemoryInfoAsync();

        Assert.Equal(101, memory.Users);
        Assert.Equal(202, memory.Fingers);
        Assert.Equal(303, memory.AttendanceRecords);
        Assert.Equal(404, memory.Cards);
        Assert.Equal(606, memory.UserCapacity);
        Assert.Equal(1111, memory.Faces);
        Assert.Equal(1313, memory.FaceCapacity);
    }

    private static ZkClient CreateClient(ScriptedTransport transport, uint password = 0) =>
        new(new ZkClientOptions
        {
            Host = "127.0.0.1",
            Timeout = TimeSpan.FromSeconds(1),
            Password = password
        }, () => transport);

    private static byte[] MakeResponse(
        ZkCommand command,
        ushort sessionId,
        ushort replyId,
        byte[]? data = null)
    {
        data ??= [];
        var packet = new byte[ZkProtocol.HeaderLength + data.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(0, 2), (ushort)command);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), sessionId);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(6, 2), replyId);
        data.CopyTo(packet, ZkProtocol.HeaderLength);
        return packet;
    }

    private static uint EncodeTime(DateTime time) => checked((uint)(
        (((time.Year % 100) * 12 * 31 + ((time.Month - 1) * 31) + time.Day - 1) * 86400)
        + (time.Hour * 3600)
        + (time.Minute * 60)
        + time.Second));

    private sealed class ScriptedTransport(params byte[][] responses) : IZkTransport
    {
        private readonly Queue<byte[]> _responses = new(responses);

        public List<byte[]> SentPackets { get; } = [];

        public ValueTask ConnectAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.CompletedTask;
        }

        public ValueTask SendAsync(ReadOnlyMemory<byte> packet, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SentPackets.Add(packet.ToArray());
            return ValueTask.CompletedTask;
        }

        public ValueTask<byte[]> ReceiveAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_responses.Count == 0)
            {
                throw new InvalidOperationException("The test did not configure a response for this command.");
            }

            return ValueTask.FromResult(_responses.Dequeue());
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
