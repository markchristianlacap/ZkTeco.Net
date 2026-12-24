# ZkTeco.Net

An unofficial, async-first .NET client for ZKTeco-compatible attendance devices. This project ports the public functionality of [fananimi/pyzk](https://github.com/fananimi/pyzk) to .NET 11 and is licensed under GPL-2.0-only.

> **Early development:** Connection/session handling, TCP/UDP transport, metadata, bulk reads, user operations, template transfer, enrollment, and live capture are implemented with simulated protocol tests. Hardware compatibility has not yet been validated.

## Current API

```csharp
using ZkTeco.Net;

await using var device = new ZkClient(new ZkClientOptions
{
    Host = "192.168.1.201",
    Port = 4370,
    Timeout = TimeSpan.FromSeconds(5),
    Password = 0
});

await device.ConnectAsync();
Console.WriteLine(await device.GetFirmwareVersionAsync());
Console.WriteLine(await device.GetSerialNumberAsync());
Console.WriteLine(await device.GetTimeAsync());
var memory = await device.GetMemoryInfoAsync();
Console.WriteLine($"Users: {memory.Users}/{memory.UserCapacity}");
var users = await device.GetUsersAsync();
var attendance = await device.GetAttendanceAsync();
var fingerprints = await device.GetFingerprintsAsync();
await device.DisconnectAsync();
```

The client also exposes device clock updates, user create/update/delete, attendance clearing, display/voice commands, door control, and maintenance operations. These calls can modify device state; `ClearAllDataAsync` erases users, attendance, and fingerprint data and cannot be undone.

`GetUserTemplateAsync`, `SaveUserTemplateAsync`, `SaveUserTemplatesAsync`, `EnrollUserAsync`, and `LiveCaptureAsync` cover individual templates, high-rate template transfer, enrollment, and realtime attendance events. Enrollment and live capture alter the device's current operating mode; avoid running them against a production terminal without an approved maintenance window.

UDP can be selected with `ForceUdp = true`; TCP is the default. Cancellation tokens can be passed to asynchronous operations. A client serializes commands on its session because devices use a single reply sequence.

`GetAttendanceAsync` reads and correlates the device's user list before decoding attendance rows. User names, IDs, passwords, attendance events, and biometric templates may be sensitive; do not log or commit device data without sanitizing it.

## Development

```sh
dotnet test ZkTeco.Net.sln
```

## Documentation

- [Getting started](docs/getting-started.md)
- [API reference](docs/api-reference.md)
- [Safety and compatibility](docs/safety-and-compatibility.md)

The package includes generated XML API comments for IntelliSense.

### Read-only device probe

The sample reads metadata, user records, and attendance records, and prints user IDs/names and attendance details. It never prints user passwords or fingerprint template bytes. Fingerprint templates are read only when explicitly enabled. Output contains personal data; handle it locally and redact it before sharing.

```sh
ZKTECO_DEVICE_HOST=192.168.1.201 \
ZKTECO_DEVICE_PASSWORD=0 \
dotnet run --project ZkTeco.Net.Sample
```

Set `ZKTECO_DEVICE_PORT` to override port 4370, `ZKTECO_DEVICE_UDP=true` to force UDP, or `ZKTECO_READ_FINGERPRINTS=true` to opt into reading biometric templates. The probe does not create, update, or delete device records.

Device operations that modify records or device state will be explicitly documented. Automated tests should use a simulated transport; hardware integration checks are intended to be read-only unless a test is explicitly designed and authorized otherwise.

## License and attribution

This is an unofficial project and is not affiliated with ZKTeco. It is distributed under GPL-2.0-only. See [`LICENSE`](LICENSE) and [`NOTICE.md`](NOTICE.md) for licensing and attribution details.
