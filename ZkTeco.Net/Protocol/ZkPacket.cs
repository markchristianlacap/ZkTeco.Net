// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net.Protocol;

/// <summary>A decoded ZK protocol response packet.</summary>
/// <param name="Command">Response command or status code.</param>
/// <param name="Checksum">Checksum from the packet header.</param>
/// <param name="SessionId">Session ID from the packet header.</param>
/// <param name="ReplyId">Reply counter from the packet header.</param>
/// <param name="Data">Payload bytes after the 8-byte protocol header.</param>
public sealed record ZkPacket(
    ZkCommand Command,
    ushort Checksum,
    ushort SessionId,
    ushort ReplyId,
    byte[] Data);
