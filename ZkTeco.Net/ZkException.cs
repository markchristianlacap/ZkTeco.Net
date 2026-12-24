// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net;

/// <summary>Base class for ZK client failures.</summary>
public class ZkException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>A network or transport failure while communicating with a device.</summary>
public sealed class ZkNetworkException(string message, Exception? innerException = null)
    : ZkException(message, innerException);

/// <summary>The device returned an error or an unexpected response.</summary>
public sealed class ZkResponseException(string message)
    : ZkException(message);

/// <summary>An operation was requested before connecting to the device.</summary>
public sealed class ZkConnectionException(string message)
    : ZkException(message);
