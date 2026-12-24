// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net.Protocol;

/// <summary>Thrown when a device packet is malformed or unsupported.</summary>
public sealed class ZkProtocolException(string message) : Exception(message);
