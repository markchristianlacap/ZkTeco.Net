// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net.Models;

/// <summary>A fingerprint template stored on the device.</summary>
public sealed record ZkFinger
{
    public ZkFinger(ushort uid, byte fingerId, sbyte valid, ReadOnlyMemory<byte> template)
    {
        Uid = uid;
        FingerId = fingerId;
        Valid = valid;
        Template = template.ToArray();
    }

    /// <summary>The device's numeric user identifier.</summary>
    public ushort Uid { get; }

    /// <summary>The user's finger slot, normally 0 through 9.</summary>
    public byte FingerId { get; }

    /// <summary>Device template-valid flag.</summary>
    public sbyte Valid { get; }

    /// <summary>Raw template bytes.</summary>
    public byte[] Template { get; }

    /// <summary>Length of the raw template in bytes.</summary>
    public int Size => Template.Length;
}
