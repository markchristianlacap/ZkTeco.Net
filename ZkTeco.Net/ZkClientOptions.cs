// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net;

/// <summary>Connection and protocol settings for a ZKTeco-compatible device.</summary>
/// <remarks>
/// TCP is used by default. Select UDP with <see cref="ForceUdp"/> when required by the device.
/// The communication password is a protocol key, not transport encryption; use a trusted network.
/// </remarks>
public sealed class ZkClientOptions
{
    /// <summary>Device hostname or IPv4 address.</summary>
    public required string Host { get; init; }

    /// <summary>Device port. Defaults to the standard ZK port 4370.</summary>
    public int Port { get; init; } = 4370;

    /// <summary>Per-I/O operation timeout. Set to <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> to disable.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Numeric device communication password (Comm Key), if configured.</summary>
    /// <remarks>The legacy protocol is not encrypted; this key is not transport encryption.</remarks>
    public uint Password { get; init; }

    /// <summary>Forces UDP transport instead of the default TCP transport.</summary>
    public bool ForceUdp { get; init; }

    /// <summary>Enables command/response diagnostics. Packet payloads are never logged.</summary>
    public bool Verbose { get; init; }

    /// <summary>Optional destination for diagnostics when <see cref="Verbose"/> is enabled.</summary>
    /// <remarks>When omitted, diagnostic messages are written to standard error.</remarks>
    public Action<string>? DiagnosticLogger { get; init; }

    /// <summary>Encoding used for device text. UTF-8 is the default.</summary>
    public string EncodingName { get; init; } = "UTF-8";

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Host))
        {
            throw new ArgumentException("A device host is required.", nameof(Host));
        }

        if (Port is < 1 or > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(Port), "Port must be between 1 and 65535.");
        }

        if (Timeout <= TimeSpan.Zero && Timeout != System.Threading.Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(Timeout), "Timeout must be positive or infinite.");
        }

        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        _ = System.Text.Encoding.GetEncoding(EncodingName);
    }
}
