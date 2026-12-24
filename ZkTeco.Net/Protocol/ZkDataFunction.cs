// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net.Protocol;

/// <summary>Record table selector used with the buffered database-read command.</summary>
public enum ZkDataFunction
{
    /// <summary>Attendance log table.</summary>
    AttendanceLog = 1,
    /// <summary>Fingerprint template table.</summary>
    FingerprintTemplate = 2,
    /// <summary>Device operation log table.</summary>
    OperationLog = 4,
    /// <summary>User information table.</summary>
    User = 5,
    /// <summary>Short-message table.</summary>
    Sms = 6,
    /// <summary>User short-message table.</summary>
    UserData = 7,
    /// <summary>Work-code table.</summary>
    WorkCode = 8
}
