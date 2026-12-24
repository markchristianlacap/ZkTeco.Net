// Read-only hardware smoke test; does not print or persist user/attendance contents.
using PyZk.Net;

var host = Environment.GetEnvironmentVariable("PYZK_DEVICE_HOST");
if (string.IsNullOrWhiteSpace(host))
{
    Console.Error.WriteLine("Set PYZK_DEVICE_HOST to the device hostname or IP address.");
    return 2;
}

if (!int.TryParse(Environment.GetEnvironmentVariable("PYZK_DEVICE_PORT") ?? "4370", out var port))
{
    Console.Error.WriteLine("PYZK_DEVICE_PORT must be a valid TCP/UDP port number.");
    return 2;
}

if (!uint.TryParse(Environment.GetEnvironmentVariable("PYZK_DEVICE_PASSWORD") ?? "0", out var password))
{
    Console.Error.WriteLine("PYZK_DEVICE_PASSWORD must be an unsigned integer.");
    return 2;
}

var forceUdp = string.Equals(Environment.GetEnvironmentVariable("PYZK_DEVICE_UDP"), "true", StringComparison.OrdinalIgnoreCase);
var includeBiometrics = string.Equals(Environment.GetEnvironmentVariable("PYZK_READ_FINGERPRINTS"), "true", StringComparison.OrdinalIgnoreCase);

try
{
    await using var device = new ZkClient(new ZkClientOptions
    {
        Host = host,
        Port = port,
        Password = password,
        ForceUdp = forceUdp,
        Timeout = TimeSpan.FromSeconds(10)
    });

    await device.ConnectAsync();
    Console.WriteLine($"Firmware: {await device.GetFirmwareVersionAsync()}");
    Console.WriteLine($"Serial: {await device.GetSerialNumberAsync()}");
    Console.WriteLine($"Platform: {await device.GetPlatformAsync()}");
    Console.WriteLine($"Device time: {await device.GetTimeAsync():O}");

    var memory = await device.GetMemoryInfoAsync();
    Console.WriteLine($"Device counters: {memory.Users} users, {memory.AttendanceRecords} attendance records");
    Console.WriteLine("Reading user records...");
    var users = await device.GetUsersAsync();
    Console.WriteLine($"User records read: {users.Count}");
    Console.WriteLine("Reading attendance records...");
    var attendance = await device.GetAttendanceAsync();
    Console.WriteLine($"Attendance records read: {attendance.Count} (device counter: {memory.AttendanceRecords})");

    if (includeBiometrics)
    {
        var fingerprints = await device.GetFingerprintsAsync();
        Console.WriteLine($"Fingerprint templates read: {fingerprints.Count}");
    }

    await device.DisconnectAsync();
    Console.WriteLine("Read-only probe completed. Record contents were not printed or saved.");
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine($"Device read failed: {exception.Message}");
    return 1;
}
