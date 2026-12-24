// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net.Models;

/// <summary>An attendance event stored on the device.</summary>
/// <param name="UserId">Device user ID associated with the attendance row.</param>
/// <param name="Timestamp">Device-local wall-clock time with an unspecified .NET time zone.</param>
/// <param name="Status">Raw device status byte; interpretation can vary by model.</param>
/// <param name="Punch">Raw device punch/verification byte; interpretation can vary by model.</param>
/// <param name="Uid">Device-internal numeric user identifier.</param>
public sealed record ZkAttendance(
    string UserId,
    DateTime Timestamp,
    byte Status,
    byte Punch,
    ushort Uid);
