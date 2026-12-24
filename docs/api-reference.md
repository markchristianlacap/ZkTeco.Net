# API reference

The NuGet package includes XML documentation for IDE tooltips and IntelliSense. This page summarizes the public API; `ZkTeco.Net.xml` contains member-level comments for individual members.

## `ZkClientOptions`

Create an options object for each device. `Host` is required. TCP is the default; set `ForceUdp` when the device requires UDP. The default operation timeout is 60 seconds.

`Password` is the device's numeric communication key. It does not encrypt traffic; the legacy protocol does not provide TLS.

## `ZkClient`

### Lifecycle and raw commands

| Method/property | Behavior |
| --- | --- |
| `ConnectAsync(token)` | Opens the selected transport, negotiates a session, and authenticates if requested. |
| `DisconnectAsync(token)` | Sends the protocol exit command and closes the transport. |
| `DisposeAsync()` | Closes the transport without sending the protocol exit command. |
| `IsConnected`, `SessionId`, `IsEnabled` | Current session/device state. |
| `ExecuteCommandAsync(command, data, token)` | Low-level command API for commands without a typed wrapper. It can invoke destructive commands. |

Commands on a client instance are serialized because a terminal session has one reply sequence. `LiveCaptureAsync` reserves the session while it is being enumerated; other operations on that client wait until enumeration ends.

### Device information and reads

| Method | Result |
| --- | --- |
| `GetFirmwareVersionAsync` | Firmware text. |
| `GetSerialNumberAsync`, `GetPlatformAsync`, `GetDeviceNameAsync`, `GetMacAddressAsync` | Device identity/settings. Name may be empty if unsupported. |
| `GetFingerprintVersionAsync`, `GetFaceVersionAsync`, `GetExtendedFormatAsync`, `GetUserExtendedFormatAsync`, `GetFaceFunctionAsync`, `GetCompatibleOldFirmwareAsync` | Optional parsed integer capability values (`null` if absent or non-numeric). |
| `GetNetworkParametersAsync` | IP, subnet mask, and gateway; missing values are empty except IP falls back to configured host. |
| `GetPinWidthAsync` | Device PIN width. |
| `GetTimeAsync` | Device local wall-clock time as `DateTimeKind.Unspecified`. The protocol provides no UTC offset. |
| `GetMemoryInfoAsync` | Usage and capacity counters in `ZkMemoryInfo`. |
| `GetUsersAsync` | All users in `ZkUser` records. User records contain a password field; treat them as credentials. |
| `GetAttendanceAsync` | Full attendance table in `ZkAttendance` records; there is no server-side date filter. |
| `GetFingerprintsAsync`, `GetTemplatesAsync` | All `ZkFinger` templates. Template bytes are sensitive biometric data. |
| `GetUserTemplateAsync(uid, fingerId)`, `GetUserTemplateByIdAsync(userId, fingerId)` | One template or `null` if not found. |
| `GetLockStateAsync` | Whether the device acknowledges the door-state query. The current implementation does not decode a separate open/closed value. |

The reader supports user record widths of 28, 72, and 120 bytes and attendance record widths of 8, 16, and 40 bytes. Status and punch values are raw bytes because their meanings vary by firmware.

### User and template writes

| Method | Effect |
| --- | --- |
| `CreateUserAsync(...)` | Creates a user; reads the current user list to allocate a UID when omitted. |
| `SetUserAsync(user)` | Creates or replaces a user record. |
| `DeleteUserAsync(uid)`, `DeleteUserByIdAsync(userId)` | Deletes a user. |
| `SaveUserTemplateAsync(user, fingers)`, `SaveUserTemplatesAsync(items)` | Uploads users and fingerprint templates using the high-rate protocol. |
| `DeleteUserTemplateAsync(uid, fingerId)`, `DeleteUserTemplateByIdAsync(userId, fingerId)` | Deletes a biometric template. |
| `EnrollUserAsync(uid, fingerId, ...)` | Starts interactive fingerprint enrollment on the terminal. |

Enrollment return values reflect the device's event sequence and may vary by firmware. Read templates after enrollment to verify the result. Write operations have not been validated across device models.

### Device control and maintenance

| Method | Effect |
| --- | --- |
| `SetTimeAsync(timestamp)` | Changes the device-local clock (years 2000–2099). |
| `DisableDeviceAsync`, `EnableDeviceAsync` | Disable/restore normal terminal interaction. |
| `UnlockAsync(seconds)` | Requests a physical door unlock. |
| `TestVoiceAsync(index)`, `WriteLcdAsync(line, text)`, `ClearLcdAsync` | Device feedback/display operations. |
| `VerifyUserAsync`, `CancelCaptureAsync`, `RegisterEventsAsync(flags)` | Change verification, capture, or event-registration state. |
| `RefreshDataAsync`, `FreeDataBufferAsync`, `SetSdkBuildCompatibilityAsync` | Protocol maintenance/compatibility commands. |
| `ClearAttendanceAsync()` | Permanently erases all attendance records. |
| `ClearAllDataAsync()` | Permanently erases users, attendance, and fingerprint data. |
| `RestartAsync()`, `PowerOffAsync()` | Reboot or power off the terminal. |

Back up any data you need before invoking an erase operation. These operations cannot be undone.

### Live attendance

`LiveCaptureAsync(pollTimeout, token)` returns `IAsyncEnumerable<ZkAttendance?>`. A `null` item means the polling interval elapsed without an event. Ending enumeration early or cancelling the token unregisters events and attempts to restore the device's previous enabled state.

## Models

- `ZkUser`: UID, external ID, name, privilege, password, group, and card number. **The password field is sensitive.**
- `ZkAttendance`: external ID, `DateTime` with unspecified kind, raw status and punch bytes, and UID.
- `ZkFinger`: UID, finger slot, valid flag, and raw template bytes.
- `ZkUserTemplates`: one user and its templates for high-rate upload.
- `ZkMemoryInfo`: user/finger/attendance/card counts and capacities, plus optional face counters.
- `ZkNetworkParameters`: IP address, subnet mask, and gateway.
- `ZkPacket`: decoded low-level response header and payload.

## Protocol utilities

`ZkProtocol` provides packet serialization, TCP framing, checksum, and communication-key helpers:

| Method | Purpose |
| --- | --- |
| `CreateCommand(command, data, sessionId, replyId, out nextReplyId)` | Encodes a protocol packet and returns the next reply ID. |
| `CalculateChecksum(packet)` | Calculates the 16-bit protocol checksum; callers should zero the checksum field first. |
| `CreateTcpFrame(packet)` / `ReadTcpFrame(frame)` | Adds/removes the TCP-only 8-byte envelope. The input to `ReadTcpFrame` must be exactly one full frame. |
| `ParsePacket(packet)` | Decodes an inner packet into `ZkPacket`. |
| `CreateCommunicationKey(key, sessionId, ticks)` | Creates the 4-byte Comm Key authentication response. |

`ZkRecordCodec` provides decoding methods for offline tools and tests:

| Method | Input/behavior |
| --- | --- |
| `DecodeUsers(data, userCount, encoding)` | Length-prefixed user table; supports 28-, 72-, and 120-byte rows. |
| `DecodeAttendance(data, attendanceCount, users, encoding)` | Length-prefixed attendance table; supports 8-, 16-, and 40-byte rows. |
| `DecodeFingerprints(data)` | Length-prefixed template table. |
| `DecodeLiveEvents(data, users, encoding)` | Parses variable-size realtime event payloads. |
| `DecodePackedTime(data)` | Decodes the 4-byte 31-day-month device timestamp. |
| `DecodeCalendarTime(data)` | Decodes the 6-byte realtime calendar timestamp. |

`ZkCommand`, `ZkDataFunction`, and `ZkEventFlags` expose numeric protocol identifiers for low-level integration. XML documentation shipped in the NuGet package provides the descriptions for individual enum values and method parameters.

## Exceptions

- `ZkConnectionException`: command requested without a connected session.
- `ZkNetworkException`: transport or timeout failure.
- `ZkResponseException`: device returned a failure status.
- `ZkProtocolException`: malformed or unsupported packet/data layout.

All listed exceptions derive from `ZkException` except `ZkProtocolException`, which is in the `ZkTeco.Net.Protocol` namespace.
