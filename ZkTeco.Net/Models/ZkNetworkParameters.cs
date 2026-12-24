// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net.Models;

/// <summary>Network configuration reported by the device.</summary>
/// <param name="IpAddress">Device IP address, or the configured host when not reported.</param>
/// <param name="SubnetMask">Subnet mask, or an empty string when not reported.</param>
/// <param name="Gateway">Default gateway, or an empty string when not reported.</param>
public sealed record ZkNetworkParameters(string IpAddress, string SubnetMask, string Gateway);
