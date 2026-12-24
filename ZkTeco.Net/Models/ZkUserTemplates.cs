// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net.Models;

/// <summary>A user and the fingerprint templates to transfer with that user.</summary>
public sealed record ZkUserTemplates(ZkUser User, IReadOnlyList<ZkFinger> Fingers);
