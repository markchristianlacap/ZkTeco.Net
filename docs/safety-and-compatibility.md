# Safety and compatibility

## Data handling

The protocol can return user passwords and raw biometric templates. Treat `ZkUser.Password`, `ZkFinger.Template`, names, user IDs, and attendance records as sensitive data. Do not commit them to source control or include them in logs. Redact them from diagnostics before sharing externally.

The sample prints user IDs, names, and attendance details. It omits user passwords and template bytes. Its optional fingerprint mode reads templates into memory but reports only their count.

## Device-changing operations

Read methods do not change stored records, although bulk reads send a command to release the device's temporary data buffer. The following APIs change device data, control, or operating mode:

- Record changes: `CreateUserAsync`, `SetUserAsync`, `DeleteUserAsync`, `DeleteUserByIdAsync`.
- Biometric writes/deletes: `SaveUserTemplateAsync`, `SaveUserTemplatesAsync`, `DeleteUserTemplateAsync`, `DeleteUserTemplateByIdAsync`, `EnrollUserAsync`.
- Attendance deletion: `ClearAttendanceAsync` permanently erases the attendance log.
- Full reset: `ClearAllDataAsync` erases users, attendance, and fingerprint data and cannot be undone.
- Device control: `SetTimeAsync`, enable/disable, door unlock, voice/LCD, verify/capture/event registration, restart, and power-off.

Test device-changing operations on a non-production terminal before deployment. Enrollment requires on-device interaction; door unlock may actuate a physical relay. Attendance and full-data erasure are irreversible.

## Network security

The legacy protocol, commonly using port 4370, does not encrypt traffic. The Comm Key is not a substitute for encryption or network controls. Place devices on a trusted, segmented management network and restrict access to the device port.

Verbose diagnostics log command/response IDs and payload lengths only; payload bytes are not logged.

## Compatibility status

Automated tests use a simulated transport. A read-only probe has connected and read metadata from a device reporting platform `ZLM60_TFT` and firmware `Ver 6.60 Sep 6 2016`. Some firmware may decline buffered attendance reads, in which case the client can use a direct-read fallback. Compatibility is not guaranteed for every command, model, or firmware. Write operations have not been validated across device models.

When reporting an issue, include the device model or platform, firmware version, TCP or UDP mode, and failing command or response code. Redact serial numbers, user data, passwords, and biometric bytes.

## Licensing

ZkTeco.Net is distributed under GPL-2.0-only and is based on `fananimi/pyzk`. Read the repository's `LICENSE` and `NOTICE.md` before incorporating or redistributing the project.
