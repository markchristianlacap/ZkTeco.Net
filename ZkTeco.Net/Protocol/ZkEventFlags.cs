// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net.Protocol;

/// <summary>Realtime event types that can be registered on a device session.</summary>
[Flags]
public enum ZkEventFlags : uint
{
    /// <summary>No event types.</summary>
    None = 0,
    /// <summary>Attendance verification events.</summary>
    Attendance = 1,
    /// <summary>Finger-present events.</summary>
    Finger = 1 << 1,
    /// <summary>User enrollment events.</summary>
    EnrollUser = 1 << 2,
    /// <summary>Fingerprint enrollment events.</summary>
    EnrollFinger = 1 << 3,
    /// <summary>Device button events.</summary>
    Button = 1 << 4,
    /// <summary>Door unlock events.</summary>
    Unlock = 1 << 5,
    /// <summary>Verification events.</summary>
    Verify = 1 << 7,
    /// <summary>Fingerprint feature capture events.</summary>
    FingerprintFeature = 1 << 8,
    /// <summary>Alarm events.</summary>
    Alarm = 1 << 9
}
