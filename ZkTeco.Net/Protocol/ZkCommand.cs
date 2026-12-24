// Ported and adapted from fananimi/pyzk on 2026-12-24.
// Copyright (C) Fanani M. Ihsan and contributors.
namespace ZkTeco.Net.Protocol;

/// <summary>Command identifiers used by ZKTeco-compatible devices.</summary>
public enum ZkCommand : ushort
{
    /// <summary>Read a database table.</summary>
    ReadData = 7,
    /// <summary>Create or update a user record.</summary>
    WriteUser = 8,
    /// <summary>Read a fingerprint template or user data.</summary>
    ReadUserTemplate = 9,
    /// <summary>Write a fingerprint template.</summary>
    WriteUserTemplate = 10,
    /// <summary>Read a device option.</summary>
    ReadOption = 11,
    /// <summary>Write a device option.</summary>
    WriteOption = 12,
    /// <summary>Read attendance records.</summary>
    ReadAttendanceLog = 13,
    /// <summary>Erase device data.</summary>
    ClearData = 14,
    /// <summary>Erase attendance records.</summary>
    ClearAttendanceLog = 15,
    /// <summary>Delete a user.</summary>
    DeleteUser = 18,
    /// <summary>Delete a user's fingerprint templates.</summary>
    DeleteUserTemplate = 19,
    /// <summary>Clear administrator privileges.</summary>
    ClearAdmin = 20,
    /// <summary>Read user groups.</summary>
    ReadUserGroup = 21,
    /// <summary>Write user groups.</summary>
    WriteUserGroup = 22,
    /// <summary>Read user timezone assignments.</summary>
    ReadUserTimeZone = 23,
    /// <summary>Write user timezone assignments.</summary>
    WriteUserTimeZone = 24,
    /// <summary>Read group timezone assignments.</summary>
    ReadGroupTimeZone = 25,
    /// <summary>Write group timezone assignments.</summary>
    WriteGroupTimeZone = 26,
    /// <summary>Read device timezone definitions.</summary>
    ReadTimeZone = 27,
    /// <summary>Write device timezone definitions.</summary>
    WriteTimeZone = 28,
    /// <summary>Read unlock combinations.</summary>
    ReadUnlockCombination = 29,
    /// <summary>Write unlock combinations.</summary>
    WriteUnlockCombination = 30,
    /// <summary>Unlock the controlled door.</summary>
    Unlock = 31,
    /// <summary>Reset access-control configuration.</summary>
    ClearAccessControl = 32,
    /// <summary>Erase the operation log.</summary>
    ClearOperationLog = 33,
    /// <summary>Read the operation log.</summary>
    ReadOperationLog = 34,
    /// <summary>Read device memory and capacity counters.</summary>
    GetFreeSizes = 50,
    /// <summary>Enable the device's display clock indicator.</summary>
    EnableClock = 57,
    /// <summary>Start user verification mode.</summary>
    StartVerify = 60,
    /// <summary>Start fingerprint enrollment.</summary>
    StartEnroll = 61,
    /// <summary>Cancel pending capture or enrollment.</summary>
    CancelCapture = 62,
    /// <summary>Read device state.</summary>
    GetDeviceState = 64,
    /// <summary>Write text to the device LCD.</summary>
    WriteLcd = 66,
    /// <summary>Clear the device LCD.</summary>
    ClearLcd = 67,
    /// <summary>Read the configured user PIN width.</summary>
    GetPinWidth = 69,
    /// <summary>Write a short message.</summary>
    WriteSms = 70,
    /// <summary>Read short messages.</summary>
    ReadSms = 71,
    /// <summary>Delete a short message.</summary>
    DeleteSms = 72,
    /// <summary>Write a user's short message.</summary>
    WriteUserData = 73,
    /// <summary>Delete a user's short message.</summary>
    DeleteUserData = 74,
    /// <summary>Read door or lock state.</summary>
    DoorState = 75,
    /// <summary>Write data to a Mifare card.</summary>
    WriteMifareCard = 76,
    /// <summary>Clear a Mifare card.</summary>
    ClearMifareCard = 78,
    /// <summary>Read a single user's fingerprint template.</summary>
    GetUserTemplate = 88,
    /// <summary>Save users and templates using high-rate transfer.</summary>
    SaveUserTemplates = 110,
    /// <summary>Delete a specific user template by external user ID.</summary>
    DeleteSpecificUserTemplate = 134,
    /// <summary>Read the device clock.</summary>
    GetTime = 201,
    /// <summary>Set the device clock.</summary>
    SetTime = 202,
    /// <summary>Register for realtime device events.</summary>
    RegisterEvent = 500,
    /// <summary>Open a device session.</summary>
    Connect = 1000,
    /// <summary>Close a device session.</summary>
    Exit = 1001,
    /// <summary>Enable normal device activity.</summary>
    EnableDevice = 1002,
    /// <summary>Disable normal device activity.</summary>
    DisableDevice = 1003,
    /// <summary>Restart the device.</summary>
    Restart = 1004,
    /// <summary>Power off the device.</summary>
    PowerOff = 1005,
    /// <summary>Put the device to sleep.</summary>
    Sleep = 1006,
    /// <summary>Wake the device from sleep.</summary>
    Resume = 1007,
    /// <summary>Capture a fingerprint image.</summary>
    CaptureFinger = 1009,
    /// <summary>Test a fingerprint template.</summary>
    TestTemplate = 1011,
    /// <summary>Capture a device image.</summary>
    CaptureImage = 1012,
    /// <summary>Refresh device data after changes.</summary>
    RefreshData = 1013,
    /// <summary>Refresh device options after changes.</summary>
    RefreshOptions = 1014,
    /// <summary>Play a voice prompt.</summary>
    TestVoice = 1017,
    /// <summary>Read the firmware version.</summary>
    GetVersion = 1100,
    /// <summary>Change communication speed.</summary>
    ChangeSpeed = 1101,
    /// <summary>Authenticate with the device communication password.</summary>
    Authenticate = 1102,
    /// <summary>Announce a buffer for a large data transfer.</summary>
    PrepareData = 1500,
    /// <summary>Transfer a chunk of a large data set.</summary>
    Data = 1501,
    /// <summary>Release a device-side transfer buffer.</summary>
    FreeData = 1502,
    /// <summary>Prepare a buffered table read.</summary>
    PrepareBuffer = 1503,
    /// <summary>Request a chunk from a prepared table buffer.</summary>
    ReadBuffer = 1504,
    /// <summary>Successful command response.</summary>
    AckOk = 2000,
    /// <summary>Command failed.</summary>
    AckError = 2001,
    /// <summary>Successful response with data.</summary>
    AckData = 2002,
    /// <summary>Device requests a retry.</summary>
    AckRetry = 2003,
    /// <summary>Device reports a repeated request.</summary>
    AckRepeat = 2004,
    /// <summary>Device requires authentication.</summary>
    AckUnauthorized = 2005,
    /// <summary>Command code is invalid.</summary>
    AckErrorCommand = 0xfffd,
    /// <summary>Device session is not initialized.</summary>
    AckErrorInitialization = 0xfffc,
    /// <summary>Command data is invalid.</summary>
    AckErrorData = 0xfffb,
    /// <summary>Unknown or unsupported response.</summary>
    AckUnknown = 0xffff
}
