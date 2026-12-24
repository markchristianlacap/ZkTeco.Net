// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using ZkTeco.Net.Models;

namespace ZkTeco.Net.Protocol;

/// <summary>Parses the packed user, attendance, and fingerprint records used by ZK devices.</summary>
public static class ZkRecordCodec
{
    /// <summary>Parses user records prefixed by the device's total record byte count.</summary>
    /// <param name="data">Buffer beginning with a 32-bit little-endian total record-byte count.</param>
    /// <param name="userCount">User count reported by the device's memory counters.</param>
    /// <param name="encoding">Text encoding used by the device; defaults to UTF-8.</param>
    /// <returns>Decoded users in the order present in the buffer.</returns>
    /// <exception cref="ZkProtocolException">The size/count combination is malformed or uses an unsupported record width.</exception>
    public static IReadOnlyList<ZkUser> DecodeUsers(
        ReadOnlySpan<byte> data,
        int userCount,
        Encoding? encoding = null)
    {
        if (userCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(userCount));
        }

        if (userCount == 0)
        {
            return Array.Empty<ZkUser>();
        }

        if (data.Length < sizeof(uint))
        {
            throw new ZkProtocolException("The user data is missing its 4-byte length prefix.");
        }

        var totalLength = BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (totalLength > int.MaxValue || totalLength % userCount != 0)
        {
            throw new ZkProtocolException("The user data length is invalid for the reported user count.");
        }

        var recordSize = checked((int)(totalLength / userCount));
        if (recordSize is not (28 or 72 or 120))
        {
            throw new ZkProtocolException($"Unsupported user record size: {recordSize} bytes.");
        }

        if (data.Length - sizeof(uint) < (int)totalLength)
        {
            throw new ZkProtocolException("The user payload is shorter than its declared length.");
        }

        encoding ??= Encoding.UTF8;
        var records = data.Slice(sizeof(uint), (int)totalLength);
        var users = new List<ZkUser>(userCount);
        for (var offset = 0; offset < records.Length; offset += recordSize)
        {
            var record = records.Slice(offset, recordSize);
            users.Add(recordSize switch
            {
                28 => DecodeUser28(record, encoding),
                72 => DecodeUser72(record, encoding),
                120 => DecodeUser120(record, encoding),
                _ => throw new UnreachableException()
            });
        }

        return users;
    }

    /// <summary>Parses fingerprint templates from the device's length-prefixed database.</summary>
    /// <param name="data">Buffer beginning with a 32-bit little-endian table byte count.</param>
    /// <returns>Decoded template metadata and raw template bytes.</returns>
    /// <exception cref="ZkProtocolException">A record header or declared table length is malformed.</exception>
    public static IReadOnlyList<ZkFinger> DecodeFingerprints(ReadOnlySpan<byte> data)
    {
        if (data.Length < sizeof(uint))
        {
            throw new ZkProtocolException("The fingerprint data is missing its 4-byte length prefix.");
        }

        var totalLength = BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (totalLength > int.MaxValue || data.Length - sizeof(uint) < (int)totalLength)
        {
            throw new ZkProtocolException("The fingerprint payload is shorter than its declared length.");
        }

        var records = data.Slice(sizeof(uint), (int)totalLength);
        var fingers = new List<ZkFinger>();
        var offset = 0;
        while (offset < records.Length)
        {
            if (records.Length - offset < 6)
            {
                throw new ZkProtocolException("A fingerprint record has a truncated 6-byte header.");
            }

            var record = records[offset..];
            var recordSize = BinaryPrimitives.ReadUInt16LittleEndian(record[..2]);
            if (recordSize < 6 || recordSize > record.Length)
            {
                throw new ZkProtocolException($"Invalid fingerprint record size: {recordSize} bytes.");
            }

            var uid = BinaryPrimitives.ReadUInt16LittleEndian(record.Slice(2, 2));
            var fingerId = record[4];
            var valid = unchecked((sbyte)record[5]);
            fingers.Add(new ZkFinger(uid, fingerId, valid, record.Slice(6, recordSize - 6).ToArray()));
            offset += recordSize;
        }

        return fingers;
    }

    /// <summary>
    /// Parses attendance records using the record size inferred from the prefixed byte
    /// count and device counter. Supports the 8-, 16-, and 40-byte layouts.
    /// </summary>
    /// <param name="data">Buffer beginning with a 32-bit little-endian record byte count.</param>
    /// <param name="attendanceCount">Attendance count reported by the device.</param>
    /// <param name="users">Optional user list used to resolve device UIDs to external user IDs.</param>
    /// <param name="encoding">Text encoding for string-based rows; defaults to UTF-8.</param>
    /// <returns>Decoded attendance rows in device order.</returns>
    /// <exception cref="ZkProtocolException">The size/count combination is malformed or uses an unsupported row width.</exception>
    public static IReadOnlyList<ZkAttendance> DecodeAttendance(
        ReadOnlySpan<byte> data,
        int attendanceCount,
        IReadOnlyList<ZkUser>? users = null,
        Encoding? encoding = null)
    {
        if (attendanceCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(attendanceCount));
        }

        if (attendanceCount == 0)
        {
            return Array.Empty<ZkAttendance>();
        }

        if (data.Length < sizeof(uint))
        {
            throw new ZkProtocolException("The attendance data is missing its 4-byte length prefix.");
        }

        var totalLength = BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (totalLength > int.MaxValue || totalLength % attendanceCount != 0)
        {
            throw new ZkProtocolException("The attendance data length is invalid for the reported record count.");
        }

        var recordSize = checked((int)(totalLength / attendanceCount));
        if (recordSize is not (8 or 16 or 40))
        {
            throw new ZkProtocolException($"Unsupported attendance record size: {recordSize} bytes.");
        }

        if (data.Length - sizeof(uint) < (int)totalLength)
        {
            throw new ZkProtocolException("The attendance payload is shorter than its declared length.");
        }

        encoding ??= Encoding.UTF8;
        var records = data.Slice(sizeof(uint), (int)totalLength);
        var usersByUid = users?.ToDictionary(user => user.Uid) ?? new Dictionary<ushort, ZkUser>();
        var usersById = users?.GroupBy(user => user.UserId)
            .ToDictionary(group => group.Key, group => group.First()) ?? new Dictionary<string, ZkUser>();
        var attendances = new List<ZkAttendance>(attendanceCount);
        for (var offset = 0; offset < records.Length; offset += recordSize)
        {
            var record = records.Slice(offset, recordSize);
            attendances.Add(recordSize switch
            {
                8 => DecodeAttendance8(record, usersByUid),
                16 => DecodeAttendance16(record, usersById),
                40 => DecodeAttendance40(record, usersByUid, encoding),
                _ => throw new UnreachableException()
            });
        }

        return attendances;
    }

    /// <summary>Parses the variable-size attendance event returned by live capture.</summary>
    /// <param name="data">Raw event payload after its command header.</param>
    /// <param name="users">Optional users used to resolve device identifiers.</param>
    /// <param name="encoding">Text encoding for string-based event layouts; defaults to UTF-8.</param>
    /// <returns>One or more decoded events; an empty payload returns an empty list.</returns>
    /// <exception cref="ZkProtocolException">The event payload does not match a supported layout.</exception>
    public static IReadOnlyList<ZkAttendance> DecodeLiveEvents(
        ReadOnlySpan<byte> data,
        IReadOnlyList<ZkUser>? users = null,
        Encoding? encoding = null)
    {
        if (data.IsEmpty)
        {
            return Array.Empty<ZkAttendance>();
        }

        encoding ??= Encoding.UTF8;
        var usersById = users?.GroupBy(user => user.UserId)
            .ToDictionary(group => group.Key, group => group.First()) ?? new Dictionary<string, ZkUser>();
        var usersByUid = users?.ToDictionary(user => user.Uid) ?? new Dictionary<ushort, ZkUser>();
        var events = new List<ZkAttendance>();
        var offset = 0;
        while (offset < data.Length)
        {
            var remaining = data.Length - offset;
            var recordSize = remaining switch
            {
                10 or 12 or 14 or 32 or 36 or 37 => remaining,
                >= 52 => 52,
                _ => throw new ZkProtocolException($"Unsupported live event size: {remaining} bytes.")
            };
            var record = data.Slice(offset, recordSize);
            events.Add(DecodeLiveEventRecord(record, usersById, usersByUid, encoding));
            offset += recordSize;
        }

        return events;
    }

    /// <summary>Decodes a device-packed 4-byte date/time value.</summary>
    /// <param name="data">At least four bytes containing the packed little-endian timestamp.</param>
    /// <returns>A device-local timestamp with <see cref="DateTimeKind.Unspecified"/>.</returns>
    public static DateTime DecodePackedTime(ReadOnlySpan<byte> data)
    {
        if (data.Length < sizeof(uint))
        {
            throw new ZkProtocolException("A packed timestamp must contain at least 4 bytes.");
        }

        var value = BinaryPrimitives.ReadUInt32LittleEndian(data);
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
        return new DateTime(checked((int)value + 2000), month, day, hour, minute, second, DateTimeKind.Unspecified);
    }

    /// <summary>Decodes a device event timestamp stored as six calendar bytes.</summary>
    /// <param name="data">Six bytes in year-offset, month, day, hour, minute, second order.</param>
    /// <returns>A device-local timestamp with <see cref="DateTimeKind.Unspecified"/>.</returns>
    public static DateTime DecodeCalendarTime(ReadOnlySpan<byte> data)
    {
        if (data.Length < 6)
        {
            throw new ZkProtocolException("A calendar timestamp must contain at least 6 bytes.");
        }

        return new DateTime(data[0] + 2000, data[1], data[2], data[3], data[4], data[5], DateTimeKind.Unspecified);
    }

    private static ZkUser DecodeUser28(ReadOnlySpan<byte> record, Encoding encoding)
    {
        var uid = BinaryPrimitives.ReadUInt16LittleEndian(record[..2]);
        var privilege = record[2];
        var password = DecodeNullTerminated(record.Slice(3, 5), encoding);
        var name = DecodeNullTerminated(record.Slice(8, 8), encoding).Trim();
        var card = BinaryPrimitives.ReadUInt32LittleEndian(record.Slice(16, 4));
        var groupId = record[21].ToString(System.Globalization.CultureInfo.InvariantCulture);
        var userId = BinaryPrimitives.ReadUInt32LittleEndian(record.Slice(24, 4))
            .ToString(System.Globalization.CultureInfo.InvariantCulture);
        return new ZkUser(uid, name.Length == 0 ? $"NN-{userId}" : name, privilege, password, groupId, userId, card);
    }

    private static ZkUser DecodeUser72(ReadOnlySpan<byte> record, Encoding encoding)
    {
        var uid = BinaryPrimitives.ReadUInt16LittleEndian(record[..2]);
        var privilege = record[2];
        var password = DecodeNullTerminated(record.Slice(3, 8), encoding);
        var name = DecodeNullTerminated(record.Slice(11, 24), encoding).Trim();
        var card = BinaryPrimitives.ReadUInt32LittleEndian(record.Slice(35, 4));
        var groupId = DecodeNullTerminated(record.Slice(40, 7), encoding).Trim();
        var userId = DecodeNullTerminated(record.Slice(48, 24), encoding);
        return new ZkUser(uid, name.Length == 0 ? $"NN-{userId}" : name, privilege, password, groupId, userId, card);
    }

    private static ZkUser DecodeUser120(ReadOnlySpan<byte> record, Encoding encoding)
    {
        var uid = BinaryPrimitives.ReadUInt16LittleEndian(record[..2]);
        var privilege = record[2];
        var password = DecodeNullTerminated(record.Slice(3, 8), encoding);
        var firstName = DecodeNullTerminated(record.Slice(35, 24), encoding).Trim();
        var lastName = DecodeNullTerminated(record.Slice(59, 24), encoding).Trim();
        var name = string.Join(' ', new[] { firstName, lastName }.Where(value => value.Length > 0));
        var card = BinaryPrimitives.ReadUInt32LittleEndian(record.Slice(83, 4));
        var userId = DecodeNullTerminated(record.Slice(96, 24), encoding).Trim();
        return new ZkUser(uid, name.Length == 0 ? $"NN-{userId}" : name, privilege, password, string.Empty, userId, card);
    }

    private static ZkAttendance DecodeAttendance8(ReadOnlySpan<byte> record, IReadOnlyDictionary<ushort, ZkUser> users)
    {
        var uid = BinaryPrimitives.ReadUInt16LittleEndian(record[..2]);
        var userId = users.TryGetValue(uid, out var user)
            ? user.UserId
            : uid.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return new ZkAttendance(
            userId,
            DecodePackedTime(record.Slice(3, 4)),
            record[2],
            record[7],
            uid);
    }

    private static ZkAttendance DecodeAttendance16(ReadOnlySpan<byte> record, IReadOnlyDictionary<string, ZkUser> users)
    {
        var userId = BinaryPrimitives.ReadUInt32LittleEndian(record[..4])
            .ToString(System.Globalization.CultureInfo.InvariantCulture);
        var user = users.GetValueOrDefault(userId);
        return new ZkAttendance(
            userId,
            DecodePackedTime(record.Slice(4, 4)),
            record[8],
            record[9],
            user?.Uid ?? 0);
    }

    private static ZkAttendance DecodeAttendance40(
        ReadOnlySpan<byte> record,
        IReadOnlyDictionary<ushort, ZkUser> users,
        Encoding encoding)
    {
        var uid = BinaryPrimitives.ReadUInt16LittleEndian(record[..2]);
        var userId = DecodeNullTerminated(record.Slice(2, 24), encoding);
        if (userId.Length == 0 && users.TryGetValue(uid, out var user))
        {
            userId = user.UserId;
        }

        return new ZkAttendance(
            userId,
            DecodePackedTime(record.Slice(27, 4)),
            record[26],
            record[31],
            uid);
    }

    private static ZkAttendance DecodeLiveEventRecord(
        ReadOnlySpan<byte> record,
        IReadOnlyDictionary<string, ZkUser> usersById,
        IReadOnlyDictionary<ushort, ZkUser> usersByUid,
        Encoding encoding)
    {
        string userId;
        ushort uid;
        byte status;
        byte punch;
        ReadOnlySpan<byte> timestamp;

        switch (record.Length)
        {
            case 10:
                uid = BinaryPrimitives.ReadUInt16LittleEndian(record[..2]);
                status = record[2];
                punch = record[3];
                timestamp = record.Slice(4, 6);
                userId = usersByUid.TryGetValue(uid, out var user10)
                    ? user10.UserId
                    : uid.ToString(System.Globalization.CultureInfo.InvariantCulture);
                break;
            case 12:
                var numericId = BinaryPrimitives.ReadUInt32LittleEndian(record[..4]);
                userId = numericId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var user12 = usersById.GetValueOrDefault(userId);
                uid = user12?.Uid ?? 0;
                status = record[4];
                punch = record[5];
                timestamp = record.Slice(6, 6);
                break;
            case 14:
                uid = BinaryPrimitives.ReadUInt16LittleEndian(record[..2]);
                status = record[2];
                punch = record[3];
                timestamp = record.Slice(4, 6);
                userId = usersByUid.TryGetValue(uid, out var user14)
                    ? user14.UserId
                    : uid.ToString(System.Globalization.CultureInfo.InvariantCulture);
                break;
            case 32:
            case 36:
            case 37:
            case 52:
                userId = DecodeNullTerminated(record[..24], encoding);
                var user = usersById.GetValueOrDefault(userId);
                uid = user?.Uid ?? (ushort.TryParse(userId, out var parsedUid) ? parsedUid : (ushort)0);
                status = record[24];
                punch = record[25];
                timestamp = record.Slice(26, 6);
                break;
            default:
                throw new ZkProtocolException($"Unsupported live event size: {record.Length} bytes.");
        }

        return new ZkAttendance(userId, DecodeCalendarTime(timestamp), status, punch, uid);
    }

    private static string DecodeNullTerminated(ReadOnlySpan<byte> data, Encoding encoding)
    {
        var end = data.IndexOf((byte)0);
        return encoding.GetString(end >= 0 ? data[..end] : data);
    }
}
