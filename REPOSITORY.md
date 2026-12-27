# Repository guide

This file contains project maintenance and release information. The NuGet package documentation is in [README.md](README.md).

## Project layout and versions

- `ZkTeco.Net` is the library and NuGet package; it targets .NET 8.
- `ZkTeco.Net.Tests` and `ZkTeco.Net.Sample` target .NET 11. They can reference the .NET 8 library.
- The project file's default package version is `0.1.3`. The release workflow overrides it with the semantic version in the pushed `v*` tag. Use a new, unused NuGet version for every release; package versions are immutable.

## Build and test

```sh
dotnet restore ZkTeco.Net.sln
dotnet test ZkTeco.Net.sln --configuration Release
dotnet build ZkTeco.Net.sln --configuration Release
dotnet pack ZkTeco.Net/ZkTeco.Net.csproj --configuration Release
```

GitHub Actions runs restore, build, tests, and package creation on pushes to `main` and pull requests. Test results and the `.nupkg` are uploaded as workflow artifacts. Normal CI does not publish to NuGet.

## Interactive hardware sample

The sample connects to a device and presents separate menu actions for device info, users, attendance, and live attendance capture. It prints user IDs, names, and attendance details, but omits passwords and template bytes. Fingerprints are read only when explicitly enabled. Live capture temporarily starts verification/event listening; press Ctrl+C to stop it and return to the menu. The sample does not create, update, or delete records, enroll users, unlock doors, restart, or power off the terminal.

```sh
ZKTECO_DEVICE_HOST=192.168.1.201 \
ZKTECO_DEVICE_PASSWORD=0 \
dotnet run --project ZkTeco.Net.Sample
```

If `ZKTECO_DEVICE_HOST` is unset, the sample prompts for the hostname or IP address. Optional variables: `ZKTECO_DEVICE_PORT` overrides port 4370, `ZKTECO_DEVICE_UDP=true` selects UDP, and `ZKTECO_READ_FINGERPRINTS=true` opts in to reading biometric templates. Sample output contains personal data and should be handled accordingly.

## NuGet release

The release workflow uses NuGet Trusted Publishing through GitHub Actions OIDC; it does not store a long-lived NuGet API key.

Configure a Trusted Publishing policy in the NuGet.org account or organization that owns the package:

| Policy setting | Value |
| --- | --- |
| Policy name | A descriptive name, such as `ZkTeco.Net GitHub Actions release`. |
| Repository owner | `markchristianlacap`. |
| Repository | `ZkTeco.Net`. |
| Workflow file | `release.yml` (filename only; omit `.github/workflows/`). |
| Environment | Leave blank; the workflow does not use a GitHub environment. |
| Glob Patterns and Packages | Enter `ZkTeco.Net` on its own line. |
| Permissions | Push new packages and package versions. |

In GitHub Actions repository secrets, set `NUGET_USER` to the NuGet.org profile username associated with the policy. Use the profile name, not the account email address. The workflow's publish job requests `id-token: write` and exchanges its OIDC token for a short-lived NuGet API key.

Push a tag using the next unused semantic version to publish:

```sh
RELEASE_VERSION="<next-unused-semver>"
RELEASE_TAG="v${RELEASE_VERSION}"
git tag "$RELEASE_TAG"
git push origin "$RELEASE_TAG"
```

Replace the placeholder before running the commands. The workflow validates the tag, builds, tests, packs the package at the tag's version, publishes it to NuGet.org, and creates a GitHub Release with the `.nupkg` attached.
