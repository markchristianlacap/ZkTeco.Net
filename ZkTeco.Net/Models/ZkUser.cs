// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net.Models;

/// <summary>A user account stored on the device.</summary>
public sealed record ZkUser(
    ushort Uid,
    string Name,
    byte Privilege,
    string Password,
    string GroupId,
    string UserId,
    uint Card)
{
    /// <summary>Whether the device marks this account as disabled.</summary>
    public bool IsDisabled => (Privilege & 1) != 0;

    /// <summary>The privilege category bits stored by the device.</summary>
    public byte UserType => (byte)(Privilege & 0x0e);
}
