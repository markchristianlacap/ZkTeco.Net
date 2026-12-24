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
await device.DisconnectAsync();
```

The API also includes clock updates, user management, attendance clearing, display and voice commands, door control, and maintenance operations. Review [Safety and compatibility](docs/safety-and-compatibility.md) before using device-changing methods; `ClearAllDataAsync` permanently erases stored records.

`GetUserTemplateAsync`, `SaveUserTemplateAsync`, `SaveUserTemplatesAsync`, `EnrollUserAsync`, and `LiveCaptureAsync` support individual templates, high-rate template transfer, enrollment, and realtime attendance events. Enrollment and live capture change the terminal's operating mode and should be scheduled appropriately.

UDP can be selected with `ForceUdp = true`; TCP is the default. Cancellation tokens can be passed to asynchronous operations. A client serializes commands on its session because devices use a single reply sequence.

`GetAttendanceAsync` reads and correlates the device's user list before decoding attendance rows. See [Safety and compatibility](docs/safety-and-compatibility.md) for data-handling guidance.

## Development

Run the test suite locally with:

```sh
dotnet test ZkTeco.Net.sln --configuration Release
```

GitHub Actions restores, builds, tests, and packs the NuGet package on pushes to `main`, pull requests, and manual runs. It uploads test results and the package as workflow artifacts. Publishing to NuGet remains a separate, manual step.

## Documentation

- [Getting started](docs/getting-started.md)
- [API reference](docs/api-reference.md)
- [Safety and compatibility](docs/safety-and-compatibility.md)
- [Release process](docs/release-process.md)
- [Release process](docs/release-process.md)

The package includes generated XML API comments for IntelliSense.

### Read-only device probe

The sample reads metadata, user records, and attendance records, and prints user IDs/names and attendance details. Fingerprint templates are read only when explicitly enabled.

```sh
ZKTECO_DEVICE_HOST=192.168.1.201 \
ZKTECO_DEVICE_PASSWORD=0 \
dotnet run --project ZkTeco.Net.Sample
```

Set `ZKTECO_DEVICE_PORT` to override port 4370, `ZKTECO_DEVICE_UDP=true` to force UDP, or `ZKTECO_READ_FINGERPRINTS=true` to opt into reading biometric templates. The probe does not create, update, or delete device records.

Device-changing operations are documented individually. Automated tests use a simulated transport; hardware integration checks are read-only unless write testing has been explicitly authorized.

## License and attribution

This is an unofficial project and is not affiliated with ZKTeco. It is distributed under GPL-2.0-only. See [`LICENSE`](LICENSE) and [`NOTICE.md`](NOTICE.md) for licensing and attribution details.
