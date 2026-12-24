# PyZk.Net

An unofficial, async-first .NET client for ZKTeco-compatible attendance devices. This project ports the public functionality of [fananimi/pyzk](https://github.com/fananimi/pyzk) to .NET 11 and is licensed under GPL-2.0-only.

> **Early development:** Connection/session handling, transport, device metadata, clock and memory reads, bulk reads, and initial user/device commands are implemented. Fingerprint upload, single-template operations, live capture, and enrollment remain in progress. Device compatibility depends on firmware and has not yet been validated against hardware.

## Current API

```csharp
using PyZk.Net;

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

UDP can be selected with `ForceUdp = true`; TCP is the default. Cancellation tokens can be passed to asynchronous operations. A client serializes commands on its session because devices use a single reply sequence.

`GetAttendanceAsync` reads and correlates the device's user list before decoding attendance rows. User names, IDs, passwords, attendance events, and biometric templates may be sensitive; do not log or commit device data without sanitizing it.

## Development

```sh
dotnet test PyZk.Net.sln
```

Device operations that modify records or device state will be explicitly documented. Automated tests should use a simulated transport; hardware integration checks are intended to be read-only unless a test is explicitly designed and authorized otherwise.

## License and attribution

This is an unofficial project and is not affiliated with ZKTeco. It is distributed under GPL-2.0-only. See [`LICENSE`](LICENSE) and [`NOTICE.md`](NOTICE.md) for licensing and attribution details.
