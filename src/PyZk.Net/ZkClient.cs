// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
using System.Buffers.Binary;
using System.IO;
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
    private int _userPacketSize = 72;
    private int _nextUid = 1;
    private string _nextUserId = "1";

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

    /// <summary>Reads the device's fingerprint subsystem version, if available.</summary>
    public Task<int?> GetFingerprintVersionAsync(CancellationToken cancellationToken = default) =>
        GetIntegerOptionAsync("~ZKFPVersion", cancellationToken);

    /// <summary>Reads the device's face subsystem version, if available.</summary>
    public Task<int?> GetFaceVersionAsync(CancellationToken cancellationToken = default) =>
        GetIntegerOptionAsync("ZKFaceVersion", cancellationToken);

    /// <summary>Reads the device's extended data format version, if available.</summary>
    public Task<int?> GetExtendedFormatAsync(CancellationToken cancellationToken = default) =>
        GetIntegerOptionAsync("~ExtendFmt", cancellationToken);

    /// <summary>Reads the device's extended user format version, if available.</summary>
    public Task<int?> GetUserExtendedFormatAsync(CancellationToken cancellationToken = default) =>
        GetIntegerOptionAsync("~UserExtFmt", cancellationToken);

    /// <summary>Reads whether face recognition is enabled, if the firmware exposes it.</summary>
    public Task<int?> GetFaceFunctionAsync(CancellationToken cancellationToken = default) =>
        GetIntegerOptionAsync("FaceFunOn", cancellationToken);

    /// <summary>Reads the old-firmware compatibility flag, if available.</summary>
    public Task<int?> GetCompatibleOldFirmwareAsync(CancellationToken cancellationToken = default) =>
        GetIntegerOptionAsync("CompatOldFirmware", cancellationToken);

    /// <summary>Reads device IP address, subnet mask, and gateway settings.</summary>
    public async Task<ZkNetworkParameters> GetNetworkParametersAsync(CancellationToken cancellationToken = default)
    {
        var ip = await TryGetOptionAsync("IPAddress", _options.Host, cancellationToken).ConfigureAwait(false);
        var mask = await TryGetOptionAsync("NetMask", string.Empty, cancellationToken).ConfigureAwait(false);
        var gateway = await TryGetOptionAsync("GATEIPAddress", string.Empty, cancellationToken).ConfigureAwait(false);
        return new ZkNetworkParameters(ip, mask, gateway);
    }

    /// <summary>Reads the configured PIN width.</summary>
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

    /// <summary>Reads all users stored on the device.</summary>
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
    public Task<IReadOnlyList<ZkFinger>> GetTemplatesAsync(CancellationToken cancellationToken = default) =>
        GetFingerprintsAsync(cancellationToken);

    /// <summary>Reads all attendance records stored on the device.</summary>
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
    public async Task SetTimeAsync(DateTime timestamp, CancellationToken cancellationToken = default)
    {
        if (timestamp.Year < 2000)
        {
            throw new ArgumentOutOfRangeException(nameof(timestamp), "Device clock values must be in year 2000 or later.");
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
    public async Task EnableDeviceAsync(CancellationToken cancellationToken = default)
    {
        _ = await ExecuteCommandAsync(ZkCommand.EnableDevice, cancellationToken: cancellationToken).ConfigureAwait(false);
        IsEnabled = true;
    }

    /// <summary>Disables normal device activity while a maintenance operation is performed.</summary>
    public async Task DisableDeviceAsync(CancellationToken cancellationToken = default)
    {
        _ = await ExecuteCommandAsync(ZkCommand.DisableDevice, cancellationToken: cancellationToken).ConfigureAwait(false);
        IsEnabled = false;
    }

    /// <summary>Returns whether the device reports its lock/door as open.</summary>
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
    public async Task ClearLcdAsync(CancellationToken cancellationToken = default) =>
        _ = await ExecuteCommandAsync(ZkCommand.ClearLcd, cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>Registers the event types to receive on this connection.</summary>
    public async Task RegisterEventsAsync(ZkEventFlags flags, CancellationToken cancellationToken = default)
    {
        var data = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(data, (uint)flags);
        _ = await ExecuteCommandAsync(ZkCommand.RegisterEvent, data, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Starts the device's verification mode.</summary>
    public async Task VerifyUserAsync(CancellationToken cancellationToken = default) =>
        _ = await ExecuteCommandAsync(ZkCommand.StartVerify, cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>Cancels a pending enrollment or capture request.</summary>
    public Task<bool> CancelCaptureAsync(CancellationToken cancellationToken = default) =>
        TryCommandAsync(ZkCommand.CancelCapture, ReadOnlyMemory<byte>.Empty, cancellationToken);

    /// <summary>Refreshes device-side cached data after a user or template update.</summary>
    public async Task RefreshDataAsync(CancellationToken cancellationToken = default) =>
        _ = await ExecuteCommandAsync(ZkCommand.RefreshData, cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>Clears the device's temporary transfer buffer, not its stored records.</summary>
    public async Task FreeDataBufferAsync(CancellationToken cancellationToken = default) =>
        _ = await ExecuteCommandAsync(ZkCommand.FreeData, cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>Creates or updates a user record on the device.</summary>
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

    /// <summary>Deletes a device user by numeric UID.</summary>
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

    /// <summary>Clears all attendance records from the device.</summary>
    public async Task ClearAttendanceAsync(CancellationToken cancellationToken = default) =>
        _ = await ExecuteCommandAsync(ZkCommand.ClearAttendanceLog, cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// DANGER: erases all user, attendance, and fingerprint data from the device.
    /// This operation cannot be undone.
    /// </summary>
    public async Task ClearAllDataAsync(CancellationToken cancellationToken = default)
    {
        _ = await ExecuteCommandAsync(ZkCommand.ClearData, cancellationToken: cancellationToken).ConfigureAwait(false);
        _nextUid = 1;
        _nextUserId = "1";
    }

    /// <summary>Restarts the device.</summary>
    public Task RestartAsync(CancellationToken cancellationToken = default) =>
        SendTerminalCommandAsync(ZkCommand.Restart, cancellationToken);

    /// <summary>Powers off the device.</summary>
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
            record[2] = user.Privilege;
            WriteFixed(user.Password, record.AsSpan(3, 5));
            WriteFixed(user.Name, record.AsSpan(8, 8));
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(16, 4), user.Card);
            record[21] = groupId;
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(24, 4), numericUserId);
            return record;
        }

        var extended = new byte[72];
        BinaryPrimitives.WriteUInt16LittleEndian(extended, user.Uid);
        extended[2] = user.Privilege;
        WriteFixed(user.Password, extended.AsSpan(3, 8));
        WriteFixed(user.Name, extended.AsSpan(11, 24));
        BinaryPrimitives.WriteUInt32LittleEndian(extended.AsSpan(35, 4), user.Card);
        WriteFixed(user.GroupId, extended.AsSpan(40, 7));
        WriteFixed(userId, extended.AsSpan(48, 24));
        return extended;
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
            await transport.SendAsync(packet, cancellationToken).ConfigureAwait(false);
            return await ReceivePacketCoreAsync(cancellationToken).ConfigureAwait(false);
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

    private async Task<ZkPacket> ReceivePacketCoreAsync(CancellationToken cancellationToken)
    {
        var transport = _transport ?? throw new ZkConnectionException("The client is not connected.");
        try
        {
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
}
