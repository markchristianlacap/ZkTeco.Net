// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net.Models;

/// <summary>Network configuration reported by the device.</summary>
public sealed record ZkNetworkParameters(string IpAddress, string SubnetMask, string Gateway);
