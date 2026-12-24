// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
using System.Buffers.Binary;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using ZkTeco.Net.Models;
using ZkTeco.Net.Protocol;
using ZkTeco.Net.Transport;

namespace ZkTeco.Net;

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
    private int _userPacketSize = 72;
    private int _nextUid = 1;
    private string _nextUserId = "1";

    /// <summary>Creates a client configured for one ZKTeco-compatible device.</summary>
    /// <param name="options">Connection, authentication, and encoding settings.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentException">A required setting is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The port or timeout is outside the valid range.</exception>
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
        _userPacketSize = options.ForceUdp ? 28 : 72;
    }

    /// <summary>Whether this client currently has an authenticated device session.</summary>
    public bool IsConnected { get; private set; }

    /// <summary>Whether the device is currently enabled for normal use.</summary>
    public bool IsEnabled { get; private set; } = true;

    /// <summary>Gets the device session identifier after a successful connection.</summary>
    public ushort SessionId => _sessionId;

    /// <summary>Next available device user UID calculated from the latest user read.</summary>
    public int NextUid => _nextUid;

    /// <summary>Next available user ID calculated from the latest user read.</summary>
    public string NextUserId => _nextUserId;

    /// <summary>Opens the selected transport, starts a session, and authenticates when required.</summary>
    /// <param name="cancellationToken">Token used to cancel connection or handshake I/O.</param>
    /// <exception cref="ZkNetworkException">The device cannot be reached or does not respond.</exception>
    /// <exception cref="ZkResponseException">The device rejects the password or handshake.</exception>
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

    /// <summary>Sends a raw protocol command on the active session.</summary>
    /// <remarks>
    /// Use typed methods when available. This escape hatch can invoke commands that modify or erase
    /// device data; inspect the command before sending it. The client serializes commands per session.
    /// </remarks>
    /// <param name="command">Command identifier to send.</param>
    /// <param name="data">Command-specific payload, excluding the protocol header.</param>
    /// <param name="cancellationToken">Token used to cancel command I/O.</param>
    /// <returns>The parsed device response.</returns>
    /// <exception cref="ZkConnectionException">The client is not connected.</exception>
    /// <exception cref="ZkResponseException">The device rejects the command.</exception>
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

    /// <summary>Sends the session-exit command and closes the underlying transport.</summary>
    /// <param name="cancellationToken">Token used to cancel the exit exchange.</param>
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

    /// <summary>Reads the firmware version string.</summary>
    /// <param name="cancellationToken">Token used to cancel the read.</param>
    /// <returns>The device-provided version string.</returns>
    public async Task<string> GetFirmwareVersionAsync(CancellationToken cancellationToken = default)
    {
        var response = await ExecuteCommandAsync(
            ZkCommand.GetVersion,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return DecodeNullTerminated(response.Data);
    }

    /// <summary>Reads the device serial number.</summary>
    /// <param name="cancellationToken">Token used to cancel the read.</param>
    /// <returns>The serial number reported by the device.</returns>
    public Task<string> GetSerialNumberAsync(CancellationToken cancellationToken = default) =>
        GetOptionAsync("~SerialNumber", cancellationToken);

    /// <summary>Reads the device platform identifier.</summary>
    /// <param name="cancellationToken">Token used to cancel the read.</param>
    /// <returns>The platform string reported by the device.</returns>
    public Task<string> GetPlatformAsync(CancellationToken cancellationToken = default) =>
        GetOptionAsync("~Platform", cancellationToken);

    /// <summary>Reads the configured device name, or returns an empty string if unsupported.</summary>
    /// <param name="cancellationToken">Token used to cancel the read.</param>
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
    /// <param name="cancellationToken">Token used to cancel the read.</param>
    /// <returns>The MAC address reported by the device.</returns>
    public Task<string> GetMacAddressAsync(CancellationToken cancellationToken = default) =>
        GetOptionAsync("MAC", cancellationToken);

    /// <summary>Reads the fingerprint subsystem version, if the firmware exposes it.</summary>
    /// <param name="cancellationToken">Token used to cancel the read.</param>
    /// <returns>The parsed version, or <see langword="null"/> when unsupported or not numeric.</returns>
    public Task<int?> GetFingerprintVersionAsync(CancellationToken cancellationToken = default) =>
        GetIntegerOptionAsync("~ZKFPVersion", cancellationToken);

    /// <summary>Reads the face subsystem version, if the firmware exposes it.</summary>
    /// <param name="cancellationToken">Token used to cancel the read.</param>
    /// <returns>The parsed version, or <see langword="null"/> when unsupported or not numeric.</returns>
    public Task<int?> GetFaceVersionAsync(CancellationToken cancellationToken = default) =>
        GetIntegerOptionAsync("ZKFaceVersion", cancellationToken);

    /// <summary>Reads the extended data format version, if the firmware exposes it.</summary>
    /// <param name="cancellationToken">Token used to cancel the read.</param>
    /// <returns>The parsed format, or <see langword="null"/> when unsupported or not numeric.</returns>
    public Task<int?> GetExtendedFormatAsync(CancellationToken cancellationToken = default) =>
        GetIntegerOptionAsync("~ExtendFmt", cancellationToken);

    /// <summary>Reads the extended user format version, if the firmware exposes it.</summary>
    /// <param name="cancellationToken">Token used to cancel the read.</param>
    /// <returns>The parsed format, or <see langword="null"/> when unsupported or not numeric.</returns>
    public Task<int?> GetUserExtendedFormatAsync(CancellationToken cancellationToken = default) =>
        GetIntegerOptionAsync("~UserExtFmt", cancellationToken);

    /// <summary>Reads the face-recognition feature flag, if the firmware exposes it.</summary>
    /// <param name="cancellationToken">Token used to cancel the read.</param>
    /// <returns>The raw integer flag, or <see langword="null"/> when unsupported or not numeric.</returns>
    public Task<int?> GetFaceFunctionAsync(CancellationToken cancellationToken = default) =>
        GetIntegerOptionAsync("FaceFunOn", cancellationToken);

    /// <summary>Reads the old-firmware compatibility flag, if the firmware exposes it.</summary>
    /// <param name="cancellationToken">Token used to cancel the read.</param>
    /// <returns>The raw integer flag, or <see langword="null"/> when unsupported or not numeric.</returns>
    public Task<int?> GetCompatibleOldFirmwareAsync(CancellationToken cancellationToken = default) =>
        GetIntegerOptionAsync("CompatOldFirmware", cancellationToken);

    /// <summary>Reads the device IP address, subnet mask, and gateway settings.</summary>
    /// <param name="cancellationToken">Token used to cancel the reads.</param>
    /// <returns>Available network settings; missing values are empty except IP, which falls back to the configured host.</returns>
    public async Task<ZkNetworkParameters> GetNetworkParametersAsync(CancellationToken cancellationToken = default)
    {
        var ip = await TryGetOptionAsync("IPAddress", _options.Host, cancellationToken).ConfigureAwait(false);
        var mask = await TryGetOptionAsync("NetMask", string.Empty, cancellationToken).ConfigureAwait(false);
        var gateway = await TryGetOptionAsync("GATEIPAddress", string.Empty, cancellationToken).ConfigureAwait(false);
        return new ZkNetworkParameters(ip, mask, gateway);
    }

    /// <summary>Reads the configured PIN width.</summary>
    /// <param name="cancellationToken">Token used to cancel the read.</param>
    /// <returns>The PIN width in the format reported by the device.</returns>
    public async Task<byte> GetPinWidthAsync(CancellationToken cancellationToken = default)
    {
        var response = await ExecuteCommandAsync(
            ZkCommand.GetPinWidth,
            Encoding.ASCII.GetBytes(" P"),
            cancellationToken).ConfigureAwait(false);
        if (response.Data.Length == 0)
        {
            throw new ZkProtocolException("The device PIN-width response is empty.");
        }

        return response.Data[0];
    }

    /// <summary>Reads the device's current local clock time.</summary>
    /// <remarks>The returned value has <see cref="DateTimeKind.Unspecified"/>; the protocol carries no time-zone offset.</remarks>
    /// <param name="cancellationToken">Token used to cancel the read.</param>
    /// <returns>The device's local wall-clock time.</returns>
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

    /// <summary>Reads user, fingerprint, attendance, card, and optional face counters.</summary>
    /// <param name="cancellationToken">Token used to cancel the read.</param>
    /// <returns>The counters and capacities decoded from the device response.</returns>
    public async Task<ZkMemoryInfo> GetMemoryInfoAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _commandLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            return await GetMemoryInfoCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _commandLock.Release();
        }
    }

    /// <summary>Reads all user records stored on the device.</summary>
    /// <remarks>User records can include passwords. Treat returned values as credentials and avoid logging them.</remarks>
    /// <param name="cancellationToken">Token used to cancel the bulk read.</param>
    /// <returns>Users decoded from the device's supported 28-, 72-, or 120-byte record layout.</returns>
    public async Task<IReadOnlyList<ZkUser>> GetUsersAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _commandLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            var memory = await GetMemoryInfoCoreAsync(cancellationToken).ConfigureAwait(false);
            return await GetUsersCoreAsync(memory, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _commandLock.Release();
        }
    }

    /// <summary>Reads all fingerprint templates stored on the device.</summary>
    /// <remarks>Templates are sensitive biometric data. Do not log, commit, or share the returned bytes.</remarks>
    /// <param name="cancellationToken">Token used to cancel the bulk read.</param>
    /// <returns>Fingerprint metadata and raw template bytes.</returns>
    public async Task<IReadOnlyList<ZkFinger>> GetFingerprintsAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _commandLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            var memory = await GetMemoryInfoCoreAsync(cancellationToken).ConfigureAwait(false);
            if (memory.Fingers == 0)
            {
                return Array.Empty<ZkFinger>();
            }

            var data = await ReadWithBufferCoreAsync(
                ZkCommand.ReadData,
                ZkDataFunction.FingerprintTemplate,
                cancellationToken).ConfigureAwait(false);
            return ZkRecordCodec.DecodeFingerprints(data);
        }
        finally
        {
            _commandLock.Release();
        }
    }

    /// <summary>Alias for <see cref="GetFingerprintsAsync"/>.</summary>
    /// <param name="cancellationToken">Token used to cancel the bulk read.</param>
    /// <returns>Fingerprint metadata and raw template bytes.</returns>
    public Task<IReadOnlyList<ZkFinger>> GetTemplatesAsync(CancellationToken cancellationToken = default) =>
        GetFingerprintsAsync(cancellationToken);

    /// <summary>Reads one fingerprint template for a user.</summary>
    /// <param name="uid">Device-internal user index.</param>
    /// <param name="fingerId">Finger slot number, from 0 through 9.</param>
    /// <param name="cancellationToken">Token used to cancel the read.</param>
    /// <returns>The template, or <see langword="null"/> if that slot is not present.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="fingerId"/> is greater than 9.</exception>
    /// <remarks>The returned template bytes are sensitive biometric data.</remarks>
    public async Task<ZkFinger?> GetUserTemplateAsync(
        ushort uid,
        byte fingerId,
        CancellationToken cancellationToken = default)
    {
        if (fingerId > 9)
        {
            throw new ArgumentOutOfRangeException(nameof(fingerId), "Finger slots range from 0 through 9.");
        }

        ThrowIfDisposed();
        await _commandLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            var request = new byte[3];
            BinaryPrimitives.WriteUInt16LittleEndian(request, uid);
            request[2] = fingerId;
            var response = await SendCommandCoreAsync(
                ZkCommand.GetUserTemplate,
                request,
                cancellationToken).ConfigureAwait(false);

            byte[] template;
            if (response.Command == ZkCommand.Data)
            {
                template = response.Data;
            }
            else if (response.Command == ZkCommand.PrepareData)
            {
                template = await ReceiveDataTransferCoreAsync(response, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                return null;
            }

            if (template.Length == 0)
            {
                return null;
            }

            template = template[..^1];
            if (template.Length >= 6 && template.AsSpan(^6).SequenceEqual(new byte[6]))
            {
                template = template[..^6];
            }

            return new ZkFinger(uid, fingerId, 1, template);
        }
        finally
        {
            _commandLock.Release();
        }
    }

    /// <summary>Reads one fingerprint template for an external user ID.</summary>
    /// <param name="userId">External/PIN identifier from the user record.</param>
    /// <param name="fingerId">Finger slot number, from 0 through 9.</param>
    /// <param name="cancellationToken">Token used to cancel the user and template reads.</param>
    /// <returns>The template, or <see langword="null"/> when the user or template is absent.</returns>
    public async Task<ZkFinger?> GetUserTemplateByIdAsync(
        string userId,
        byte fingerId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        var users = await GetUsersAsync(cancellationToken).ConfigureAwait(false);
        var user = users.FirstOrDefault(item => string.Equals(item.UserId, userId, StringComparison.Ordinal));
        return user is null
            ? null
            : await GetUserTemplateAsync(user.Uid, fingerId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes one fingerprint template by user UID and finger slot.</summary>
    /// <param name="uid">Device-internal user index.</param>
    /// <param name="fingerId">Finger slot number, from 0 through 9.</param>
    /// <param name="cancellationToken">Token used to cancel the command.</param>
    /// <returns><see langword="true"/> if the device accepts the delete; otherwise <see langword="false"/>.</returns>
    /// <remarks>This operation deletes biometric data from the device.</remarks>
    public async Task<bool> DeleteUserTemplateAsync(
        ushort uid,
        byte fingerId,
        CancellationToken cancellationToken = default)
    {
        if (fingerId > 9)
        {
            throw new ArgumentOutOfRangeException(nameof(fingerId), "Finger slots range from 0 through 9.");
        }

        var request = new byte[3];
        BinaryPrimitives.WriteUInt16LittleEndian(request, uid);
        request[2] = fingerId;
        return await TryCommandAsync(ZkCommand.DeleteUserTemplate, request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes one fingerprint template by external user ID.</summary>
    /// <param name="userId">External/PIN identifier from the user record.</param>
    /// <param name="fingerId">Finger slot number, from 0 through 9.</param>
    /// <param name="cancellationToken">Token used to cancel the user lookup or delete.</param>
    /// <returns><see langword="true"/> if a matching user/template was deleted; otherwise <see langword="false"/>.</returns>
    public async Task<bool> DeleteUserTemplateByIdAsync(
        string userId,
        byte fingerId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        var users = await GetUsersAsync(cancellationToken).ConfigureAwait(false);
        var user = users.FirstOrDefault(item => string.Equals(item.UserId, userId, StringComparison.Ordinal));
        return user is not null && await DeleteUserTemplateAsync(user.Uid, fingerId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Saves one user and its fingerprint templates using the high-rate transfer protocol.</summary>
    /// <param name="user">User record to create or update.</param>
    /// <param name="fingers">Templates to associate with the user.</param>
    /// <param name="cancellationToken">Token used to cancel the transfer.</param>
    /// <remarks>This writes user and biometric data to the device.</remarks>
    public Task SaveUserTemplateAsync(
        ZkUser user,
        IReadOnlyList<ZkFinger> fingers,
        CancellationToken cancellationToken = default) =>
        SaveUserTemplatesAsync([new ZkUserTemplates(user, fingers)], cancellationToken);

    /// <summary>Saves multiple users and fingerprint templates using the high-rate transfer protocol.</summary>
    /// <param name="userTemplates">Users and the templates to store for each.</param>
    /// <param name="cancellationToken">Token used to cancel the transfer.</param>
    /// <remarks>This writes user and biometric data to the device. Validate data and test on a non-production terminal first.</remarks>
    public async Task SaveUserTemplatesAsync(
        IReadOnlyList<ZkUserTemplates> userTemplates,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(userTemplates);
        ThrowIfDisposed();
        await _commandLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            var userData = new MemoryStream();
            var tableData = new MemoryStream();
            var templateData = new MemoryStream();
            uint templateOffset = 0;

            foreach (var entry in userTemplates)
            {
                ArgumentNullException.ThrowIfNull(entry);
                ArgumentNullException.ThrowIfNull(entry.User);
                ArgumentNullException.ThrowIfNull(entry.Fingers);
                var userRecord = EncodeBulkUser(entry.User, _userPacketSize == 28 ? 28 : 72);
                await userData.WriteAsync(userRecord, cancellationToken).ConfigureAwait(false);

                foreach (var finger in entry.Fingers)
                {
                    ArgumentNullException.ThrowIfNull(finger);
                    if (finger.FingerId > 9)
                    {
                        throw new ArgumentOutOfRangeException(nameof(userTemplates), "Finger slots range from 0 through 9.");
                    }

                    if (finger.Template.Length > ushort.MaxValue)
                    {
                        throw new ArgumentOutOfRangeException(nameof(userTemplates), "A fingerprint template cannot exceed 65535 bytes.");
                    }

                    var fingerData = new byte[sizeof(ushort) + finger.Template.Length];
                    BinaryPrimitives.WriteUInt16LittleEndian(fingerData, checked((ushort)finger.Template.Length));
                    finger.Template.CopyTo(fingerData, sizeof(ushort));

                    var tableEntry = new byte[8];
                    tableEntry[0] = 2;
                    BinaryPrimitives.WriteUInt16LittleEndian(tableEntry.AsSpan(1, 2), entry.User.Uid);
                    tableEntry[3] = checked((byte)(0x10 + finger.FingerId));
                    BinaryPrimitives.WriteUInt32LittleEndian(tableEntry.AsSpan(4, 4), templateOffset);
                    await tableData.WriteAsync(tableEntry, cancellationToken).ConfigureAwait(false);
                    await templateData.WriteAsync(fingerData, cancellationToken).ConfigureAwait(false);
                    templateOffset = checked(templateOffset + (uint)fingerData.Length);
                }
            }

            var header = new byte[12];
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0, 4), checked((uint)userData.Length));
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4, 4), checked((uint)tableData.Length));
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8, 4), checked((uint)templateData.Length));
            using var transfer = new MemoryStream();
            await transfer.WriteAsync(header, cancellationToken).ConfigureAwait(false);
            await transfer.WriteAsync(userData.ToArray(), cancellationToken).ConfigureAwait(false);
            await transfer.WriteAsync(tableData.ToArray(), cancellationToken).ConfigureAwait(false);
            await transfer.WriteAsync(templateData.ToArray(), cancellationToken).ConfigureAwait(false);

            await SendWithBufferCoreAsync(transfer.ToArray(), cancellationToken).ConfigureAwait(false);
            byte[] finalize = [12, 0, 0, 0, 0, 0, 8, 0];
            var saved = await SendCommandCoreAsync(
                ZkCommand.SaveUserTemplates,
                finalize,
                cancellationToken).ConfigureAwait(false);
            EnsureSuccessful(saved, ZkCommand.SaveUserTemplates);
            var refreshed = await SendCommandCoreAsync(
                ZkCommand.RefreshData,
                ReadOnlyMemory<byte>.Empty,
                cancellationToken).ConfigureAwait(false);
            EnsureSuccessful(refreshed, ZkCommand.RefreshData);
        }
        finally
        {
            _commandLock.Release();
        }
    }

    /// <summary>Reads all attendance records stored on the device.</summary>
    /// <remarks>The protocol has no server-side date filter; this downloads the whole attendance table.</remarks>
    /// <param name="cancellationToken">Token used to cancel the bulk read.</param>
    /// <returns>Attendance rows with raw status/punch values and device-local timestamps.</returns>
    public async Task<IReadOnlyList<ZkAttendance>> GetAttendanceAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _commandLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            var memory = await GetMemoryInfoCoreAsync(cancellationToken).ConfigureAwait(false);
            if (memory.AttendanceRecords == 0)
            {
                return Array.Empty<ZkAttendance>();
            }

            var users = await GetUsersCoreAsync(memory, cancellationToken).ConfigureAwait(false);
            var data = await ReadWithBufferCoreAsync(
                ZkCommand.ReadAttendanceLog,
                ZkDataFunction.AttendanceLog,
                cancellationToken).ConfigureAwait(false);
            return ZkRecordCodec.DecodeAttendance(data, memory.AttendanceRecords, users, _encoding);
        }
        finally
        {
            _commandLock.Release();
        }
    }

    /// <summary>Sets the device clock to the supplied local date and time.</summary>
    /// <param name="timestamp">Local wall-clock date/time; its time-zone kind/offset is not sent to the device.</param>
    /// <param name="cancellationToken">Token used to cancel the command.</param>
    /// <remarks>This changes the device clock. Supported years are 2000 through 2099.</remarks>
    public async Task SetTimeAsync(DateTime timestamp, CancellationToken cancellationToken = default)
    {
        if (timestamp.Year is < 2000 or > 2099)
        {
            throw new ArgumentOutOfRangeException(nameof(timestamp), "Device clock values must be in the range 2000 through 2099.");
        }

        var encoded = checked((uint)(
            (((timestamp.Year % 100) * 12 * 31 + ((timestamp.Month - 1) * 31) + timestamp.Day - 1) * 86400)
            + (timestamp.Hour * 3600)
            + (timestamp.Minute * 60)
            + timestamp.Second));
        var data = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(data, encoded);
        _ = await ExecuteCommandAsync(ZkCommand.SetTime, data, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Enables normal device activity after a maintenance operation.</summary>
    /// <param name="cancellationToken">Token used to cancel the command.</param>
    public async Task EnableDeviceAsync(CancellationToken cancellationToken = default)
    {
        _ = await ExecuteCommandAsync(ZkCommand.EnableDevice, cancellationToken: cancellationToken).ConfigureAwait(false);
        IsEnabled = true;
    }

    /// <summary>Disables normal device activity while a maintenance operation is performed.</summary>
    /// <param name="cancellationToken">Token used to cancel the command.</param>
    /// <remarks>While disabled, normal device interaction may be unavailable to users.</remarks>
    public async Task DisableDeviceAsync(CancellationToken cancellationToken = default)
    {
        _ = await ExecuteCommandAsync(ZkCommand.DisableDevice, cancellationToken: cancellationToken).ConfigureAwait(false);
        IsEnabled = false;
    }

    /// <summary>Queries the device's door/lock state.</summary>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    /// <returns><see langword="true"/> when the device acknowledges the query; the state payload is not decoded.</returns>
    public async Task<bool> GetLockStateAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _commandLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            var response = await SendCommandCoreAsync(
                ZkCommand.DoorState,
                ReadOnlyMemory<byte>.Empty,
                cancellationToken).ConfigureAwait(false);
            return response.Command == ZkCommand.AckOk;
        }
        finally
        {
            _commandLock.Release();
        }
    }

    /// <summary>Requests the device to unlock its door for the specified number of seconds.</summary>
    /// <param name="seconds">Duration in seconds; defaults to 3 seconds.</param>
    /// <param name="cancellationToken">Token used to cancel the command.</param>
    /// <remarks>This actuates a physical door relay where supported.</remarks>
    public async Task UnlockAsync(int seconds = 3, CancellationToken cancellationToken = default)
    {
        if (seconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }

        var data = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(data, checked((uint)seconds * 10));
        _ = await ExecuteCommandAsync(ZkCommand.Unlock, data, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Plays a device voice prompt.</summary>
    /// <param name="index">Prompt index supported by the device firmware; defaults to 0.</param>
    /// <param name="cancellationToken">Token used to cancel the command.</param>
    /// <returns><see langword="true"/> if the device accepts the prompt command.</returns>
    public async Task<bool> TestVoiceAsync(int index = 0, CancellationToken cancellationToken = default)
    {
        if (index < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        var data = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(data, (uint)index);
        return await TryCommandAsync(ZkCommand.TestVoice, data, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes a message to a device LCD line.</summary>
    /// <param name="lineNumber">Device-specific line number.</param>
    /// <param name="text">Text encoded with <see cref="ZkClientOptions.EncodingName"/>.</param>
    /// <param name="cancellationToken">Token used to cancel the command.</param>
    public async Task WriteLcdAsync(int lineNumber, string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (lineNumber is < short.MinValue or > short.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(lineNumber));
        }

        var textBytes = _encoding.GetBytes(text);
        var data = new byte[4 + textBytes.Length];
        BinaryPrimitives.WriteInt16LittleEndian(data, (short)lineNumber);
        data[2] = 0;
        data[3] = (byte)' ';
        textBytes.CopyTo(data, 4);
        _ = await ExecuteCommandAsync(ZkCommand.WriteLcd, data, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Clears the device LCD.</summary>
    /// <param name="cancellationToken">Token used to cancel the command.</param>
    public async Task ClearLcdAsync(CancellationToken cancellationToken = default) =>
        _ = await ExecuteCommandAsync(ZkCommand.ClearLcd, cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>Registers the event types to receive on this connection.</summary>
    /// <param name="flags">Bitwise combination of <see cref="ZkEventFlags"/> values.</param>
    /// <param name="cancellationToken">Token used to cancel the command.</param>
    public async Task RegisterEventsAsync(ZkEventFlags flags, CancellationToken cancellationToken = default)
    {
        var data = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(data, (uint)flags);
        _ = await ExecuteCommandAsync(ZkCommand.RegisterEvent, data, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Starts the device's verification mode.</summary>
    /// <param name="cancellationToken">Token used to cancel the command.</param>
    public async Task VerifyUserAsync(CancellationToken cancellationToken = default) =>
        _ = await ExecuteCommandAsync(ZkCommand.StartVerify, cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>Cancels a pending enrollment or capture request.</summary>
    /// <param name="cancellationToken">Token used to cancel the command.</param>
    /// <returns><see langword="true"/> if the device accepts the cancellation.</returns>
    public Task<bool> CancelCaptureAsync(CancellationToken cancellationToken = default) =>
        TryCommandAsync(ZkCommand.CancelCapture, ReadOnlyMemory<byte>.Empty, cancellationToken);

    /// <summary>Refreshes device-side cached data after a user or template update.</summary>
    /// <param name="cancellationToken">Token used to cancel the command.</param>
    public async Task RefreshDataAsync(CancellationToken cancellationToken = default) =>
        _ = await ExecuteCommandAsync(ZkCommand.RefreshData, cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>Enables the device's legacy SDK build compatibility option.</summary>
    /// <param name="cancellationToken">Token used to cancel the option write.</param>
    /// <returns><see langword="true"/> if accepted; otherwise <see langword="false"/>.</returns>
    public async Task<bool> SetSdkBuildCompatibilityAsync(CancellationToken cancellationToken = default) =>
        await TryCommandAsync(
            ZkCommand.WriteOption,
            Encoding.ASCII.GetBytes("SDKBuild=1"),
            cancellationToken).ConfigureAwait(false);

    /// <summary>Clears the device's temporary transfer buffer, not its stored records.</summary>
    /// <param name="cancellationToken">Token used to cancel the command.</param>
    public async Task FreeDataBufferAsync(CancellationToken cancellationToken = default) =>
        _ = await ExecuteCommandAsync(ZkCommand.FreeData, cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>Creates or updates a user record on the device.</summary>
    /// <param name="user">User fields to write; UID selects the device record.</param>
    /// <param name="cancellationToken">Token used to cancel the write or refresh command.</param>
    /// <remarks>This changes stored device data. Password and card fields are sent to the terminal.</remarks>
    public async Task SetUserAsync(ZkUser user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        var data = EncodeUser(user, _userPacketSize == 28 ? 28 : 72);
        _ = await ExecuteCommandAsync(ZkCommand.WriteUser, data, cancellationToken).ConfigureAwait(false);
        await RefreshDataAsync(cancellationToken).ConfigureAwait(false);
        if (_nextUid == user.Uid)
        {
            _nextUid++;
        }

        if (_nextUserId == user.UserId)
        {
            _nextUserId = _nextUid.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Creates a user, allocating the next UID when one is not specified.</summary>
    /// <param name="name">Display name to store.</param>
    /// <param name="privilege">Device privilege token. Only ordinary-user and administrator values are preserved by the device encoder.</param>
    /// <param name="password">Device user password; sensitive credential data.</param>
    /// <param name="groupId">Device group identifier.</param>
    /// <param name="userId">External/PIN identifier; defaults to the selected UID.</param>
    /// <param name="card">Card number.</param>
    /// <param name="uid">Optional device UID. When omitted, the client reads users and selects the next available UID.</param>
    /// <param name="cancellationToken">Token used to cancel lookup or write operations.</param>
    /// <returns>The user record submitted to the device.</returns>
    /// <remarks>This writes sensitive data to the device. Validate against a test terminal before production use.</remarks>
    public async Task<ZkUser> CreateUserAsync(
        string name,
        byte privilege = 0,
        string password = "",
        string groupId = "",
        string? userId = null,
        uint card = 0,
        ushort? uid = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (uid is null)
        {
            _ = await GetUsersAsync(cancellationToken).ConfigureAwait(false);
            if (_nextUid > ushort.MaxValue)
            {
                throw new ZkResponseException("The device has no available 16-bit user UID.");
            }

            uid = (ushort)_nextUid;
        }

        var effectiveUserId = string.IsNullOrEmpty(userId)
            ? uid.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : userId;
        var user = new ZkUser(uid.Value, name, privilege, password, groupId, effectiveUserId, card);
        await SetUserAsync(user, cancellationToken).ConfigureAwait(false);
        return user;
    }

    /// <summary>Deletes a device user by numeric UID.</summary>
    /// <param name="uid">Device-internal user index to delete.</param>
    /// <param name="cancellationToken">Token used to cancel the delete or refresh command.</param>
    /// <remarks>This permanently deletes the user and cannot be undone by this client.</remarks>
    public async Task DeleteUserAsync(ushort uid, CancellationToken cancellationToken = default)
    {
        var data = new byte[sizeof(ushort)];
        BinaryPrimitives.WriteUInt16LittleEndian(data, uid);
        _ = await ExecuteCommandAsync(ZkCommand.DeleteUser, data, cancellationToken).ConfigureAwait(false);
        await RefreshDataAsync(cancellationToken).ConfigureAwait(false);
        if (uid == _nextUid - 1)
        {
            _nextUid = uid;
            _nextUserId = uid.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Deletes a device user by its external user ID.</summary>
    /// <param name="userId">External/PIN identifier to locate.</param>
    /// <param name="cancellationToken">Token used to cancel lookup or delete operations.</param>
    /// <returns><see langword="true"/> if a matching user was deleted; otherwise <see langword="false"/>.</returns>
    /// <remarks>This permanently deletes the user and cannot be undone by this client.</remarks>
    public async Task<bool> DeleteUserByIdAsync(string userId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        var users = await GetUsersAsync(cancellationToken).ConfigureAwait(false);
        var user = users.FirstOrDefault(item => string.Equals(item.UserId, userId, StringComparison.Ordinal));
        if (user is null)
        {
            return false;
        }

        await DeleteUserAsync(user.Uid, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Starts fingerprint enrollment on the device and waits for the enrollment result.
    /// This changes device state and prompts a person to interact with the sensor.
    /// </summary>
    /// <param name="uid">Device-internal user index.</param>
    /// <param name="fingerId">Finger slot number, from 0 through 9.</param>
    /// <param name="userId">External/PIN ID; looked up from the user list when omitted.</param>
    /// <param name="enrollmentTimeout">Maximum wait for each enrollment event; defaults to 60 seconds.</param>
    /// <param name="cancellationToken">Token used to cancel enrollment and trigger best-effort cleanup.</param>
    /// <returns>The success state reported by the enrollment event sequence. Verify the stored template separately on firmware with inconsistent event reporting.</returns>
    /// <remarks>Enrollment changes the terminal's current mode and requires a person at the device.</remarks>
    public async Task<bool> EnrollUserAsync(
        ushort uid,
        byte fingerId = 0,
        string? userId = null,
        TimeSpan? enrollmentTimeout = null,
        CancellationToken cancellationToken = default)
    {
        if (fingerId > 9)
        {
            throw new ArgumentOutOfRangeException(nameof(fingerId), "Finger slots range from 0 through 9.");
        }

        if (string.IsNullOrEmpty(userId))
        {
            var users = await GetUsersAsync(cancellationToken).ConfigureAwait(false);
            userId = users.FirstOrDefault(user => user.Uid == uid)?.UserId;
            if (string.IsNullOrEmpty(userId))
            {
                return false;
            }
        }

        var timeout = enrollmentTimeout ?? TimeSpan.FromSeconds(60);
        if (timeout <= TimeSpan.Zero && timeout != System.Threading.Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(enrollmentTimeout));
        }

        ThrowIfDisposed();
        await _commandLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            _ = await SendCommandCoreAsync(
                ZkCommand.CancelCapture,
                ReadOnlyMemory<byte>.Empty,
                cancellationToken).ConfigureAwait(false);
            var enrollmentRequest = EncodeEnrollmentRequest(userId, fingerId);
            var start = await SendCommandCoreAsync(
                ZkCommand.StartEnroll,
                enrollmentRequest,
                cancellationToken).ConfigureAwait(false);
            EnsureSuccessful(start, ZkCommand.StartEnroll);

            var attempts = 3;
            var completed = false;
            while (attempts > 0)
            {
                var firstResult = await ReceiveEnrollmentResultAsync(timeout, cancellationToken).ConfigureAwait(false);
                if (firstResult is 0 or 4 or 6)
                {
                    break;
                }

                var secondResult = await ReceiveEnrollmentResultAsync(timeout, cancellationToken).ConfigureAwait(false);
                if (secondResult is 4 or 6)
                {
                    break;
                }

                if (secondResult == 0x64)
                {
                    attempts--;
                }
            }

            if (attempts == 0)
            {
                completed = await ReceiveEnrollmentResultAsync(timeout, cancellationToken).ConfigureAwait(false) == 0;
            }

            return completed;
        }
        finally
        {
            try
            {
                if (_transport is not null && IsConnected)
                {
                    await TrySendCommandCoreAsync(ZkCommand.RegisterEvent, new byte[4]).ConfigureAwait(false);
                    await TrySendCommandCoreAsync(ZkCommand.CancelCapture, ReadOnlyMemory<byte>.Empty).ConfigureAwait(false);
                    await TrySendCommandCoreAsync(ZkCommand.StartVerify, ReadOnlyMemory<byte>.Empty).ConfigureAwait(false);
                }
            }
            finally
            {
                _commandLock.Release();
            }
        }
    }

    /// <summary>Clears all attendance records from the device.</summary>
    /// <param name="cancellationToken">Token used to cancel the command.</param>
    /// <remarks>This permanently deletes the attendance log. Read and back up required records first.</remarks>
    public async Task ClearAttendanceAsync(CancellationToken cancellationToken = default) =>
        _ = await ExecuteCommandAsync(ZkCommand.ClearAttendanceLog, cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// DANGER: erases all user, attendance, and fingerprint data from the device.
    /// This operation cannot be undone.
    /// </summary>
    /// <param name="cancellationToken">Token used to cancel the command.</param>
    public async Task ClearAllDataAsync(CancellationToken cancellationToken = default)
    {
        _ = await ExecuteCommandAsync(ZkCommand.ClearData, cancellationToken: cancellationToken).ConfigureAwait(false);
        _nextUid = 1;
        _nextUserId = "1";
    }

    /// <summary>
    /// Streams live attendance events. A <see langword="null"/> item indicates that no
    /// event arrived before the polling timeout. This operation holds the client session
    /// for the lifetime of the enumeration; do not issue other commands concurrently.
    /// </summary>
    /// <param name="pollTimeout">Maximum time to wait for an event before yielding <see langword="null"/>; defaults to 10 seconds.</param>
    /// <param name="cancellationToken">Token used to stop the stream and restore capture/event state.</param>
    /// <returns>An asynchronous stream of attendance events and timeout ticks.</returns>
    /// <remarks>Starts verification mode and registers attendance events. Dispose/break the enumeration to unregister and restore the previous enabled state.</remarks>
    public async IAsyncEnumerable<ZkAttendance?> LiveCaptureAsync(
        TimeSpan? pollTimeout = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var timeout = pollTimeout ?? TimeSpan.FromSeconds(10);
        if (timeout <= TimeSpan.Zero && timeout != System.Threading.Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(pollTimeout));
        }

        ThrowIfDisposed();
        await _commandLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        var wasEnabled = IsEnabled;
        var cleanupRequired = false;
        try
        {
            EnsureConnected();
            var memory = await GetMemoryInfoCoreAsync(cancellationToken).ConfigureAwait(false);
            var users = await GetUsersCoreAsync(memory, cancellationToken).ConfigureAwait(false);

            cleanupRequired = true;
            _ = await SendCommandCoreAsync(
                ZkCommand.CancelCapture,
                ReadOnlyMemory<byte>.Empty,
                cancellationToken).ConfigureAwait(false);
            var verify = await SendCommandCoreAsync(
                ZkCommand.StartVerify,
                ReadOnlyMemory<byte>.Empty,
                cancellationToken).ConfigureAwait(false);
            EnsureSuccessful(verify, ZkCommand.StartVerify);
            if (!IsEnabled)
            {
                var enabled = await SendCommandCoreAsync(
                    ZkCommand.EnableDevice,
                    ReadOnlyMemory<byte>.Empty,
                    cancellationToken).ConfigureAwait(false);
                EnsureSuccessful(enabled, ZkCommand.EnableDevice);
                IsEnabled = true;
            }

            await RegisterEventsCoreAsync(ZkEventFlags.Attendance, cancellationToken).ConfigureAwait(false);
            while (true)
            {
                ZkPacket? packet = null;
                try
                {
                    using var pollCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    pollCancellation.CancelAfter(timeout);
                    packet = await ReceivePacketCoreAsync(pollCancellation.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // Polling timeout: surface a null item and continue listening.
                }
                catch (ZkNetworkException exception) when (exception.InnerException is OperationCanceledException)
                {
                    // The transport's own timeout elapsed before the polling token.
                }

                if (packet is null)
                {
                    yield return null;
                    continue;
                }

                await SendAcknowledgementCoreAsync(cancellationToken).ConfigureAwait(false);
                if (packet.Command != ZkCommand.RegisterEvent)
                {
                    continue;
                }

                var events = ZkRecordCodec.DecodeLiveEvents(packet.Data, users, _encoding);
                foreach (var attendance in events)
                {
                    yield return attendance;
                }
            }
        }
        finally
        {
            try
            {
                if (cleanupRequired && _transport is not null && IsConnected)
                {
                    try
                    {
                        await RegisterEventsCoreAsync(ZkEventFlags.None, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (ZkException)
                    {
                        // A disconnect can race cleanup; preserve the original iterator result.
                    }

                    if (!wasEnabled)
                    {
                        try
                        {
                            var disabled = await SendCommandCoreAsync(
                                ZkCommand.DisableDevice,
                                ReadOnlyMemory<byte>.Empty,
                                CancellationToken.None).ConfigureAwait(false);
                            if (IsSuccessful(disabled.Command))
                            {
                                IsEnabled = false;
                            }
                        }
                        catch (ZkException)
                        {
                            // Best-effort restore of the state recorded before capture.
                        }
                    }
                }
            }
            finally
            {
                _commandLock.Release();
            }
        }
    }

    /// <summary>Restarts the device and closes the current session.</summary>
    /// <param name="cancellationToken">Token used to cancel the restart command.</param>
    /// <remarks>The device becomes temporarily unreachable while rebooting.</remarks>
    public Task RestartAsync(CancellationToken cancellationToken = default) =>
        SendTerminalCommandAsync(ZkCommand.Restart, cancellationToken);

    /// <summary>Powers off the device and closes the current session.</summary>
    /// <param name="cancellationToken">Token used to cancel the power-off command.</param>
    /// <remarks>The device will require physical or external intervention to power back on.</remarks>
    public Task PowerOffAsync(CancellationToken cancellationToken = default) =>
        SendTerminalCommandAsync(ZkCommand.PowerOff, cancellationToken);

    private async Task<ZkMemoryInfo> GetMemoryInfoCoreAsync(CancellationToken cancellationToken)
    {
        var response = await SendCommandCoreAsync(
            ZkCommand.GetFreeSizes,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken).ConfigureAwait(false);
        EnsureSuccessful(response, ZkCommand.GetFreeSizes);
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

    private async Task<IReadOnlyList<ZkUser>> GetUsersCoreAsync(
        ZkMemoryInfo memory,
        CancellationToken cancellationToken)
    {
        if (memory.Users == 0)
        {
            _nextUid = 1;
            _nextUserId = "1";
            return Array.Empty<ZkUser>();
        }

        var data = await ReadWithBufferCoreAsync(
            ZkCommand.ReadUserTemplate,
            ZkDataFunction.User,
            cancellationToken).ConfigureAwait(false);
        if (data.Length >= sizeof(uint))
        {
            var totalLength = BinaryPrimitives.ReadUInt32LittleEndian(data);
            if (totalLength % memory.Users == 0)
            {
                _userPacketSize = checked((int)(totalLength / memory.Users));
            }
        }

        var users = ZkRecordCodec.DecodeUsers(data, memory.Users, _encoding);

        var maxUid = users.Max(user => (int)user.Uid);
        _nextUid = maxUid + 1;
        _nextUserId = _nextUid.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var existingUserIds = users.Select(user => user.UserId).ToHashSet(StringComparer.Ordinal);
        while (existingUserIds.Contains(_nextUserId))
        {
            _nextUid++;
            _nextUserId = _nextUid.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return users;
    }

    private async Task<byte[]> ReadWithBufferCoreAsync(
        ZkCommand command,
        ZkDataFunction function,
        CancellationToken cancellationToken)
    {
        var request = new byte[11];
        request[0] = 1;
        BinaryPrimitives.WriteInt16LittleEndian(request.AsSpan(1, 2), (short)command);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(3, 4), (int)function);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(7, 4), 0);

        var response = await SendCommandCoreAsync(
            ZkCommand.PrepareBuffer,
            request,
            cancellationToken).ConfigureAwait(false);
        if (command == ZkCommand.ReadAttendanceLog && (ushort)response.Command == 0x137d)
        {
            return await ReadAttendanceDirectCoreAsync(cancellationToken).ConfigureAwait(false);
        }

        EnsureSuccessful(response, ZkCommand.PrepareBuffer);
        if (response.Command == ZkCommand.Data)
        {
            return response.Data;
        }

        if (response.Data.Length < 5)
        {
            throw new ZkProtocolException("The buffered read response is missing its 4-byte data size.");
        }

        var totalLength = BinaryPrimitives.ReadUInt32LittleEndian(response.Data.AsSpan(1, 4));
        if (totalLength > 256 * 1024 * 1024)
        {
            throw new ZkProtocolException($"The buffered read size is unreasonable: {totalLength} bytes.");
        }

        using var buffer = new MemoryStream(checked((int)totalLength));
        var chunkSize = _options.ForceUdp ? 16 * 1024 : 0xffc0;
        var offset = 0;
        while (offset < totalLength)
        {
            var requestedSize = (int)Math.Min((uint)chunkSize, totalLength - (uint)offset);
            var readRequest = new byte[8];
            BinaryPrimitives.WriteInt32LittleEndian(readRequest.AsSpan(0, 4), offset);
            BinaryPrimitives.WriteInt32LittleEndian(readRequest.AsSpan(4, 4), requestedSize);
            var chunkResponse = await SendCommandCoreAsync(
                ZkCommand.ReadBuffer,
                readRequest,
                cancellationToken).ConfigureAwait(false);

            byte[] chunk;
            if (chunkResponse.Command == ZkCommand.Data)
            {
                chunk = chunkResponse.Data;
            }
            else if (chunkResponse.Command == ZkCommand.PrepareData)
            {
                chunk = await ReceiveDataTransferCoreAsync(chunkResponse, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                throw new ZkResponseException(
                    $"Buffered read chunk at {offset} failed with response 0x{(ushort)chunkResponse.Command:X4}.");
            }

            if (chunk.Length < requestedSize)
            {
                throw new ZkProtocolException(
                    $"Buffered read returned {chunk.Length} bytes for a {requestedSize}-byte request.");
            }

            if (chunk.Length > requestedSize)
            {
                chunk = chunk[..requestedSize];
            }

            await buffer.WriteAsync(chunk, cancellationToken).ConfigureAwait(false);
            offset += chunk.Length;
        }

        var freeResponse = await SendCommandCoreAsync(
            ZkCommand.FreeData,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken).ConfigureAwait(false);
        EnsureSuccessful(freeResponse, ZkCommand.FreeData);
        return buffer.ToArray();
    }

    private async Task<byte[]> ReadAttendanceDirectCoreAsync(CancellationToken cancellationToken)
    {
        var response = await SendCommandCoreAsync(
            ZkCommand.ReadAttendanceLog,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken).ConfigureAwait(false);

        byte[] payload = response.Command switch
        {
            ZkCommand.Data or ZkCommand.AckData or ZkCommand.AckOk => response.Data,
            ZkCommand.PrepareData => await ReceiveDataTransferCoreAsync(response, cancellationToken).ConfigureAwait(false),
            _ => throw new ZkResponseException(
                $"Direct attendance read failed with response 0x{(ushort)response.Command:X4}.")
        };

        if (response.Command == ZkCommand.PrepareData)
        {
            var freeResponse = await SendCommandCoreAsync(
                ZkCommand.FreeData,
                ReadOnlyMemory<byte>.Empty,
                cancellationToken).ConfigureAwait(false);
            EnsureSuccessful(freeResponse, ZkCommand.FreeData);
        }

        if (payload.Length >= sizeof(uint)
            && BinaryPrimitives.ReadUInt32LittleEndian(payload) == payload.Length - sizeof(uint))
        {
            return payload;
        }

        var wrapped = new byte[sizeof(uint) + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(wrapped, checked((uint)payload.Length));
        payload.CopyTo(wrapped, sizeof(uint));
        return wrapped;
    }

    private async Task<byte[]> ReceiveDataTransferCoreAsync(
        ZkPacket prepareResponse,
        CancellationToken cancellationToken)
    {
        if (prepareResponse.Data.Length < sizeof(uint))
        {
            throw new ZkProtocolException("The prepared data response is missing its transfer size.");
        }

        var expectedLength = BinaryPrimitives.ReadUInt32LittleEndian(prepareResponse.Data);
        if (expectedLength > 256 * 1024 * 1024)
        {
            throw new ZkProtocolException($"The prepared data size is unreasonable: {expectedLength} bytes.");
        }

        using var buffer = new MemoryStream(checked((int)expectedLength));
        while ((uint)buffer.Length < expectedLength)
        {
            var packet = await ReceivePacketCoreAsync(cancellationToken).ConfigureAwait(false);
            if (packet.Command == ZkCommand.AckOk)
            {
                throw new ZkProtocolException(
                    $"The device ended a data transfer at {buffer.Length} of {expectedLength} bytes.");
            }

            if (packet.Command != ZkCommand.Data)
            {
                throw new ZkResponseException(
                    $"Unexpected data-transfer response 0x{(ushort)packet.Command:X4}.");
            }

            var remaining = checked((int)(expectedLength - (uint)buffer.Length));
            if (packet.Data.Length == 0)
            {
                throw new ZkProtocolException("The device returned an invalid data-transfer packet length.");
            }

            var bytesToWrite = Math.Min(packet.Data.Length, remaining);
            await buffer.WriteAsync(packet.Data.AsMemory(0, bytesToWrite), cancellationToken).ConfigureAwait(false);
        }

        var acknowledgement = await ReceivePacketCoreAsync(cancellationToken).ConfigureAwait(false);
        if (acknowledgement.Command != ZkCommand.AckOk)
        {
            throw new ZkResponseException("The device did not acknowledge the completed data transfer.");
        }

        return buffer.ToArray();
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

    private async Task<int?> GetIntegerOptionAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            var value = await GetOptionAsync(key, cancellationToken).ConfigureAwait(false);
            return int.TryParse(value, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var result)
                ? result
                : null;
        }
        catch (ZkResponseException)
        {
            return null;
        }
    }

    private async Task<string> TryGetOptionAsync(
        string key,
        string fallback,
        CancellationToken cancellationToken)
    {
        try
        {
            return await GetOptionAsync(key, cancellationToken).ConfigureAwait(false);
        }
        catch (ZkResponseException)
        {
            return fallback;
        }
    }

    private async Task<bool> TryCommandAsync(
        ZkCommand command,
        ReadOnlyMemory<byte> data,
        CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        await _commandLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            var response = await SendCommandCoreAsync(command, data, cancellationToken).ConfigureAwait(false);
            return IsSuccessful(response.Command);
        }
        finally
        {
            _commandLock.Release();
        }
    }

    private async Task SendTerminalCommandAsync(ZkCommand command, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        await _commandLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            var response = await SendCommandCoreAsync(
                command,
                ReadOnlyMemory<byte>.Empty,
                cancellationToken).ConfigureAwait(false);
            EnsureSuccessful(response, command);
            IsConnected = false;
            if (_transport is not null)
            {
                await _transport.DisposeAsync().ConfigureAwait(false);
                _transport = null;
            }
            _nextUid = 1;
            _nextUserId = "1";
        }
        finally
        {
            _commandLock.Release();
        }
    }

    private byte[] EncodeUser(ZkUser user, int packetSize)
    {
        var privilege = user.Privilege is 0 or 14 ? user.Privilege : (byte)0;
        var userId = string.IsNullOrEmpty(user.UserId)
            ? user.Uid.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : user.UserId;
        if (packetSize == 28)
        {
            if (!uint.TryParse(userId, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var numericUserId))
            {
                throw new ArgumentException("The selected device user layout requires a numeric user ID.", nameof(user));
            }

            if (!byte.TryParse(user.GroupId, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var groupId))
            {
                groupId = 0;
            }

            var record = new byte[28];
            BinaryPrimitives.WriteUInt16LittleEndian(record, user.Uid);
            record[2] = privilege;
            WriteFixed(user.Password, record.AsSpan(3, 5));
            WriteFixed(user.Name, record.AsSpan(8, 8));
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(16, 4), user.Card);
            record[21] = groupId;
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(24, 4), numericUserId);
            return record;
        }

        var extended = new byte[72];
        BinaryPrimitives.WriteUInt16LittleEndian(extended, user.Uid);
        extended[2] = privilege;
        WriteFixed(user.Password, extended.AsSpan(3, 8));
        WriteFixed(user.Name, extended.AsSpan(11, 24));
        BinaryPrimitives.WriteUInt32LittleEndian(extended.AsSpan(35, 4), user.Card);
        WriteFixed(user.GroupId, extended.AsSpan(40, 7));
        WriteFixed(userId, extended.AsSpan(48, 24));
        return extended;
    }

    private byte[] EncodeBulkUser(ZkUser user, int packetSize)
    {
        var privilege = user.Privilege is 0 or 14 ? user.Privilege : (byte)0;
        var userId = string.IsNullOrEmpty(user.UserId)
            ? user.Uid.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : user.UserId;
        if (packetSize == 28)
        {
            if (!uint.TryParse(userId, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var numericUserId))
            {
                throw new ArgumentException("The selected device user layout requires a numeric user ID.", nameof(user));
            }

            if (!byte.TryParse(user.GroupId, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var groupId))
            {
                groupId = 0;
            }

            var record = new byte[29];
            record[0] = 2;
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(1, 2), user.Uid);
            record[3] = privilege;
            WriteFixed(user.Password, record.AsSpan(4, 5));
            WriteFixed(user.Name, record.AsSpan(9, 8));
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(17, 4), user.Card);
            record[22] = groupId;
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(25, 4), numericUserId);
            return record;
        }

        var extended = new byte[73];
        extended[0] = 2;
        BinaryPrimitives.WriteUInt16LittleEndian(extended.AsSpan(1, 2), user.Uid);
        extended[3] = privilege;
        WriteFixed(user.Password, extended.AsSpan(4, 8));
        WriteFixed(user.Name, extended.AsSpan(12, 24));
        BinaryPrimitives.WriteUInt32LittleEndian(extended.AsSpan(36, 4), user.Card);
        extended[40] = 1;
        WriteFixed(user.GroupId, extended.AsSpan(41, 7));
        WriteFixed(userId, extended.AsSpan(49, 24));
        return extended;
    }

    private async Task SendWithBufferCoreAsync(byte[] data, CancellationToken cancellationToken)
    {
        var cleared = await SendCommandCoreAsync(
            ZkCommand.FreeData,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken).ConfigureAwait(false);
        EnsureSuccessful(cleared, ZkCommand.FreeData);

        var size = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(size, checked((uint)data.Length));
        var prepared = await SendCommandCoreAsync(
            ZkCommand.PrepareData,
            size,
            cancellationToken).ConfigureAwait(false);
        EnsureSuccessful(prepared, ZkCommand.PrepareData);

        const int maxChunkSize = 1024;
        for (var offset = 0; offset < data.Length; offset += maxChunkSize)
        {
            var length = Math.Min(maxChunkSize, data.Length - offset);
            var sent = await SendCommandCoreAsync(
                ZkCommand.Data,
                data.AsMemory(offset, length),
                cancellationToken).ConfigureAwait(false);
            EnsureSuccessful(sent, ZkCommand.Data);
        }
    }

    private async Task RegisterEventsCoreAsync(
        ZkEventFlags flags,
        CancellationToken cancellationToken)
    {
        var data = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(data, (uint)flags);
        var response = await SendCommandCoreAsync(
            ZkCommand.RegisterEvent,
            data,
            cancellationToken).ConfigureAwait(false);
        EnsureSuccessful(response, ZkCommand.RegisterEvent);
    }

    private async Task<ushort> ReceiveEnrollmentResultAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        ZkPacket response;
        try
        {
            response = await ReceivePacketCoreAsync(timeoutSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ZkNetworkException($"Fingerprint enrollment did not complete within {timeout}.");
        }
        catch (ZkNetworkException exception) when (exception.InnerException is OperationCanceledException)
        {
            throw new ZkNetworkException($"Fingerprint enrollment did not complete within {timeout}.", exception);
        }

        await SendAcknowledgementCoreAsync(cancellationToken).ConfigureAwait(false);
        if (response.Command != ZkCommand.RegisterEvent || response.Data.Length < sizeof(ushort))
        {
            throw new ZkProtocolException("The device returned an invalid fingerprint enrollment event.");
        }

        return BinaryPrimitives.ReadUInt16LittleEndian(response.Data);
    }

    private byte[] EncodeEnrollmentRequest(string userId, byte fingerId)
    {
        if (_options.ForceUdp)
        {
            if (!uint.TryParse(userId, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var numericUserId))
            {
                throw new ArgumentException("UDP enrollment requires a numeric user ID.", nameof(userId));
            }

            var request = new byte[5];
            BinaryPrimitives.WriteUInt32LittleEndian(request, numericUserId);
            request[4] = fingerId;
            return request;
        }

        var extended = new byte[26];
        WriteFixed(userId, extended.AsSpan(0, 24));
        extended[24] = fingerId;
        extended[25] = 1;
        return extended;
    }

    private async Task TrySendCommandCoreAsync(ZkCommand command, ReadOnlyMemory<byte> data)
    {
        try
        {
            _ = await SendCommandCoreAsync(command, data, CancellationToken.None).ConfigureAwait(false);
        }
        catch (ZkException)
        {
            // Cleanup commands are best-effort and must not hide the primary result.
        }
    }

    private async Task SendAcknowledgementCoreAsync(CancellationToken cancellationToken)
    {
        var transport = _transport ?? throw new ZkConnectionException("The client is not connected.");
        var packet = ZkProtocol.CreateCommand(
            ZkCommand.AckOk,
            ReadOnlySpan<byte>.Empty,
            _sessionId,
            ushort.MaxValue - 1,
            out _);
        await transport.SendAsync(packet, cancellationToken).ConfigureAwait(false);
    }

    private void WriteFixed(string value, Span<byte> destination)
    {
        var encoded = _encoding.GetBytes(value);
        encoded.AsSpan(0, Math.Min(encoded.Length, destination.Length)).CopyTo(destination);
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
            LogDiagnostic($"send command={(ushort)command} payloadLength={data.Length}");
            await transport.SendAsync(packet, cancellationToken).ConfigureAwait(false);
            return await ReceivePacketCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ZkNetworkException($"The device did not respond within {_options.Timeout}.", exception);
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

    private async Task<ZkPacket> ReceivePacketCoreAsync(CancellationToken cancellationToken)
    {
        var transport = _transport ?? throw new ZkConnectionException("The client is not connected.");
        try
        {
            var responseBytes = await transport.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            var response = ZkProtocol.ParsePacket(responseBytes);
            _replyId = response.ReplyId;
            LogDiagnostic($"receive response={(ushort)response.Command} payloadLength={response.Data.Length}");
            return response;
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ZkNetworkException($"The device did not respond within {_options.Timeout}.", exception);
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

    private static void EnsureSuccessful(ZkPacket response, ZkCommand command)
    {
        if (!IsSuccessful(response.Command))
        {
            throw new ZkResponseException(
                $"Command {(ushort)command} failed with response 0x{(ushort)response.Command:X4}.");
        }
    }

    private void EnsureConnected()
    {
        if (!IsConnected)
        {
            throw new ZkConnectionException("Connect to a device before sending commands.");
        }
    }

    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(_disposed, this);

    private void LogDiagnostic(string message)
    {
        if (!_options.Verbose)
        {
            return;
        }

        if (_options.DiagnosticLogger is { } logger)
        {
            logger(message);
        }
        else
        {
            Console.Error.WriteLine($"[ZkTeco.Net] {message}");
        }
    }
}
