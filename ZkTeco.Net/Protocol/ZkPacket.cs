// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net.Protocol;

/// <summary>A decoded ZK protocol response packet.</summary>
public sealed record ZkPacket(
    ZkCommand Command,
    ushort Checksum,
    ushort SessionId,
    ushort ReplyId,
    byte[] Data);
