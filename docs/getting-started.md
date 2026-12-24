# Getting started

## Requirements and installation

ZkTeco.Net targets **.NET 11**. Add the package to your project:

```sh
dotnet add package ZkTeco.Net --version 0.1.0
```

Or add a package reference:

```xml
<PackageReference Include="ZkTeco.Net" Version="0.1.0" />
```

## Connect and read data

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
await device.DisconnectAsync();
```

`DisconnectAsync` sends the protocol exit command and closes the connection. `await using` also disposes the client when the scope ends, including if an operation throws.

## Connection options

| Option | Default | Description |
| --- | --- | --- |
| `Host` | required | Device hostname or IP address. |
| `Port` | `4370` | Device protocol port. |
| `Timeout` | 60 seconds | Timeout for individual I/O operations. Set to `Timeout.InfiniteTimeSpan` to disable it. |
| `Password` | `0` | Numeric Comm Key used if the device requests authentication. It does not encrypt traffic. |
| `ForceUdp` | `false` | Use UDP instead of the default TCP transport. |
| `EncodingName` | `UTF-8` | Encoding for text fields; legacy code pages such as `gbk` are supported. |
| `Verbose` | `false` | Log command/response IDs and payload lengths, never packet contents. |
| `DiagnosticLogger` | `null` | Optional callback for verbose diagnostics; defaults to standard error. |

## Cancellation

All asynchronous client operations accept a `CancellationToken`. Cancellation stops pending I/O; it does not undo a command the terminal has already applied. If a write times out, its result may be unknown. Read the device state before retrying.

## Read-only hardware probe

The repository includes a sample that reads device metadata, users, and attendance. It prints user and attendance fields but omits passwords and fingerprint bytes. The output contains personal data; keep it local or redact it before sharing.

```sh
ZKTECO_DEVICE_HOST=192.168.1.201 \
ZKTECO_DEVICE_PASSWORD=0 \
dotnet run --project ZkTeco.Net.Sample
```

Optional environment variables:

- `ZKTECO_DEVICE_PORT`: override port `4370`.
- `ZKTECO_DEVICE_UDP=true`: force UDP.
- `ZKTECO_READ_FINGERPRINTS=true`: also read biometric templates (opt-in).

The sample does not create, update, or delete device records, enroll users, unlock doors, restart the device, or power it off.
