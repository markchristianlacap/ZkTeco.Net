// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net;

/// <summary>Connection and protocol settings for a ZK device.</summary>
public sealed class ZkClientOptions
{
    /// <summary>Device hostname or IPv4 address.</summary>
    public required string Host { get; init; }

    /// <summary>Device port. Defaults to the standard ZK port 4370.</summary>
    public int Port { get; init; } = 4370;

    /// <summary>Per-I/O operation timeout. Set to <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> to disable.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Device communication password.</summary>
    public uint Password { get; init; }

    /// <summary>Forces UDP transport instead of the default TCP transport.</summary>
    public bool ForceUdp { get; init; }

    /// <summary>Enables diagnostic logging when available.</summary>
    public bool Verbose { get; init; }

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
