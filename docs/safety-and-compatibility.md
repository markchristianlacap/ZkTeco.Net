# Safety and compatibility

## Data handling

The protocol can return user passwords and raw biometric templates. Treat `ZkUser.Password`, `ZkFinger.Template`, names, user IDs, and attendance rows as sensitive data. Avoid storing them in logs or source control, and redact them from diagnostics shared externally.

The sample prints user IDs/names and attendance details. It omits user passwords and template bytes. Its optional fingerprint mode reads templates into memory and reports only the count.

## Device-changing operations

Read methods are safe with respect to stored records, though bulk reads issue a temporary-buffer release command. The following APIs change the device or its operating mode:

- Record changes: `CreateUserAsync`, `SetUserAsync`, `DeleteUserAsync`, `DeleteUserByIdAsync`.
- Biometric writes/deletes: `SaveUserTemplateAsync`, `SaveUserTemplatesAsync`, `DeleteUserTemplateAsync`, `EnrollUserAsync`.
- Attendance deletion: `ClearAttendanceAsync` permanently erases the attendance log.
- Full reset: `ClearAllDataAsync` erases users, attendance, and fingerprint data and cannot be undone.
- Device control: enable/disable, door unlock, voice/LCD, verify/capture/event registration, restart, and power-off.

Validate write operations on a non-production terminal before deployment. Enrollment requires on-device interaction; door unlock may actuate a physical relay. Attendance and full-data erasure are irreversible.

## Network security

The legacy port 4370 protocol does not provide transport encryption. The Comm Key does not replace TLS or network controls. Place devices on a trusted, segmented management network and restrict access to port 4370.

Verbose diagnostics log command/response IDs and payload lengths only; payload bytes are not logged.

## Compatibility status

Automated tests use a simulated transport. The read-only probe has confirmed connection and metadata reads on one device reporting platform `ZLM60_TFT` and firmware `Ver 6.60 Sep 6 2016`; bulk attendance may require the direct-read fallback for firmware that declines buffered reads. Compatibility is not guaranteed for every command, model, or firmware, and writes have not been validated across devices.

When reporting an issue, include the model/platform, firmware version, TCP or UDP mode, and the failing command/response code. Redact serial numbers, user data, passwords, and biometric bytes.

## Licensing

ZkTeco.Net is distributed under GPL-2.0-only as a port of `fananimi/pyzk`. See the repository `LICENSE` and `NOTICE.md` before incorporating or redistributing it.
