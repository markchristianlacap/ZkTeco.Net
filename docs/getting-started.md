# Getting started

## Requirements and installation

ZkTeco.Net targets **.NET 11**. Add the package to a project:

```sh
dotnet add package ZkTeco.Net --version 0.1.0
```

Or add a package reference:

```xml
<PackageReference Include="ZkTeco.Net" Version="0.1.0" />
```

## Connect and read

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

Console.WriteLine($"{firmware}: {users.Count} users, {attendance.Count} attendance rows");
```

`await using` closes the transport if an exception occurs. To send the protocol exit command explicitly, call `DisconnectAsync` before leaving the scope.

## Connection options

| Option | Default | Description |
| --- | --- | --- |
| `Host` | required | Device hostname or IP address. |
| `Port` | `4370` | Device protocol port. |
| `Timeout` | 60 seconds | Per-I/O timeout; set to `Timeout.InfiniteTimeSpan` to disable. |
| `Password` | `0` | Numeric Comm Key used if the device requests authentication. |
| `ForceUdp` | `false` | Use UDP rather than the default TCP transport. |
| `EncodingName` | `UTF-8` | Encoding for text fields; legacy code pages such as `gbk` are supported. |
| `Verbose` | `false` | Log command/response IDs and payload lengths, never packet contents. |
| `DiagnosticLogger` | `null` | Optional callback for verbose diagnostics; defaults to standard error. |

## Cancellation

All asynchronous client operations accept a `CancellationToken`. Cancellation stops pending I/O; it does not roll back a command already applied by the terminal. Treat timeouts during writes as ambiguous and read device state before retrying.

## Read-only hardware probe

The repository includes a sample that reads device metadata, users, and attendance. It prints user and attendance fields but omits passwords and fingerprint bytes. Its output contains personal data; keep it local or redact it before sharing.

```sh
ZKTECO_DEVICE_HOST=192.168.1.201 \
ZKTECO_DEVICE_PASSWORD=0 \
dotnet run --project ZkTeco.Net.Sample
```

Optional environment variables:

- `ZKTECO_DEVICE_PORT`: override port `4370`.
- `ZKTECO_DEVICE_UDP=true`: force UDP.
- `ZKTECO_READ_FINGERPRINTS=true`: also read biometric templates (opt-in).

The sample does not create, update, delete, enroll, unlock, restart, or power off the device.
