// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
using System.Buffers.Binary;
using System.Text;
using PyZk.Net.Models;
using PyZk.Net.Protocol;
using PyZk.Net.Transport;

namespace PyZk.Net;

/// <summary>Async client for ZKTeco-compatible attendance devices.</summary>
/// <remarks>
/// A client instance represents one device session. Commands are serialized because
/// the device protocol maintains a single session and reply sequence per connection.
/// </remarks>
public sealed class ZkClient : IAsyncDisposable
{
    private readonly ZkClientOptions _options;
    private readonly Encoding _encoding;
    private readonly Func<IZkTransport>? _transportFactory;
    private readonly SemaphoreSlim _commandLock = new(1, 1);
    private IZkTransport? _transport;
    private ushort _sessionId;
    private ushort _replyId = ushort.MaxValue - 1;
    private bool _disposed;

    public ZkClient(ZkClientOptions options)
        : this(options, transportFactory: null)
    {
    }

    internal ZkClient(ZkClientOptions options, Func<IZkTransport>? transportFactory)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _options = options;
        _encoding = Encoding.GetEncoding(options.EncodingName);
        _transportFactory = transportFactory;
    }

    /// <summary>Whether this client currently has an authenticated device session.</summary>
    public bool IsConnected { get; private set; }

    /// <summary>Whether the device is currently enabled for normal use.</summary>
    public bool IsEnabled { get; private set; } = true;

    /// <summary>Gets the device session identifier after a successful connection.</summary>
    public ushort SessionId => _sessionId;

    /// <summary>Connects to the device and authenticates when a password is configured.</summary>
    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _commandLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsConnected)
            {
                return;
            }

            if (_transport is not null)
            {
                await _transport.DisposeAsync().ConfigureAwait(false);
            }

            _transport = _transportFactory?.Invoke() ?? (_options.ForceUdp
                ? new UdpZkTransport(_options.Host, _options.Port, _options.Timeout)
                : new TcpZkTransport(_options.Host, _options.Port, _options.Timeout));

            try
            {
                await _transport.ConnectAsync(cancellationToken).ConfigureAwait(false);
                _sessionId = 0;
                _replyId = ushort.MaxValue - 1;

                var response = await SendCommandCoreAsync(
                    ZkCommand.Connect,
                    ReadOnlyMemory<byte>.Empty,
                    cancellationToken).ConfigureAwait(false);
                _sessionId = response.SessionId;

                if (response.Command == ZkCommand.AckUnauthorized)
                {
                    var key = ZkProtocol.CreateCommunicationKey(_options.Password, _sessionId);
                    response = await SendCommandCoreAsync(
                        ZkCommand.Authenticate,
                        key,
                        cancellationToken).ConfigureAwait(false);
                }

                if (response.Command != ZkCommand.AckOk)
                {
                    if (response.Command == ZkCommand.AckUnauthorized)
                    {
                        throw new ZkResponseException("The device rejected the configured password.");
                    }

                    throw new ZkResponseException(
                        $"Device connection failed with response 0x{(ushort)response.Command:X4}.");
                }

                IsConnected = true;
            }
            catch
            {
                await _transport.DisposeAsync().ConfigureAwait(false);
                _transport = null;
                throw;
            }
        }
        finally
        {
            _commandLock.Release();
        }
    }

    /// <summary>Sends a protocol command on the active session.</summary>
    /// <remarks>This low-level method is provided for commands not yet wrapped by a typed API.</remarks>
    public async Task<ZkPacket> ExecuteCommandAsync(
        ZkCommand command,
        ReadOnlyMemory<byte> data = default,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _commandLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            var response = await SendCommandCoreAsync(command, data, cancellationToken).ConfigureAwait(false);
            if (!IsSuccessful(response.Command))
            {
                throw new ZkResponseException(
                    $"Command {(ushort)command} failed with response 0x{(ushort)response.Command:X4}.");
            }

            return response;
        }
        finally
        {
            _commandLock.Release();
        }
    }

    /// <summary>Ends the session and closes the underlying transport.</summary>
    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _commandLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_transport is null)
            {
                IsConnected = false;
                return;
            }

            try
            {
                if (IsConnected)
                {
                    _ = await SendCommandCoreAsync(
                        ZkCommand.Exit,
                        ReadOnlyMemory<byte>.Empty,
                        cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                IsConnected = false;
                await _transport.DisposeAsync().ConfigureAwait(false);
                _transport = null;
            }
        }
        finally
        {
            _commandLock.Release();
        }
    }

    /// <summary>Reads the device firmware version.</summary>
    public async Task<string> GetFirmwareVersionAsync(CancellationToken cancellationToken = default)
    {
        var response = await ExecuteCommandAsync(
            ZkCommand.GetVersion,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return DecodeNullTerminated(response.Data);
    }

    /// <summary>Reads the device serial number.</summary>
    public Task<string> GetSerialNumberAsync(CancellationToken cancellationToken = default) =>
        GetOptionAsync("~SerialNumber", cancellationToken);

    /// <summary>Reads the device platform identifier.</summary>
    public Task<string> GetPlatformAsync(CancellationToken cancellationToken = default) =>
        GetOptionAsync("~Platform", cancellationToken);

    /// <summary>Reads the device's configured name, or an empty string if unavailable.</summary>
    public async Task<string> GetDeviceNameAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await GetOptionAsync("~DeviceName", cancellationToken).ConfigureAwait(false);
        }
        catch (ZkResponseException)
        {
            return string.Empty;
        }
    }

    /// <summary>Reads the device's MAC address.</summary>
    public Task<string> GetMacAddressAsync(CancellationToken cancellationToken = default) =>
        GetOptionAsync("MAC", cancellationToken);

    /// <summary>Reads the device's current local clock time.</summary>
    public async Task<DateTime> GetTimeAsync(CancellationToken cancellationToken = default)
    {
        var response = await ExecuteCommandAsync(
            ZkCommand.GetTime,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (response.Data.Length < sizeof(uint))
        {
            throw new ZkProtocolException("The device time response does not contain a 4-byte timestamp.");
        }

        var value = BinaryPrimitives.ReadUInt32LittleEndian(response.Data);
        var second = (int)(value % 60);
        value /= 60;
        var minute = (int)(value % 60);
        value /= 60;
        var hour = (int)(value % 24);
        value /= 24;
        var day = (int)(value % 31) + 1;
        value /= 31;
        var month = (int)(value % 12) + 1;
        value /= 12;
        var year = checked((int)value + 2000);
        return new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified);
    }

    /// <summary>Reads usage and capacity counters from the device.</summary>
    public async Task<ZkMemoryInfo> GetMemoryInfoAsync(CancellationToken cancellationToken = default)
    {
        var response = await ExecuteCommandAsync(
            ZkCommand.GetFreeSizes,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (response.Data.Length < 80)
        {
            throw new ZkProtocolException(
                $"The device memory response is too short ({response.Data.Length} bytes; expected at least 80).");
        }

        var fields = new int[20];
        for (var index = 0; index < fields.Length; index++)
        {
            fields[index] = BinaryPrimitives.ReadInt32LittleEndian(response.Data.AsSpan(index * 4, 4));
        }

        var faces = 0;
        var faceCapacity = 0;
        if (response.Data.Length >= 92)
        {
            faces = BinaryPrimitives.ReadInt32LittleEndian(response.Data.AsSpan(80, 4));
            faceCapacity = BinaryPrimitives.ReadInt32LittleEndian(response.Data.AsSpan(88, 4));
        }

        return new ZkMemoryInfo(
            Users: fields[4],
            Fingers: fields[6],
            AttendanceRecords: fields[8],
            Cards: fields[12],
            FingerCapacity: fields[14],
            UserCapacity: fields[15],
            AttendanceCapacity: fields[16],
            FingersAvailable: fields[17],
            UsersAvailable: fields[18],
            AttendanceAvailable: fields[19],
            Faces: faces,
            FaceCapacity: faceCapacity);
    }

    /// <summary>Closes the transport without issuing device data mutations.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _commandLock.WaitAsync().ConfigureAwait(false);
        try
        {
            IsConnected = false;
            if (_transport is not null)
            {
                await _transport.DisposeAsync().ConfigureAwait(false);
                _transport = null;
            }
        }
        finally
        {
            _commandLock.Release();
            _commandLock.Dispose();
        }
    }

    private async Task<string> GetOptionAsync(string key, CancellationToken cancellationToken)
    {
        var keyBytes = _encoding.GetBytes(key + '\0');
        var response = await ExecuteCommandAsync(
            ZkCommand.ReadOption,
            keyBytes,
            cancellationToken).ConfigureAwait(false);
        var text = DecodeNullTerminated(response.Data);
        var separator = text.IndexOf('=');
        return (separator >= 0 ? text[(separator + 1)..] : text).Trim('=', '\0');
    }

    private async Task<ZkPacket> SendCommandCoreAsync(
        ZkCommand command,
        ReadOnlyMemory<byte> data,
        CancellationToken cancellationToken)
    {
        var transport = _transport ?? throw new ZkConnectionException("The client is not connected.");
        var packet = ZkProtocol.CreateCommand(command, data.Span, _sessionId, _replyId, out _);

        try
        {
            await transport.SendAsync(packet, cancellationToken).ConfigureAwait(false);
            var responseBytes = await transport.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            var response = ZkProtocol.ParsePacket(responseBytes);
            _replyId = response.ReplyId;
            return response;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ZkNetworkException($"The device did not respond within {_options.Timeout}.");
        }
        catch (IOException exception)
        {
            throw new ZkNetworkException("The device connection was interrupted.", exception);
        }
        catch (System.Net.Sockets.SocketException exception)
        {
            throw new ZkNetworkException("A socket error occurred while communicating with the device.", exception);
        }
    }

    private string DecodeNullTerminated(ReadOnlySpan<byte> data)
    {
        var terminator = data.IndexOf((byte)0);
        return _encoding.GetString(terminator >= 0 ? data[..terminator] : data).Trim();
    }

    private static bool IsSuccessful(ZkCommand command) =>
        command is ZkCommand.AckOk or ZkCommand.PrepareData or ZkCommand.Data;

    private void EnsureConnected()
    {
        if (!IsConnected)
        {
            throw new ZkConnectionException("Connect to a device before sending commands.");
        }
    }

    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(_disposed, this);
}
