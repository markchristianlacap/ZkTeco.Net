// Read-only hardware sample; prints requested user/attendance fields but never passwords/templates.
using System.Text.Json;
using ZkTeco.Net;

var host = Environment.GetEnvironmentVariable("ZKTECO_DEVICE_HOST");
if (string.IsNullOrWhiteSpace(host))
{
    Console.Write("Device hostname or IP address: ");
    host = Console.ReadLine();
}

if (string.IsNullOrWhiteSpace(host))
{
    Console.Error.WriteLine("Set ZKTECO_DEVICE_HOST or enter a device hostname or IP address.");
    return 2;
}

if (!int.TryParse(Environment.GetEnvironmentVariable("ZKTECO_DEVICE_PORT") ?? "4370", out var port))
{
    Console.Error.WriteLine("ZKTECO_DEVICE_PORT must be a valid TCP/UDP port number.");
    return 2;
}

if (!uint.TryParse(Environment.GetEnvironmentVariable("ZKTECO_DEVICE_PASSWORD") ?? "0", out var password))
{
    Console.Error.WriteLine("ZKTECO_DEVICE_PASSWORD must be an unsigned integer.");
    return 2;
}

var forceUdp = string.Equals(Environment.GetEnvironmentVariable("ZKTECO_DEVICE_UDP"), "true", StringComparison.OrdinalIgnoreCase);
var includeBiometrics = string.Equals(Environment.GetEnvironmentVariable("ZKTECO_READ_FINGERPRINTS"), "true", StringComparison.OrdinalIgnoreCase);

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

    Console.WriteLine($"Connecting to {host}:{port}...");
    await device.ConnectAsync();
    Console.WriteLine("Connected. Select an action:");

    var keepRunning = true;
    while (keepRunning)
    {
        Console.WriteLine();
        Console.WriteLine("1. Device info");
        Console.WriteLine("2. Users");
        Console.WriteLine("3. Attendance");
        Console.WriteLine("4. Live attendance capture");
        Console.WriteLine("Q. Quit");
        Console.Write("Selection: ");

        switch (Console.ReadLine()?.Trim().ToLowerInvariant())
        {
            case "1":
                try
                {
                    await ReadDeviceInfoAsync(device);
                }
                catch (Exception exception)
                {
                    Console.Error.WriteLine($"Device info read failed: {exception.Message}");
                }

                break;
            case "2":
                try
                {
                    await ReadUsersAsync(device, includeBiometrics);
                }
                catch (Exception exception)
                {
                    Console.Error.WriteLine($"User read failed: {exception.Message}");
                }

                break;
            case "3":
                try
                {
                    await ReadAttendanceAsync(device);
                }
                catch (Exception exception)
                {
                    Console.Error.WriteLine($"Attendance read failed: {exception.Message}");
                }

                break;
            case "4":
                try
                {
                    await CaptureLiveAttendanceAsync(device);
                }
                catch (Exception exception)
                {
                    Console.Error.WriteLine($"Live capture failed: {exception.Message}");
                }

                break;
            case "q":
                keepRunning = false;
                break;
            case null:
                keepRunning = false;
                break;
            default:
                Console.WriteLine("Choose 1, 2, 3, 4, or Q.");
                break;
        }
    }

    await device.DisconnectAsync();
    Console.WriteLine("Disconnected.");
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine($"Device operation failed: {exception.Message}");
    return 1;
}

static async Task ReadDeviceInfoAsync(ZkClient device)
{
    Console.WriteLine($"Firmware: {await device.GetFirmwareVersionAsync()}");
    Console.WriteLine($"Serial: {await device.GetSerialNumberAsync()}");
    Console.WriteLine($"Platform: {await device.GetPlatformAsync()}");
    Console.WriteLine($"Device time: {await device.GetTimeAsync():O}");

    var memory = await device.GetMemoryInfoAsync();
    Console.WriteLine($"Device counters: {memory.Users} users, {memory.AttendanceRecords} attendance records");
}

static async Task ReadUsersAsync(ZkClient device, bool includeBiometrics)
{
    Console.WriteLine("Reading user records...");
    var users = await device.GetUsersAsync();
    Console.WriteLine($"User records read: {users.Count}");
    foreach (var user in users)
    {
        Console.WriteLine(
            $"User uid={user.Uid} userId={JsonSerializer.Serialize(user.UserId)} " +
            $"name={JsonSerializer.Serialize(user.Name)} privilege={user.Privilege} " +
            $"group={JsonSerializer.Serialize(user.GroupId)} card={user.Card} disabled={user.IsDisabled}");
    }

    if (includeBiometrics)
    {
        var fingerprints = await device.GetFingerprintsAsync();
        Console.WriteLine($"Fingerprint templates read: {fingerprints.Count}");
    }
}

static async Task ReadAttendanceAsync(ZkClient device)
{
    Console.WriteLine("Reading attendance records...");
    var attendance = await device.GetAttendanceAsync();
    Console.WriteLine($"Attendance records read: {attendance.Count}");
    foreach (var record in attendance)
    {
        Console.WriteLine(
            $"Attendance uid={record.Uid} userId={JsonSerializer.Serialize(record.UserId)} " +
                $"timestamp={record.Timestamp:yyyy-MM-dd HH:mm:ss} status={record.Status} punch={record.Punch}");
    }
}

static async Task CaptureLiveAttendanceAsync(ZkClient device)
{
    using var cancellation = new CancellationTokenSource();
    ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
    {
        eventArgs.Cancel = true;
        cancellation.Cancel();
    };

    Console.WriteLine("Live attendance capture started. Press Ctrl+C to stop and return to the menu.");
    Console.CancelKeyPress += cancelHandler;
    try
    {
        await foreach (var attendance in device.LiveCaptureAsync(cancellationToken: cancellation.Token))
        {
            if (attendance is null)
            {
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] No event received; still listening...");
                continue;
            }

            Console.WriteLine(
                $"[{DateTime.Now:HH:mm:ss}] Attendance uid={attendance.Uid} " +
                $"userId={JsonSerializer.Serialize(attendance.UserId)} " +
                $"timestamp={attendance.Timestamp:yyyy-MM-dd HH:mm:ss} " +
                $"status={attendance.Status} punch={attendance.Punch}");
        }
    }
    catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
    {
        // Ctrl+C stops the async stream, allowing its event cleanup to run before returning to the menu.
    }
    finally
    {
        Console.CancelKeyPress -= cancelHandler;
    }

    Console.WriteLine("Live capture stopped.");
}
