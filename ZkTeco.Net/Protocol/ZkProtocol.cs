// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
using System.Buffers.Binary;

namespace ZkTeco.Net.Protocol;

/// <summary>Encodes and decodes the binary ZK command protocol.</summary>
public static class ZkProtocol
{
    public const int HeaderLength = 8;
    public const ushort MaxReplyId = ushort.MaxValue;
    public const ushort MachineTcpMagic1 = 20560;
    public const ushort MachineTcpMagic2 = 32130;

    /// <summary>
    /// Builds a command packet. The returned reply ID is the sequence value written to
    /// the packet; the checksum follows pyzk's original packet construction behavior.
    /// </summary>
    public static byte[] CreateCommand(
        ZkCommand command,
        ReadOnlySpan<byte> data,
        ushort sessionId,
        ushort replyId,
        out ushort nextReplyId)
    {
        var packet = new byte[HeaderLength + data.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(0, 2), (ushort)command);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(2, 2), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), sessionId);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(6, 2), replyId);
        data.CopyTo(packet.AsSpan(HeaderLength));

        var checksum = CalculateChecksum(packet);
        nextReplyId = unchecked((ushort)(replyId + 1));
        if (nextReplyId >= MaxReplyId)
        {
            nextReplyId = unchecked((ushort)(nextReplyId - MaxReplyId));
        }

        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(2, 2), checksum);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(6, 2), nextReplyId);
        return packet;
    }

    /// <summary>Calculates the 16-bit checksum used by ZK command packets.</summary>
    public static ushort CalculateChecksum(ReadOnlySpan<byte> packet)
    {
        uint checksum = 0;
        var offset = 0;
        while (offset + 1 < packet.Length)
        {
            checksum += BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(offset, 2));
            if (checksum > ushort.MaxValue)
            {
                checksum -= ushort.MaxValue;
            }

            offset += 2;
        }

        if (offset < packet.Length)
        {
            checksum += packet[offset];
        }

        while (checksum > ushort.MaxValue)
        {
            checksum -= ushort.MaxValue;
        }

        return unchecked((ushort)(~checksum + ushort.MaxValue));
    }

    /// <summary>Creates the 8-byte TCP envelope used around a command packet.</summary>
    public static byte[] CreateTcpFrame(ReadOnlySpan<byte> packet)
    {
        var frame = new byte[8 + packet.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(0, 2), MachineTcpMagic1);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(2, 2), MachineTcpMagic2);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4, 4), checked((uint)packet.Length));
        packet.CopyTo(frame.AsSpan(8));
        return frame;
    }

    /// <summary>Unwraps a complete TCP frame and returns its command packet.</summary>
    public static byte[] ReadTcpFrame(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 8)
        {
            throw new ZkProtocolException("TCP frame is shorter than its 8-byte envelope.");
        }

        var magic1 = BinaryPrimitives.ReadUInt16LittleEndian(frame[..2]);
        var magic2 = BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(2, 2));
        var length = BinaryPrimitives.ReadUInt32LittleEndian(frame.Slice(4, 4));
        if (magic1 != MachineTcpMagic1 || magic2 != MachineTcpMagic2)
        {
            throw new ZkProtocolException("TCP frame has an invalid magic value.");
        }

        if (length > int.MaxValue || frame.Length - 8 != (int)length)
        {
            throw new ZkProtocolException("TCP frame length does not match its envelope.");
        }

        return frame[8..].ToArray();
    }

    /// <summary>Decodes a command header and its remaining payload.</summary>
    public static ZkPacket ParsePacket(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < HeaderLength)
        {
            throw new ZkProtocolException("Response packet is shorter than its 8-byte header.");
        }

        return new ZkPacket(
            (ZkCommand)BinaryPrimitives.ReadUInt16LittleEndian(packet[..2]),
            BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(2, 2)),
            BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(4, 2)),
            BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(6, 2)),
            packet[HeaderLength..].ToArray());
    }

    /// <summary>Creates the device password challenge response for a session.</summary>
    public static byte[] CreateCommunicationKey(uint key, ushort sessionId, byte ticks = 50)
    {
        uint scrambled = 0;
        for (var bit = 0; bit < 32; bit++)
        {
            scrambled = (scrambled << 1) | ((key & (1u << bit)) != 0 ? 1u : 0u);
        }

        scrambled = unchecked(scrambled + sessionId);
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, scrambled);
        bytes[0] ^= (byte)'Z';
        bytes[1] ^= (byte)'K';
        bytes[2] ^= (byte)'S';
        bytes[3] ^= (byte)'O';

        (bytes[0], bytes[1], bytes[2], bytes[3]) = (bytes[2], bytes[3], bytes[0], bytes[1]);
        bytes[0] ^= ticks;
        bytes[1] ^= ticks;
        bytes[2] = ticks;
        bytes[3] ^= ticks;
        return bytes.ToArray();
    }
}
