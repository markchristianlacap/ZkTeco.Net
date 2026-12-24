# Release process

NuGet publishing uses [Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing) with GitHub Actions OIDC. No long-lived NuGet API key is stored in the repository.

## One-time configuration

### NuGet.org

In the NuGet.org account or organization that will own `ZkTeco.Net`, create a Trusted Publishing policy with:

| Policy field | Value |
| --- | --- |
| Policy name | `ZkTeco.Net GitHub Actions release` (display name; choose any descriptive name) |
| Repository owner | `markchristianlacap` |
| Repository | `ZkTeco.Net` |
| Workflow file | `release.yml` (filename only; omit `.github/workflows/`) |
| Environment | Leave blank; the workflow does not use a GitHub environment. |
| Glob Patterns and Packages | `ZkTeco.Net` on its own line (exact package ID; no wildcard needed). |
| Permissions | Push new packages and package versions. |

Grant the policy permission to push new packages and package versions for `ZkTeco.Net`.
The package pattern is exact, so the policy does not include other package IDs such as the sample or test projects.

### GitHub

Add an Actions repository secret named `NUGET_USER` containing the NuGet.org profile username associated with the publishing policy. Use the profile name, not the account email address.

The release workflow requires `id-token: write` to obtain a GitHub OIDC token and `contents: write` to create a GitHub Release. It exchanges the OIDC token for a short-lived NuGet API key through `NuGet/login@v1`.

## Publishing a release

The workflow runs only for version tags matching `vMAJOR.MINOR.PATCH`, with an optional prerelease or build suffix. The tag supplies the NuGet package version.

```sh
git tag v0.1.1
git push origin v0.1.1
```

The workflow builds the solution, runs tests, packs `ZkTeco.Net`, publishes the package to NuGet.org, then creates a GitHub Release and attaches the `.nupkg` file. Normal branch builds and pull requests do not publish.

NuGet versions are immutable. Use a new version tag for every release; do not reuse a version that is already published. Publishing is an external action: review the tag and workflow run before creating the release tag.
