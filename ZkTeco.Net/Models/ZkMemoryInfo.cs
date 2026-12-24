// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net.Models;

/// <summary>Usage and capacity counters reported by a ZK device.</summary>
public sealed record ZkMemoryInfo(
    int Users,
    int Fingers,
    int AttendanceRecords,
    int Cards,
    int FingerCapacity,
    int UserCapacity,
    int AttendanceCapacity,
    int FingersAvailable,
    int UsersAvailable,
    int AttendanceAvailable,
    int Faces = 0,
    int FaceCapacity = 0);
