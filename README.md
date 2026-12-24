# ZkTeco.Net

ZkTeco.Net is an unofficial, async-first .NET client for ZKTeco-compatible attendance devices. It ports public functionality from [fananimi/pyzk](https://github.com/fananimi/pyzk) to .NET 11 and is licensed under GPL-2.0-only.

> **Early development:** The client supports sessions, TCP and UDP transport, device information, record reads and writes, template transfer, enrollment, and live capture. Automated tests use a simulated transport. Hardware compatibility is still being validated.

## Quick start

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

The client targets **.NET 11**. See [Getting started](docs/getting-started.md) for installation, connection options, and the read-only sample.

The API also includes clock updates, user management, attendance clearing, display and voice commands, door control, and maintenance operations. Review [Safety and compatibility](docs/safety-and-compatibility.md) before using device-changing methods. In particular, `ClearAllDataAsync` permanently erases stored records.

`GetUserTemplateAsync`, `SaveUserTemplateAsync`, `SaveUserTemplatesAsync`, `EnrollUserAsync`, and `LiveCaptureAsync` support individual templates, high-rate template transfer, enrollment, and real-time attendance events. Enrollment and live capture change the terminal's operating mode and should be scheduled appropriately.

UDP can be selected with `ForceUdp = true`; TCP is the default. Cancellation tokens can be passed to asynchronous operations. A client serializes commands on its session because devices use a single reply sequence.

`GetAttendanceAsync` reads the device's user list to associate attendance rows with users. See [Safety and compatibility](docs/safety-and-compatibility.md) for data-handling guidance.

## Development

Run the test suite locally with:

```sh
dotnet test ZkTeco.Net.sln --configuration Release
```

GitHub Actions restores, builds, and tests the solution, then uploads test results and the NuGet package as artifacts. Version tags publish the package to NuGet; see the [release process](docs/release-process.md).

## Documentation

- [Getting started](docs/getting-started.md)
- [API reference](docs/api-reference.md)
- [Safety and compatibility](docs/safety-and-compatibility.md)
- [Release process](docs/release-process.md)

The NuGet package includes generated XML API comments for IntelliSense and a copy of this README and the guides.

### Read-only device probe

The included sample reads device metadata, user records, and attendance records. It prints user IDs, names, and attendance details. Fingerprint templates are read only when explicitly enabled.

```sh
ZKTECO_DEVICE_HOST=192.168.1.201 \
ZKTECO_DEVICE_PASSWORD=0 \
dotnet run --project ZkTeco.Net.Sample
```

Set `ZKTECO_DEVICE_PORT` to override port 4370, `ZKTECO_DEVICE_UDP=true` to use UDP, or `ZKTECO_READ_FINGERPRINTS=true` to opt in to reading biometric templates. The probe does not create, update, or delete device records. Its output contains personal data; handle it accordingly.

Device-changing operations are documented individually. Do not run write tests against a production terminal.

## License and attribution

This is an unofficial project and is not affiliated with ZKTeco. It is distributed under GPL-2.0-only. See [`LICENSE`](LICENSE) and [`NOTICE.md`](NOTICE.md) for licensing and attribution details.
