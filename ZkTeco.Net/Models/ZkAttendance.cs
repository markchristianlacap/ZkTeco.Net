// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net.Models;

/// <summary>An attendance event stored on the device.</summary>
public sealed record ZkAttendance(
    string UserId,
    DateTime Timestamp,
    byte Status,
    byte Punch,
    ushort Uid);
