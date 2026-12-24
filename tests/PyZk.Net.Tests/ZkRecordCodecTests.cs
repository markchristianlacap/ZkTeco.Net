// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
using System.Buffers.Binary;
using System.Text;
using PyZk.Net.Models;
using PyZk.Net.Protocol;

namespace PyZk.Net.Tests;

public sealed class ZkRecordCodecTests
{
    [Fact]
    public void DecodeUsers_Parses28ByteZk6Layout()
    {
        var data = CreateUserData(28);
        var record = data.AsSpan(4);
        BinaryPrimitives.WriteUInt16LittleEndian(record, 17);
        record[2] = 14;
        Encoding.ASCII.GetBytes("pw").CopyTo(record[3..]);
        Encoding.ASCII.GetBytes("Ada").CopyTo(record[8..]);
        BinaryPrimitives.WriteUInt32LittleEndian(record[16..], 0x12345678);
        record[21] = 3;
        BinaryPrimitives.WriteUInt32LittleEndian(record[24..], 12345);

        var users = ZkRecordCodec.DecodeUsers(data, 1);

        var user = Assert.Single(users);
        Assert.Equal((ushort)17, user.Uid);
        Assert.Equal("Ada", user.Name);
        Assert.Equal((byte)14, user.Privilege);
        Assert.Equal("pw", user.Password);
        Assert.Equal("3", user.GroupId);
        Assert.Equal("12345", user.UserId);
        Assert.Equal(0x12345678u, user.Card);
        Assert.False(user.IsDisabled);
        Assert.Equal((byte)14, user.UserType);
    }

    [Fact]
    public void DecodeUsers_Parses72ByteZk8Layout()
    {
        var data = CreateUserData(72);
        var record = data.AsSpan(4);
        BinaryPrimitives.WriteUInt16LittleEndian(record, 18);
        record[2] = 1;
        Encoding.ASCII.GetBytes("pw2").CopyTo(record[3..]);
        Encoding.ASCII.GetBytes("Morgan Example").CopyTo(record[11..]);
        BinaryPrimitives.WriteUInt32LittleEndian(record[35..], 555);
        Encoding.ASCII.GetBytes("G1").CopyTo(record[40..]);
        Encoding.ASCII.GetBytes("employee-8").CopyTo(record[48..]);

        var user = Assert.Single(ZkRecordCodec.DecodeUsers(data, 1));

        Assert.Equal("Morgan Example", user.Name);
        Assert.Equal("G1", user.GroupId);
        Assert.Equal("employee-8", user.UserId);
        Assert.Equal(555u, user.Card);
        Assert.True(user.IsDisabled);
    }

    [Fact]
    public void DecodeUsers_Parses120ByteNgTecoLayout()
    {
        var data = CreateUserData(120);
        var record = data.AsSpan(4);
        BinaryPrimitives.WriteUInt16LittleEndian(record, 19);
        record[2] = 2;
        Encoding.ASCII.GetBytes("secret").CopyTo(record[3..]);
        Encoding.ASCII.GetBytes("First").CopyTo(record[35..]);
        Encoding.ASCII.GetBytes("Last").CopyTo(record[59..]);
        BinaryPrimitives.WriteUInt32LittleEndian(record[83..], 888);
        Encoding.ASCII.GetBytes("person-19").CopyTo(record[96..]);

        var user = Assert.Single(ZkRecordCodec.DecodeUsers(data, 1));

        Assert.Equal("First Last", user.Name);
        Assert.Equal("person-19", user.UserId);
        Assert.Equal(888u, user.Card);
    }

    [Fact]
    public void DecodeUsers_RejectsUnsupportedRecordLength()
    {
        var data = CreateUserData(32);

        Assert.Throws<ZkProtocolException>(() => ZkRecordCodec.DecodeUsers(data, 1));
    }

    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(40)]
    public void DecodeAttendance_ParsesSupportedLayouts(int recordSize)
    {
        var date = new DateTime(2026, 12, 24, 13, 14, 15);
        var data = new byte[4 + recordSize];
        BinaryPrimitives.WriteUInt32LittleEndian(data, (uint)recordSize);
        var record = data.AsSpan(4);
        string expectedUserId;
        ushort expectedUid;

        switch (recordSize)
        {
            case 8:
                BinaryPrimitives.WriteUInt16LittleEndian(record, 7);
                record[2] = 1;
                WritePackedTime(record.Slice(3, 4), date);
                record[7] = 2;
                expectedUserId = "worker-7";
                expectedUid = 7;
                break;
            case 16:
                BinaryPrimitives.WriteUInt32LittleEndian(record, 70001);
                WritePackedTime(record.Slice(4, 4), date);
                record[8] = 3;
                record[9] = 4;
                expectedUserId = "70001";
                expectedUid = 8;
                break;
            default:
                BinaryPrimitives.WriteUInt16LittleEndian(record, 7);
                Encoding.ASCII.GetBytes("worker-7").CopyTo(record[2..]);
                record[26] = 5;
                WritePackedTime(record.Slice(27, 4), date);
                record[31] = 6;
                expectedUserId = "worker-7";
                expectedUid = 7;
                break;
        }

        var users = new[] { new ZkUser(7, "Worker", 0, "", "", "worker-7", 0) };
        if (recordSize == 16)
        {
            users = [.. users, new ZkUser(8, "Worker 8", 0, "", "", "70001", 0)];
        }

        var attendance = Assert.Single(ZkRecordCodec.DecodeAttendance(data, 1, users));

        Assert.Equal(expectedUserId, attendance.UserId);
        Assert.Equal(expectedUid, attendance.Uid);
        Assert.Equal(date, attendance.Timestamp);
        Assert.Equal(DateTimeKind.Unspecified, attendance.Timestamp.Kind);
    }

    [Fact]
    public void DecodeFingerprints_ParsesTemplateRecord()
    {
        byte[] data = [9, 0, 0, 0, 9, 0, 33, 0, 2, 1, 0xaa, 0xbb, 0xcc];

        var finger = Assert.Single(ZkRecordCodec.DecodeFingerprints(data));

        Assert.Equal((ushort)33, finger.Uid);
        Assert.Equal((byte)2, finger.FingerId);
        Assert.Equal((sbyte)1, finger.Valid);
        Assert.Equal(new byte[] { 0xaa, 0xbb, 0xcc }, finger.Template);
    }

    private static byte[] CreateUserData(int recordSize)
    {
        var data = new byte[sizeof(uint) + recordSize];
        BinaryPrimitives.WriteUInt32LittleEndian(data, (uint)recordSize);
        return data;
    }

    private static void WritePackedTime(Span<byte> destination, DateTime time)
    {
        var encoded = checked((uint)(
            (((time.Year % 100) * 12 * 31 + ((time.Month - 1) * 31) + time.Day - 1) * 86400)
            + (time.Hour * 3600)
            + (time.Minute * 60)
            + time.Second));
        BinaryPrimitives.WriteUInt32LittleEndian(destination, encoded);
    }
}
