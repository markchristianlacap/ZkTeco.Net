// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
using ZkTeco.Net.Protocol;

namespace ZkTeco.Net.Tests;

public sealed class ZkProtocolTests
{
    [Fact]
    public void CreateCommand_UsesExpectedConnectHeaderAndWrapsReplyId()
    {
        var packet = ZkProtocol.CreateCommand(
            ZkCommand.Connect,
            ReadOnlySpan<byte>.Empty,
            sessionId: 0,
            replyId: ushort.MaxValue - 1,
            out var nextReplyId);

        Assert.Equal(new byte[] { 0xe8, 0x03, 0x17, 0xfc, 0, 0, 0, 0 }, packet);
        Assert.Equal(0, nextReplyId);
    }

    [Fact]
    public void CreateCommand_AppendsPayloadAndSetsNextReplyId()
    {
        var payload = new byte[] { 0x41, 0x42, 0x43 };
        var packet = ZkProtocol.CreateCommand(
            ZkCommand.ReadOption,
            payload,
            sessionId: 0x1234,
            replyId: 7,
            out var nextReplyId);

        Assert.Equal(payload, packet[ZkProtocol.HeaderLength..]);
        Assert.Equal((ushort)8, nextReplyId);
        Assert.Equal((ushort)8, BitConverter.ToUInt16(packet, 6));
    }

    [Fact]
    public void ParsePacket_ExtractsHeaderAndPayload()
    {
        byte[] packet = [0xd0, 0x07, 0x34, 0x12, 0x78, 0x56, 0xbc, 0x9a, 0xaa, 0xbb];

        var result = ZkProtocol.ParsePacket(packet);

        Assert.Equal((ZkCommand)2000, result.Command);
        Assert.Equal((ushort)0x1234, result.Checksum);
        Assert.Equal((ushort)0x5678, result.SessionId);
        Assert.Equal((ushort)0x9abc, result.ReplyId);
        Assert.Equal(new byte[] { 0xaa, 0xbb }, result.Data);
    }

    [Fact]
    public void ParsePacket_RejectsTruncatedHeader()
    {
        Assert.Throws<ZkProtocolException>(() => ZkProtocol.ParsePacket(new byte[7]));
    }

    [Fact]
    public void TcpFrame_RoundTripsPacket()
    {
        byte[] packet = [1, 2, 3, 4, 5, 6, 7, 8, 9];

        var frame = ZkProtocol.CreateTcpFrame(packet);
        var unwrapped = ZkProtocol.ReadTcpFrame(frame);

        Assert.Equal(packet, unwrapped);
    }

    [Fact]
    public void ReadTcpFrame_RejectsInvalidMagic()
    {
        byte[] frame = [0, 0, 0, 0, 8, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8];

        Assert.Throws<ZkProtocolException>(() => ZkProtocol.ReadTcpFrame(frame));
    }

    [Theory]
    [InlineData(0, 0, "617d3279")]
    [InlineData(123456, 4660, "267f32eb")]
    public void CreateCommunicationKey_MatchesProtocolVectors(uint password, ushort sessionId, string expectedHex)
    {
        var actual = ZkProtocol.CreateCommunicationKey(password, sessionId);

        Assert.Equal(expectedHex, Convert.ToHexStringLower(actual));
    }
}
