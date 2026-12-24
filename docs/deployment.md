# Releases

NucleoDrive has no servers. Users get it from [GitHub Releases](https://github.com/m411s/nucleodrive/releases) as a .deb
or an AppImage for x86_64. To build packages locally, see
[Packages](../nucleodrive-net/README.md#packages-deb-appimage).

## Publish a release

1. Add the new version and its date to [CHANGELOG.md](../CHANGELOG.md). The .deb ships this file.
2. Set the same version in [Directory.Build.props](../nucleodrive-net/Directory.Build.props), so local builds report it.
3. Merge both into `main` and wait for CI.
4. Push a tag such as `v0.4.2`. A tag with a hyphen, such as `v1.0.0-beta.1`, becomes a prerelease.

The [release workflow](../.github/workflows/release.yml) then runs the tests, builds and checks both packages, signs
their build provenance and creates a draft. Check the SPDX inventory, checksums and packages before publishing.
Use stable, alpha.N, beta.N or rc.N tags on reviewed main commits. Debian packages map the suffix separator to `~` so prereleases sort before stable. Installed AppImages offer the latest release as an update.

To try the packaging without publishing, run the workflow by hand (**Actions › Release › Run workflow**). It keeps the
packages as a workflow artifact and creates no release.

## Verify

The release contains the .deb, the AppImage, its `.zsync` file and `SHA256SUMS`. In the download folder:

```bash
sha256sum -c SHA256SUMS
gh attestation verify nucleodrive_<version>_amd64.deb -R m411s/nucleodrive
gh attestation verify nucleodrive-<version>-x86_64.AppImage -R m411s/nucleodrive
```
