# ZkTeco.Net

ZkTeco.Net is an async .NET client for ZKTeco-compatible attendance terminals using the legacy TCP/UDP protocol. It targets .NET 11 and is distributed under GPL-2.0-only. It is an unofficial project and is not affiliated with ZKTeco.

This is an early release. Automated tests use a simulated device transport. A read-only probe has connected to a terminal reporting platform `ZLM60_TFT` and firmware `Ver 6.60 Sep 6 2016`; bulk-read behavior on that terminal is still being verified. Compatibility with other models and firmware is not guaranteed.

Upstream project: fananimi/pyzk, https://github.com/fananimi/pyzk. See `LICENSE` and `NOTICE.md` for licensing and attribution.

## Installation

Install the package from NuGet:

```sh
dotnet add package ZkTeco.Net
```

## Quick start

```csharp
using ZkTeco.Net;

await using var device = new ZkClient(new ZkClientOptions
{
    Host = "192.168.1.201",
    Port = 4370,
    Password = 0,
    Timeout = TimeSpan.FromSeconds(10)
});

await device.ConnectAsync();

var firmware = await device.GetFirmwareVersionAsync();
var memory = await device.GetMemoryInfoAsync();
var users = await device.GetUsersAsync();
var attendance = await device.GetAttendanceAsync();

Console.WriteLine($"Firmware: {firmware}");
Console.WriteLine($"Users: {users.Count}/{memory.UserCapacity}");
Console.WriteLine($"Attendance: {attendance.Count}/{memory.AttendanceCapacity}");

await device.DisconnectAsync();
```

`DisconnectAsync` sends the protocol exit command. `await using` also closes the transport if the scope exits because of an exception.

## Connection options

| Option | Default | Description |
| --- | --- | --- |
| `Host` | Required | Device hostname or IP address. |
| `Port` | `4370` | Device protocol port. |
| `Timeout` | 60 seconds | Timeout for individual I/O operations. Set to `Timeout.InfiniteTimeSpan` to disable it. |
| `Password` | `0` | Numeric Comm Key sent if the device requests authentication. This does not encrypt traffic. |
| `ForceUdp` | `false` | Select UDP instead of the default TCP transport. |
| `EncodingName` | `UTF-8` | Text-field encoding. Legacy code pages such as `gbk` are supported. |
| `Verbose` | `false` | Log command/response IDs and payload lengths. Payload contents are not logged. |
| `DiagnosticLogger` | `null` | Optional callback for verbose diagnostics. Defaults to standard error. |

All asynchronous operations accept a `CancellationToken`. Cancellation stops pending I/O but does not undo a command already applied by the terminal. If a write times out, read the device state before retrying.

Commands on a client instance are serialized because each device session has a single reply sequence. `LiveCaptureAsync` reserves the session while the stream is active; other commands on that client wait until enumeration ends.

## Reading device data

### Device information

| API | Result |
| --- | --- |
| `GetFirmwareVersionAsync()` | Firmware version string. |
| `GetSerialNumberAsync()`, `GetPlatformAsync()`, `GetDeviceNameAsync()`, `GetMacAddressAsync()` | Device identity and name. Device name is empty when unavailable. |
| `GetFingerprintVersionAsync()`, `GetFaceVersionAsync()`, `GetExtendedFormatAsync()`, `GetUserExtendedFormatAsync()`, `GetFaceFunctionAsync()`, `GetCompatibleOldFirmwareAsync()` | Optional integer values; `null` when unavailable or not numeric. |
| `GetNetworkParametersAsync()` | Device IP, subnet mask, and gateway. |
| `GetPinWidthAsync()` | Configured PIN width. |
| `GetTimeAsync()` | Device-local wall-clock time. |
| `GetMemoryInfoAsync()` | Current usage and capacity counters. |

`GetTimeAsync` returns `DateTimeKind.Unspecified`; the protocol does not include a time-zone offset.

### Users

`GetUsersAsync()` returns `IReadOnlyList<ZkUser>`. Supported record layouts are 28, 72, and 120 bytes. `ZkUser` contains UID, external user ID, name, privilege, group, card number, and the device password field.

### Attendance

`GetAttendanceAsync()` downloads the full attendance table and returns `IReadOnlyList<ZkAttendance>`. The protocol does not provide server-side date filtering. The client correlates user IDs with the user table when required by the record layout.

Attendance layouts supported by the decoder are 8, 16, and 40 bytes. `Status` and `Punch` are raw device values because their meanings can vary by firmware. Timestamps use device-local time and do not include a time-zone offset.

### Fingerprints

`GetFingerprintsAsync()` and its alias `GetTemplatesAsync()` return all stored templates. `GetUserTemplateAsync(uid, fingerId)` reads one template; `GetUserTemplateByIdAsync(userId, fingerId)` resolves the user's UID first. Finger slots are 0 through 9.

Fingerprint templates are sensitive biometric data. Do not log, commit, or share template bytes.

## User and template operations

| API | Behavior |
| --- | --- |
| `CreateUserAsync(...)` | Creates a user. If UID is omitted, reads the user table and allocates the next UID. |
| `SetUserAsync(user)` | Creates or replaces a user record. |
| `DeleteUserAsync(uid)`, `DeleteUserByIdAsync(userId)` | Deletes a user. |
| `SaveUserTemplateAsync(user, fingers)`, `SaveUserTemplatesAsync(items)` | Uploads user records and associated fingerprint templates using the high-rate transfer protocol. |
| `DeleteUserTemplateAsync(uid, fingerId)`, `DeleteUserTemplateByIdAsync(userId, fingerId)` | Deletes a fingerprint template. |
| `EnrollUserAsync(uid, fingerId, ...)` | Starts interactive enrollment on the terminal. |

User and template write operations modify stored device data. `SetUserAsync` supports the device's ordinary-user and administrator privilege values; other values are normalized to ordinary user by the encoder. Enrollment requires on-device sensor interaction and changes the terminal's current mode. Enrollment results vary by firmware; read templates afterward to verify the stored result.

## Device control and maintenance

| API | Behavior |
| --- | --- |
| `SetTimeAsync(timestamp)` | Changes the device-local clock. Supported years are 2000–2099. |
| `EnableDeviceAsync()`, `DisableDeviceAsync()` | Enables or disables normal terminal interaction. |
| `GetLockStateAsync()` | Reports whether the device acknowledges a door-state query; the current implementation does not decode an open/closed value. |
| `UnlockAsync(seconds)` | Requests a door unlock where supported. |
| `TestVoiceAsync(index)`, `WriteLcdAsync(lineNumber, text)`, `ClearLcdAsync()` | Device voice and display operations. |
| `VerifyUserAsync()`, `CancelCaptureAsync()`, `RegisterEventsAsync(flags)` | Verification, capture, and event registration commands. |
| `RefreshDataAsync()`, `FreeDataBufferAsync()`, `SetSdkBuildCompatibilityAsync()` | Device data-buffer and compatibility operations. |
| `RestartAsync()`, `PowerOffAsync()` | Restarts or powers off the device. |

`ClearAttendanceAsync()` permanently deletes all attendance records. `ClearAllDataAsync()` permanently deletes users, attendance records, and fingerprint data. Back up required data before invoking either operation.

`LiveCaptureAsync(pollTimeout, cancellationToken)` returns `IAsyncEnumerable<ZkAttendance?>`. A `null` item indicates a polling timeout. Ending enumeration or cancelling the token unregisters events and attempts to restore the device's previous enabled state.

## Public protocol and data APIs

`ZkProtocol` provides packet creation/parsing, TCP frame handling, checksum calculation, and communication-key generation. `ZkRecordCodec` provides record and timestamp decoders for offline processing. `ZkCommand`, `ZkDataFunction`, and `ZkEventFlags` expose numeric protocol identifiers. Low-level calls can issue arbitrary commands, including commands that change or erase device data.

The package includes generated XML API documentation for IDE IntelliSense. Key model types:

| Type | Contents |
| --- | --- |
| `ZkUser` | Device user fields, including the sensitive password field. |
| `ZkAttendance` | User ID, local timestamp, raw status/punch bytes, and UID. |
| `ZkFinger` | UID, finger slot, valid flag, and raw biometric bytes. |
| `ZkUserTemplates` | A user and templates to upload together. |
| `ZkMemoryInfo` | Device usage and capacity counters. |
| `ZkNetworkParameters` | IP address, subnet mask, and gateway. |
| `ZkPacket` | Decoded low-level response header and payload. |

Exceptions derive from `ZkException`, except `ZkProtocolException`, which is in `ZkTeco.Net.Protocol`:

- `ZkConnectionException`: command requested without an active session.
- `ZkNetworkException`: transport or timeout failure.
- `ZkResponseException`: device returned a failure status.
- `ZkProtocolException`: malformed or unsupported packet/data layout.

## Read-only hardware probe

The sample reads metadata, user records, and attendance records. It prints user IDs, names, and attendance details, but omits passwords and template bytes. Fingerprints are read only when explicitly enabled.

```sh
ZKTECO_DEVICE_HOST=192.168.1.201 \
ZKTECO_DEVICE_PASSWORD=0 \
dotnet run --project ZkTeco.Net.Sample
```

Optional variables: `ZKTECO_DEVICE_PORT` overrides port 4370, `ZKTECO_DEVICE_UDP=true` selects UDP, and `ZKTECO_READ_FINGERPRINTS=true` opts in to reading biometric templates. Probe output contains personal data and should be handled accordingly. The sample does not create, update, or delete records, enroll users, unlock doors, restart, or power off the terminal.

## Compatibility and security

Automated tests use a simulated transport. A read-only probe connected to one device reporting platform `ZLM60_TFT` and firmware `Ver 6.60 Sep 6 2016`; bulk-read behavior on that terminal is still being verified. Some firmware declines buffered attendance reads, for which the client has a direct-read fallback. Compatibility is not guaranteed across models or firmware, and write operations have not been validated across device models.

The legacy protocol does not provide transport encryption. The Comm Key does not replace encryption or network controls. Restrict access to the device port and use a trusted, segmented management network.

Treat user passwords, names, IDs, attendance rows, and biometric templates as sensitive data. Avoid storing them in logs or source control; redact them from diagnostics shared externally.

## Build, test, and CI

```sh
dotnet test ZkTeco.Net.sln --configuration Release
dotnet build ZkTeco.Net.sln --configuration Release
dotnet pack ZkTeco.Net/ZkTeco.Net.csproj --configuration Release
```

GitHub Actions runs restore, build, tests, and package creation on pushes to `main` and pull requests. Test results and the `.nupkg` are uploaded as workflow artifacts. Normal CI does not publish to NuGet.

## NuGet release

The release workflow uses NuGet Trusted Publishing through GitHub Actions OIDC; it does not store a long-lived NuGet API key.

Configure a Trusted Publishing policy in the NuGet.org account or organization that owns the package:

| Policy setting | Value |
| --- | --- |
| Policy name | A descriptive name, such as `ZkTeco.Net GitHub Actions release`. |
| Repository owner | `markchristianlacap`. |
| Repository | `ZkTeco.Net`. |
| Workflow file | `release.yml` (filename only; omit `.github/workflows/`). |
| Environment | Leave blank; the workflow does not use a GitHub environment. |
| Glob Patterns and Packages | Enter `ZkTeco.Net` on its own line. |
| Permissions | Push new packages and package versions. |

In GitHub Actions repository secrets, set `NUGET_USER` to the NuGet.org profile username associated with the policy. Use the profile name, not the account email address. The workflow's publish job requests `id-token: write` and exchanges its OIDC token for a short-lived NuGet API key.

Push a tag using the next unused semantic version to publish:

```sh
RELEASE_VERSION="<next-unused-semver>"
RELEASE_TAG="v${RELEASE_VERSION}"
git tag "$RELEASE_TAG"
git push origin "$RELEASE_TAG"
```

Replace the placeholder before running the commands. The workflow validates the tag, builds, tests, packs the package at the tag's version, publishes it to NuGet.org, and creates a GitHub Release with the `.nupkg` attached. NuGet package versions are immutable; use a unique version for every release.

## License

ZkTeco.Net is licensed under GPL-2.0-only as a port of `fananimi/pyzk`. See the `LICENSE` and `NOTICE.md` files before incorporating or redistributing the package.
