// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net.Models;

/// <summary>Usage and capacity counters reported by a ZK device.</summary>
/// <param name="Users">Number of users stored on the device.</param>
/// <param name="Fingers">Number of fingerprint templates stored on the device.</param>
/// <param name="AttendanceRecords">Number of attendance records stored on the device.</param>
/// <param name="Cards">Number of cards stored on the device.</param>
/// <param name="FingerCapacity">Maximum fingerprint-template capacity.</param>
/// <param name="UserCapacity">Maximum user capacity.</param>
/// <param name="AttendanceCapacity">Maximum attendance-record capacity.</param>
/// <param name="FingersAvailable">Remaining fingerprint-template capacity.</param>
/// <param name="UsersAvailable">Remaining user capacity.</param>
/// <param name="AttendanceAvailable">Remaining attendance-record capacity.</param>
/// <param name="Faces">Number of face templates when the firmware reports them; otherwise zero.</param>
/// <param name="FaceCapacity">Maximum face-template capacity when reported; otherwise zero.</param>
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
