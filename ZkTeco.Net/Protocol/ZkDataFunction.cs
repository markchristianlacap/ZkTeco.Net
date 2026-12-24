// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net.Protocol;

/// <summary>Record table selector used with the buffered database-read command.</summary>
public enum ZkDataFunction
{
    AttendanceLog = 1,
    FingerprintTemplate = 2,
    OperationLog = 4,
    User = 5,
    Sms = 6,
    UserData = 7,
    WorkCode = 8
}
