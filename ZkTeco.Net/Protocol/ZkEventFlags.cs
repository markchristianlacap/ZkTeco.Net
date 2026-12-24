// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net.Protocol;

/// <summary>Realtime event types that can be registered on a device session.</summary>
[Flags]
public enum ZkEventFlags : uint
{
    None = 0,
    Attendance = 1,
    Finger = 1 << 1,
    EnrollUser = 1 << 2,
    EnrollFinger = 1 << 3,
    Button = 1 << 4,
    Unlock = 1 << 5,
    Verify = 1 << 7,
    FingerprintFeature = 1 << 8,
    Alarm = 1 << 9
}
