# Release process

NuGet publishing uses [Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing) with GitHub Actions OpenID Connect (OIDC). The repository does not store a long-lived NuGet API key.

## One-time configuration

### NuGet.org

In the NuGet.org account or organization that owns `ZkTeco.Net`, create a Trusted Publishing policy with these values:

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

The release workflow needs `id-token: write` to obtain a GitHub OIDC token and `contents: write` to create a GitHub Release. `NuGet/login@v1` exchanges the token for a short-lived NuGet API key.

## Publishing a release

Push a version tag to start a release. The workflow accepts tags in the form `vMAJOR.MINOR.PATCH`, with an optional prerelease or build suffix. The tag supplies the NuGet package version.

```sh
RELEASE_VERSION="<next-unused-semver>"
RELEASE_TAG="v${RELEASE_VERSION}"
git tag "$RELEASE_TAG"
git push origin "$RELEASE_TAG"
```

Replace `<next-unused-semver>` with the next unused semantic version before running these commands.

The workflow builds and tests the solution, packs `ZkTeco.Net`, publishes the package to NuGet.org, and then creates a GitHub Release with the `.nupkg` attached. Normal branch builds and pull requests do not publish packages.

NuGet versions are immutable. Use a new version tag for every release; do not reuse a version that is already published. Publishing is an external action, so review the version and workflow configuration before pushing the tag.
