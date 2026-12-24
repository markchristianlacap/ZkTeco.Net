# Safety and compatibility

## Data handling

The device protocol can return user passwords and raw biometric templates. Treat `ZkUser.Password`, `ZkFinger.Template`, names, user IDs, and attendance rows as sensitive. Do not write them to logs, commit them, or send unsanitized diagnostics to third parties.

The sample prints user IDs/names and attendance details because it is intended for local testing. It never prints user passwords or template bytes. Its optional fingerprint mode reads biometric bytes into memory but only reports the count.

## Device-changing operations

Read methods are safe with respect to stored records, though bulk reads issue a temporary-buffer release command. The following APIs change the device or its operating mode:

- Record changes: `CreateUserAsync`, `SetUserAsync`, `DeleteUserAsync`, `DeleteUserByIdAsync`.
- Biometric writes/deletes: `SaveUserTemplateAsync`, `SaveUserTemplatesAsync`, `DeleteUserTemplateAsync`, `EnrollUserAsync`.
- Attendance deletion: `ClearAttendanceAsync` permanently erases the attendance log.
- Full reset: `ClearAllDataAsync` erases users, attendance, and fingerprint data and cannot be undone.
- Device control: enable/disable, door unlock, voice/LCD, verify/capture/event registration, restart, and power-off.

Test mutations on a non-production device first. In particular, enrollment requires a person at the terminal, door unlock can actuate a physical relay, and clearing data is irreversible.

## Network security

The legacy port 4370 protocol is not encrypted. The Comm Key is a protocol authentication value, not TLS. Keep devices on a trusted, segmented management network and avoid exposing port 4370 to untrusted networks.

Verbose diagnostics log command/response IDs and payload lengths only; payload bytes are not logged.

## Compatibility status

Automated tests use a simulated transport. The read-only probe has confirmed connection and metadata reads on one device reporting platform `ZLM60_TFT` and firmware `Ver 6.60 Sep 6 2016`; bulk attendance may require the direct-read fallback for firmware that declines buffered reads. Compatibility is not guaranteed for every command, model, or firmware, and writes have not been validated across devices.

When reporting an issue, include the model/platform, firmware version, TCP or UDP mode, and the failing command/response code. Redact serial numbers, user data, passwords, and biometric bytes.

## Licensing

ZkTeco.Net is distributed under GPL-2.0-only as a port of `fananimi/pyzk`. See the repository `LICENSE` and `NOTICE.md` before incorporating or redistributing it.
