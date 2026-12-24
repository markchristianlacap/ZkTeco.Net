// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net.Models;

/// <summary>A user account stored on the device.</summary>
/// <param name="Uid">Device-internal user index.</param>
/// <param name="Name">Display name stored on the device.</param>
/// <param name="Privilege">Raw device privilege token.</param>
/// <param name="Password">Password field returned by the device; treat as a credential.</param>
/// <param name="GroupId">Device group identifier, if present.</param>
/// <param name="UserId">External/PIN identifier stored on the device.</param>
/// <param name="Card">Card number stored on the device.</param>
public sealed record ZkUser(
    ushort Uid,
    string Name,
    byte Privilege,
    string Password,
    string GroupId,
    string UserId,
    uint Card)
{
    /// <summary>Whether privilege bit zero marks this account as disabled.</summary>
    public bool IsDisabled => (Privilege & 1) != 0;

    /// <summary>The raw privilege category bits (privilege token masked with <c>0x0E</c>).</summary>
    public byte UserType => (byte)(Privilege & 0x0e);
}
