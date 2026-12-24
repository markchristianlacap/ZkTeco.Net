// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
using System.Buffers.Binary;
using System.Text;
using ZkTeco.Net.Models;
using ZkTeco.Net.Protocol;
using ZkTeco.Net.Transport;

namespace ZkTeco.Net.Tests;

public sealed class ZkClientTests
{
    [Fact]
    public async Task ConnectAndReadFirmware_UsesSessionAndReplySequence()
    {
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, sessionId: 0x1234, replyId: 0),
            MakeResponse(ZkCommand.AckOk, sessionId: 0x1234, replyId: 1, Encoding.ASCII.GetBytes("Ver 6.60\0")));
        await using var client = CreateClient(transport);

        await client.ConnectAsync();
        var firmware = await client.GetFirmwareVersionAsync();

        Assert.Equal("Ver 6.60", firmware);
        Assert.Equal((ushort)0x1234, client.SessionId);
        var readVersion = ZkProtocol.ParsePacket(transport.SentPackets[1]);
        Assert.Equal(ZkCommand.GetVersion, readVersion.Command);
        Assert.Equal((ushort)0x1234, readVersion.SessionId);
        Assert.Equal((ushort)1, readVersion.ReplyId);
    }

    [Fact]
    public async Task Connect_WhenDeviceRequestsAuthentication_SendsScrambledPassword()
    {
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckUnauthorized, sessionId: 0x1234, replyId: 0),
            MakeResponse(ZkCommand.AckOk, sessionId: 0x1234, replyId: 1));
        await using var client = CreateClient(transport, password: 123456);

        await client.ConnectAsync();

        var authRequest = ZkProtocol.ParsePacket(transport.SentPackets[1]);
        Assert.Equal(ZkCommand.Authenticate, authRequest.Command);
        Assert.Equal(ZkProtocol.CreateCommunicationKey(123456, 0x1234), authRequest.Data);
        Assert.True(client.IsConnected);
    }

    [Fact]
    public async Task GetSerialNumber_SendsNulTerminatedOptionName()
    {
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, sessionId: 5, replyId: 0),
            MakeResponse(ZkCommand.AckOk, sessionId: 5, replyId: 1, Encoding.ASCII.GetBytes("~SerialNumber=ABC123\0")));
        await using var client = CreateClient(transport);
        await client.ConnectAsync();

        var serial = await client.GetSerialNumberAsync();

        Assert.Equal("ABC123", serial);
        Assert.Equal(Encoding.ASCII.GetBytes("~SerialNumber\0"), ZkProtocol.ParsePacket(transport.SentPackets[1]).Data);
    }

    [Fact]
    public async Task GetTime_DecodesPackedDeviceTime()
    {
        var packedTime = EncodeTime(new DateTime(2026, 12, 24, 13, 14, 15));
        var data = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(data, packedTime);
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, sessionId: 1, replyId: 0),
            MakeResponse(ZkCommand.AckOk, sessionId: 1, replyId: 1, data));
        await using var client = CreateClient(transport);
        await client.ConnectAsync();

        var actual = await client.GetTimeAsync();

        Assert.Equal(new DateTime(2026, 12, 24, 13, 14, 15), actual);
        Assert.Equal(DateTimeKind.Unspecified, actual.Kind);
    }

    [Fact]
    public async Task GetMemoryInfo_MapsProtocolCounters()
    {
        var words = new int[23];
        words[4] = 101;
        words[6] = 202;
        words[8] = 303;
        words[12] = 404;
        words[14] = 505;
        words[15] = 606;
        words[16] = 707;
        words[17] = 808;
        words[18] = 909;
        words[19] = 1001;
        words[20] = 1111;
        words[22] = 1313;
        var data = new byte[words.Length * sizeof(int)];
        for (var index = 0; index < words.Length; index++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(index * 4, 4), words[index]);
        }

        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, sessionId: 1, replyId: 0),
            MakeResponse(ZkCommand.AckOk, sessionId: 1, replyId: 1, data));
        await using var client = CreateClient(transport);
        await client.ConnectAsync();

        var memory = await client.GetMemoryInfoAsync();

        Assert.Equal(101, memory.Users);
        Assert.Equal(202, memory.Fingers);
        Assert.Equal(303, memory.AttendanceRecords);
        Assert.Equal(404, memory.Cards);
        Assert.Equal(606, memory.UserCapacity);
        Assert.Equal(1111, memory.Faces);
        Assert.Equal(1313, memory.FaceCapacity);
    }

    [Fact]
    public async Task GetUsers_ReadsBufferedZk6UserRecord()
    {
        var userData = MakeUser28Data(11, "Riley", "11");
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, 1, 0),
            MakeResponse(ZkCommand.AckOk, 1, 1, MakeMemoryInfo(users: 1)),
            MakeResponse(ZkCommand.AckOk, 1, 2, MakeBufferSizeResponse((uint)userData.Length)),
            MakeResponse(ZkCommand.Data, 1, 3, userData),
            MakeResponse(ZkCommand.AckOk, 1, 4));
        await using var client = CreateClient(transport);
        await client.ConnectAsync();

        var user = Assert.Single(await client.GetUsersAsync());

        Assert.Equal((ushort)11, user.Uid);
        Assert.Equal("Riley", user.Name);
        Assert.Equal("11", user.UserId);
        Assert.Equal(12, client.NextUid);
        Assert.Equal("12", client.NextUserId);
        Assert.Equal(
            [ZkCommand.Connect, ZkCommand.GetFreeSizes, ZkCommand.PrepareBuffer, ZkCommand.ReadBuffer, ZkCommand.FreeData],
            transport.SentPackets.Select(packet => ZkProtocol.ParsePacket(packet).Command).ToArray());
    }

    [Fact]
    public async Task GetUsers_CollectsPreparedDataTransferPackets()
    {
        var userData = MakeUser28Data(12, "Sam", "12");
        var transferSize = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(transferSize, (uint)userData.Length);
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, 1, 0),
            MakeResponse(ZkCommand.AckOk, 1, 1, MakeMemoryInfo(users: 1)),
            MakeResponse(ZkCommand.AckOk, 1, 2, MakeBufferSizeResponse((uint)userData.Length)),
            MakeResponse(ZkCommand.PrepareData, 1, 3, transferSize),
            MakeResponse(ZkCommand.Data, 1, 4, userData),
            MakeResponse(ZkCommand.AckOk, 1, 5),
            MakeResponse(ZkCommand.AckOk, 1, 6));
        await using var client = CreateClient(transport, forceUdp: true);
        await client.ConnectAsync();

        var user = Assert.Single(await client.GetUsersAsync());

        Assert.Equal("Sam", user.Name);
        Assert.Equal(5, transport.SentPackets.Count);
    }

    [Fact]
    public async Task GetAttendance_ReadsUsersAndAttendanceRecords()
    {
        var userData = MakeUser28Data(7, "Casey", "7");
        var attendanceData = MakeAttendance8Data(7, new DateTime(2026, 12, 24, 9, 30, 0));
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, 1, 0),
            MakeResponse(ZkCommand.AckOk, 1, 1, MakeMemoryInfo(users: 1, attendanceRecords: 1)),
            MakeResponse(ZkCommand.AckOk, 1, 2, MakeBufferSizeResponse((uint)userData.Length)),
            MakeResponse(ZkCommand.Data, 1, 3, userData),
            MakeResponse(ZkCommand.AckOk, 1, 4),
            MakeResponse(ZkCommand.AckOk, 1, 5, MakeBufferSizeResponse((uint)attendanceData.Length)),
            MakeResponse(ZkCommand.Data, 1, 6, attendanceData),
            MakeResponse(ZkCommand.AckOk, 1, 7));
        await using var client = CreateClient(transport);
        await client.ConnectAsync();

        var attendance = Assert.Single(await client.GetAttendanceAsync());

        Assert.Equal("7", attendance.UserId);
        Assert.Equal((ushort)7, attendance.Uid);
        Assert.Equal(new DateTime(2026, 12, 24, 9, 30, 0), attendance.Timestamp);
    }

    [Fact]
    public async Task GetAttendance_FallsBackToDirectReadWhenBufferedCommandIsUnsupported()
    {
        var directRecord = MakeAttendance8Data(19, new DateTime(2026, 12, 24, 9, 30, 0))[4..];
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, 1, 0),
            MakeResponse(ZkCommand.AckOk, 1, 1, MakeMemoryInfo(attendanceRecords: 1)),
            MakeResponse((ZkCommand)0x137d, 1, 2),
            MakeResponse(ZkCommand.AckOk, 1, 3, directRecord));
        await using var client = CreateClient(transport);
        await client.ConnectAsync();

        var attendance = Assert.Single(await client.GetAttendanceAsync());

        Assert.Equal("19", attendance.UserId);
        Assert.Equal((ushort)19, attendance.Uid);
        Assert.Equal(
            [ZkCommand.Connect, ZkCommand.GetFreeSizes, ZkCommand.PrepareBuffer, ZkCommand.ReadAttendanceLog],
            transport.SentPackets.Select(packet => ZkProtocol.ParsePacket(packet).Command).ToArray());
    }

    [Fact]
    public async Task SetUser_UsesZk6RecordLayoutForUdp()
    {
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, 1, 0),
            MakeResponse(ZkCommand.AckOk, 1, 1),
            MakeResponse(ZkCommand.AckOk, 1, 2));
        await using var client = CreateClient(transport, forceUdp: true);
        await client.ConnectAsync();

        await client.SetUserAsync(new ZkUser(27, "Taylor", 14, "1234", "3", "2700", 91));

        var setUser = ZkProtocol.ParsePacket(transport.SentPackets[1]);
        Assert.Equal(ZkCommand.WriteUser, setUser.Command);
        Assert.Equal(28, setUser.Data.Length);
        Assert.Equal((ushort)27, BinaryPrimitives.ReadUInt16LittleEndian(setUser.Data));
        Assert.Equal((byte)14, setUser.Data[2]);
        Assert.Equal("Taylor", Encoding.ASCII.GetString(setUser.Data, 8, 8).TrimEnd('\0'));
        Assert.Equal(91u, BinaryPrimitives.ReadUInt32LittleEndian(setUser.Data.AsSpan(16, 4)));
        Assert.Equal(2700u, BinaryPrimitives.ReadUInt32LittleEndian(setUser.Data.AsSpan(24, 4)));
        Assert.Equal(ZkCommand.RefreshData, ZkProtocol.ParsePacket(transport.SentPackets[2]).Command);
    }

    [Fact]
    public async Task SetUser_UsesExtendedRecordLayoutForTcp()
    {
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, 1, 0),
            MakeResponse(ZkCommand.AckOk, 1, 1),
            MakeResponse(ZkCommand.AckOk, 1, 2));
        await using var client = CreateClient(transport);
        await client.ConnectAsync();

        await client.SetUserAsync(new ZkUser(27, "Taylor Smith", 14, "1234", "grp", "employee-27", 91));

        var setUser = ZkProtocol.ParsePacket(transport.SentPackets[1]);
        Assert.Equal(72, setUser.Data.Length);
        Assert.Equal("Taylor Smith", Encoding.ASCII.GetString(setUser.Data, 11, 24).TrimEnd('\0'));
        Assert.Equal(91u, BinaryPrimitives.ReadUInt32LittleEndian(setUser.Data.AsSpan(35, 4)));
        Assert.Equal("grp", Encoding.ASCII.GetString(setUser.Data, 40, 7).TrimEnd('\0'));
        Assert.Equal("employee-27", Encoding.ASCII.GetString(setUser.Data, 48, 24).TrimEnd('\0'));
    }

    [Fact]
    public async Task CreateUser_AllocatesNextUidAndUsesDefaultPrivilegeForUnsupportedValue()
    {
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, 1, 0),
            MakeResponse(ZkCommand.AckOk, 1, 1, MakeMemoryInfo()),
            MakeResponse(ZkCommand.AckOk, 1, 2),
            MakeResponse(ZkCommand.AckOk, 1, 3));
        await using var client = CreateClient(transport);
        await client.ConnectAsync();

        var user = await client.CreateUserAsync("Nina", privilege: 6);

        Assert.Equal((ushort)1, user.Uid);
        Assert.Equal("1", user.UserId);
        var written = ZkProtocol.ParsePacket(transport.SentPackets[2]);
        Assert.Equal(ZkCommand.WriteUser, written.Command);
        Assert.Equal((byte)0, written.Data[2]);
    }

    [Fact]
    public async Task ClientOptions_SupportsLegacyGbkEncoding()
    {
        var client = new ZkClient(new ZkClientOptions
        {
            Host = "127.0.0.1",
            EncodingName = "gbk"
        });

        await client.DisposeAsync();
    }

    [Fact]
    public async Task VerboseDiagnosticsLogLengthsButNeverPacketPayloads()
    {
        var diagnostics = new List<string>();
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, 1, 0),
            MakeResponse(ZkCommand.AckOk, 1, 1));
        await using var client = new ZkClient(new ZkClientOptions
        {
            Host = "127.0.0.1",
            Verbose = true,
            DiagnosticLogger = diagnostics.Add
        }, () => transport);

        await client.ConnectAsync();
        await client.ExecuteCommandAsync(ZkCommand.WriteOption, Encoding.ASCII.GetBytes("secret-payload"));

        Assert.Contains(diagnostics, line => line.Contains("payloadLength=14", StringComparison.Ordinal));
        Assert.DoesNotContain(diagnostics, line => line.Contains("secret-payload", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SaveUserTemplate_EncodesHighRateTransferBuffers()
    {
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, 1, 0),
            MakeResponse(ZkCommand.AckOk, 1, 1),
            MakeResponse(ZkCommand.AckOk, 1, 2),
            MakeResponse(ZkCommand.AckOk, 1, 3),
            MakeResponse(ZkCommand.AckOk, 1, 4),
            MakeResponse(ZkCommand.AckOk, 1, 5));
        await using var client = CreateClient(transport, forceUdp: true);
        await client.ConnectAsync();

        await client.SaveUserTemplateAsync(
            new ZkUser(3, "Lee", 0, "", "", "3", 0),
            [new ZkFinger(3, 2, 1, new byte[] { 0xaa, 0xbb })]);

        Assert.Equal(6, transport.SentPackets.Count);
        var prepareData = ZkProtocol.ParsePacket(transport.SentPackets[2]);
        Assert.Equal(ZkCommand.PrepareData, prepareData.Command);
        Assert.Equal(53u, BinaryPrimitives.ReadUInt32LittleEndian(prepareData.Data));
        var dataPacket = ZkProtocol.ParsePacket(transport.SentPackets[3]);
        Assert.Equal(ZkCommand.Data, dataPacket.Command);
        Assert.Equal(53, dataPacket.Data.Length);
        Assert.Equal((uint)29, BinaryPrimitives.ReadUInt32LittleEndian(dataPacket.Data));
        Assert.Equal((uint)8, BinaryPrimitives.ReadUInt32LittleEndian(dataPacket.Data.AsSpan(4, 4)));
        Assert.Equal((uint)4, BinaryPrimitives.ReadUInt32LittleEndian(dataPacket.Data.AsSpan(8, 4)));
        Assert.Equal((byte)2, dataPacket.Data[12]);
        Assert.Equal((ushort)3, BinaryPrimitives.ReadUInt16LittleEndian(dataPacket.Data.AsSpan(13, 2)));
        Assert.Equal((byte)0x12, dataPacket.Data[12 + 29 + 3]);
        Assert.Equal((uint)0, BinaryPrimitives.ReadUInt32LittleEndian(dataPacket.Data.AsSpan(12 + 29 + 4, 4)));
        Assert.Equal((ushort)2, BinaryPrimitives.ReadUInt16LittleEndian(dataPacket.Data.AsSpan(12 + 29 + 8, 2)));
        Assert.Equal(new byte[] { 0xaa, 0xbb }, dataPacket.Data[(12 + 29 + 8 + 2)..]);
        var save = ZkProtocol.ParsePacket(transport.SentPackets[4]);
        Assert.Equal(ZkCommand.SaveUserTemplates, save.Command);
        Assert.Equal(new byte[] { 12, 0, 0, 0, 0, 0, 8, 0 }, save.Data);
    }

    [Fact]
    public async Task GetUserTemplate_ParsesDirectTemplateResponse()
    {
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, 1, 0),
            MakeResponse(ZkCommand.Data, 1, 1, [0xaa, 0xbb, 0]));
        await using var client = CreateClient(transport);
        await client.ConnectAsync();

        var finger = await client.GetUserTemplateAsync(3, 2);

        Assert.NotNull(finger);
        Assert.Equal((ushort)3, finger.Uid);
        Assert.Equal((byte)2, finger.FingerId);
        Assert.Equal(new byte[] { 0xaa, 0xbb }, finger.Template);
    }

    [Fact]
    public async Task LiveCapture_AcknowledgesEventsAndUnregistersWhenEnumerationStops()
    {
        byte[] eventData = [42, 0, 1, 2, 26, 12, 24, 10, 11, 12];
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, 1, 0),
            MakeResponse(ZkCommand.AckOk, 1, 1, MakeMemoryInfo()),
            MakeResponse(ZkCommand.AckOk, 1, 2),
            MakeResponse(ZkCommand.AckOk, 1, 3),
            MakeResponse(ZkCommand.AckOk, 1, 4),
            MakeResponse(ZkCommand.RegisterEvent, 1, 5, eventData),
            MakeResponse(ZkCommand.AckOk, 1, 6));
        await using var client = CreateClient(transport);
        await client.ConnectAsync();

        ZkAttendance? received = null;
        await foreach (var attendance in client.LiveCaptureAsync(TimeSpan.FromSeconds(1)))
        {
            received = attendance;
            break;
        }

        Assert.NotNull(received);
        Assert.Equal("42", received.UserId);
        Assert.Equal(new DateTime(2026, 12, 24, 10, 11, 12), received.Timestamp);
        Assert.Equal(ZkCommand.AckOk, ZkProtocol.ParsePacket(transport.SentPackets[5]).Command);
        var unregister = ZkProtocol.ParsePacket(transport.SentPackets[6]);
        Assert.Equal(ZkCommand.RegisterEvent, unregister.Command);
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(unregister.Data));
    }

    [Fact]
    public async Task EnrollUser_UsesUdpRequestAndCleansUpAfterSuccessfulEvents()
    {
        var scriptedResponses = new List<byte[]>
        {
            MakeResponse(ZkCommand.AckOk, 1, 0),
            MakeResponse(ZkCommand.AckOk, 1, 1),
            MakeResponse(ZkCommand.AckOk, 1, 2)
        };
        ushort replyId = 3;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            scriptedResponses.Add(MakeEnrollmentEvent(replyId++, 0x64));
            scriptedResponses.Add(MakeEnrollmentEvent(replyId++, 0x64));
        }

        scriptedResponses.Add(MakeEnrollmentEvent(replyId++, 0));
        scriptedResponses.Add(MakeResponse(ZkCommand.AckOk, 1, replyId++));
        scriptedResponses.Add(MakeResponse(ZkCommand.AckOk, 1, replyId++));
        scriptedResponses.Add(MakeResponse(ZkCommand.AckOk, 1, replyId));
        var transport = new ScriptedTransport([.. scriptedResponses]);
        await using var client = CreateClient(transport, forceUdp: true);
        await client.ConnectAsync();

        var completed = await client.EnrollUserAsync(
            37,
            fingerId: 3,
            userId: "37",
            enrollmentTimeout: TimeSpan.FromSeconds(1));

        Assert.True(completed);
        var request = ZkProtocol.ParsePacket(transport.SentPackets[2]);
        Assert.Equal(ZkCommand.StartEnroll, request.Command);
        Assert.Equal(37u, BinaryPrimitives.ReadUInt32LittleEndian(request.Data));
        Assert.Equal((byte)3, request.Data[4]);
        Assert.Equal(ZkCommand.RegisterEvent, ZkProtocol.ParsePacket(transport.SentPackets[^3]).Command);
        Assert.Equal(ZkCommand.CancelCapture, ZkProtocol.ParsePacket(transport.SentPackets[^2]).Command);
        Assert.Equal(ZkCommand.StartVerify, ZkProtocol.ParsePacket(transport.SentPackets[^1]).Command);
    }

    [Fact]
    public async Task SetTime_EncodesDeviceDateAsLittleEndian()
    {
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, 1, 0),
            MakeResponse(ZkCommand.AckOk, 1, 1));
        await using var client = CreateClient(transport);
        await client.ConnectAsync();

        await client.SetTimeAsync(new DateTime(2026, 1, 2, 3, 4, 5));

        var setTime = ZkProtocol.ParsePacket(transport.SentPackets[1]);
        Assert.Equal(ZkCommand.SetTime, setTime.Command);
        Assert.Equal(EncodeTime(new DateTime(2026, 1, 2, 3, 4, 5)),
            BinaryPrimitives.ReadUInt32LittleEndian(setTime.Data));
    }

    [Fact]
    public async Task DisableDevice_UpdatesClientState()
    {
        var transport = new ScriptedTransport(
            MakeResponse(ZkCommand.AckOk, 1, 0),
            MakeResponse(ZkCommand.AckOk, 1, 1));
        await using var client = CreateClient(transport);
        await client.ConnectAsync();

        await client.DisableDeviceAsync();

        Assert.False(client.IsEnabled);
        Assert.Equal(ZkCommand.DisableDevice, ZkProtocol.ParsePacket(transport.SentPackets[1]).Command);
    }

    private static ZkClient CreateClient(
        ScriptedTransport transport,
        uint password = 0,
        bool forceUdp = false) =>
        new(new ZkClientOptions
        {
            Host = "127.0.0.1",
            Timeout = TimeSpan.FromSeconds(1),
            Password = password,
            ForceUdp = forceUdp
        }, () => transport);

    private static byte[] MakeResponse(
        ZkCommand command,
        ushort sessionId,
        ushort replyId,
        byte[]? data = null)
    {
        data ??= [];
        var packet = new byte[ZkProtocol.HeaderLength + data.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(0, 2), (ushort)command);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), sessionId);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(6, 2), replyId);
        data.CopyTo(packet, ZkProtocol.HeaderLength);
        return packet;
    }

    private static byte[] MakeMemoryInfo(int users = 0, int attendanceRecords = 0)
    {
        var data = new byte[80];
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(16, 4), users);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(32, 4), 0);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(32, 4), attendanceRecords);
        return data;
    }

    private static byte[] MakeBufferSizeResponse(uint size)
    {
        var data = new byte[5];
        data[0] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(1, 4), size);
        return data;
    }

    private static byte[] MakeUser28Data(ushort uid, string name, string userId)
    {
        var data = new byte[4 + 28];
        BinaryPrimitives.WriteUInt32LittleEndian(data, 28);
        var record = data.AsSpan(4);
        BinaryPrimitives.WriteUInt16LittleEndian(record, uid);
        Encoding.ASCII.GetBytes(name).CopyTo(record[8..]);
        BinaryPrimitives.WriteUInt32LittleEndian(record[24..], uint.Parse(userId));
        return data;
    }

    private static byte[] MakeAttendance8Data(ushort uid, DateTime timestamp)
    {
        var data = new byte[4 + 8];
        BinaryPrimitives.WriteUInt32LittleEndian(data, 8);
        var record = data.AsSpan(4);
        BinaryPrimitives.WriteUInt16LittleEndian(record, uid);
        var packedTime = EncodeTime(timestamp);
        BinaryPrimitives.WriteUInt32LittleEndian(record.Slice(3, 4), packedTime);
        return data;
    }

    private static byte[] MakeEnrollmentEvent(ushort replyId, ushort result)
    {
        var data = new byte[6];
        BinaryPrimitives.WriteUInt16LittleEndian(data, result);
        return MakeResponse(ZkCommand.RegisterEvent, 1, replyId, data);
    }

    private static uint EncodeTime(DateTime time) => checked((uint)(
        (((time.Year % 100) * 12 * 31 + ((time.Month - 1) * 31) + time.Day - 1) * 86400)
        + (time.Hour * 3600)
        + (time.Minute * 60)
        + time.Second));

    private sealed class ScriptedTransport(params byte[][] responses) : IZkTransport
    {
        private readonly Queue<byte[]> _responses = new(responses);

        public List<byte[]> SentPackets { get; } = [];

        public ValueTask ConnectAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.CompletedTask;
        }

        public ValueTask SendAsync(ReadOnlyMemory<byte> packet, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SentPackets.Add(packet.ToArray());
            return ValueTask.CompletedTask;
        }

        public ValueTask<byte[]> ReceiveAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_responses.Count == 0)
            {
                throw new InvalidOperationException("The test did not configure a response for this command.");
            }

            return ValueTask.FromResult(_responses.Dequeue());
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
