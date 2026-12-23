# NucleoDrive

An unofficial Linux client for [Proton Drive](https://proton.me/drive), built on Proton's official
[`proton-drive` CLI](https://proton.me/support/drive-cli). Not affiliated with or endorsed by Proton AG.
Formerly called pdrive: upgrading keeps your settings and sync state.

- **Two-way sync**: chosen Drive folders stay identical with `~/proton-drive`. Changes on this computer
  upload within seconds. Changes made elsewhere arrive at the next check. Deletions go to the Trash, never
  erased.
- **Backup**: one-way upload of any other local folders.
- **Browse** your Drive: upload, download, sign in through the browser.
- **Tray icon** showing the state (synced, syncing, paused, needs you, error).
- **Settings**: sign in/out, install or update the CLI (verified against Proton's checksums), start at
  login.
- **Updates**: tells you when a new NucleoDrive is released on GitHub; the AppImage updates itself in one
  click (checked against the release's `SHA256SUMS`).

<p align="center">
<picture><source media="(prefers-color-scheme: dark)" srcset="nucleodrive-net/docs/screenshots/readme-sync-dark.png"><img src="nucleodrive-net/docs/screenshots/readme-sync-light.png" alt="NucleoDrive's Sync page: Drive folders with on/off switches, the sync folder and when Drive was last checked" width="720"></picture>
</p>
<p align="center">
<picture><source media="(prefers-color-scheme: dark)" srcset="nucleodrive-net/docs/screenshots/readme-files-dark.png"><img src="nucleodrive-net/docs/screenshots/readme-files-light.png" alt="The Files page: browsing My files on Drive, with upload" width="355"></picture>
<picture><source media="(prefers-color-scheme: dark)" srcset="nucleodrive-net/docs/screenshots/readme-settings-dark.png"><img src="nucleodrive-net/docs/screenshots/readme-settings-light.png" alt="The Settings page: Proton account, the Proton Drive CLI, appearance and startup" width="355"></picture>
</p>

<sub>Screenshots use made-up sample data (regenerate with <code>nucleodrive-net/docs/screenshots/update.sh</code>).</sub>

> [!WARNING]
> **Use at your own risk.** NucleoDrive is an unofficial, third-party app, not made, endorsed or supported by
> Proton AG. It is meant for **personal, non-commercial use**: Proton only allows third-party Drive apps
> for personal, non-commercial projects. NucleoDrive is provided "as is", without warranty of any kind, and its
> authors accept **no responsibility for any data loss** or other damage (see [LICENSE](LICENSE)). Keep
> backups of anything you can't afford to lose.

## Status

In development, before version 1.0: minor versions may change behaviour. See the [changelog](CHANGELOG.md) for what's new
and the [roadmap](docs/roadmap.md) for what's planned.

## Quick start

Download the .deb or the AppImage (x86_64) from the
[latest release](https://github.com/m411s/nucleodrive/releases/latest):

- **.deb** (Debian/Ubuntu): `sudo apt install ./nucleodrive_*.deb`
- **AppImage**: `chmod +x nucleodrive-*.AppImage`, then run it

Or build and install it for your user (needs the .NET 10 SDK):

```bash
cd nucleodrive-net
./install.sh
```

Then choose folders on the app's **Sync** page, or run
`nucleodrivectl sync add Documents`.

How sync behaves, its safety rules and the configuration are in the **[app guide](nucleodrive-net/README.md)**.

## Limits of the Proton Drive CLI

NucleoDrive does everything through Proton's official `proton-drive` command-line tool. That keeps your
password and encryption in Proton's hands, but the CLI has limits NucleoDrive can't work around:

- **Changes made elsewhere aren't instant.** The CLI can't report what changed on Drive, so NucleoDrive checks
  every hour by default (backing off while nothing changes); you can choose every 30 minutes to every 4
  hours, or only on **Sync now**, on the Sync page. **Sync now** always checks straight away.
  Changes on this computer upload within seconds.
- **Checking Drive takes a while.** Each CLI run takes about 1.5 s and lists one folder, so a check of
  hundreds of folders takes a minute or more (4 run at once).
- **No online-only files.** Synced folders are fully downloaded; there are no placeholders that download
  when opened. Folders you don't sync stay browsable on the Files page.
- **Proton Docs and Sheets can't be downloaded.** They stay online-only; open them on the web.
- **Only My files.** "Shared with me", Photos and Devices aren't synced.
- **No progress within a single file.** Big uploads and downloads show progress per file, not per byte.
- **Names Drive can't decrypt** stay online-only.
- **Signing in needs a browser and a system keyring** (GNOME Keyring, KWallet, …), where the CLI keeps the
  session.

## Development

The app is in [`nucleodrive-net/`](nucleodrive-net): .NET 10 and Avalonia, with a sync and backup daemon (systemd user
service), `nucleodrivectl`, a desktop app with tray, tests, and install and packaging scripts. Run the tests with
`./test.sh` in that folder. See the app guide for the [layout](nucleodrive-net/README.md#layout) and
[development](nucleodrive-net/README.md#develop), and [Releases](docs/deployment.md) for publishing a version.

## Documentation

| Document | Contents |
|---|---|
| [App guide](nucleodrive-net/README.md) | Sync, installation, configuration and development |
| [Architecture](docs/architecture.md) | Structure, sync flow, stored data and risks |
| [Changelog](CHANGELOG.md) | Changes in each version |
| [Roadmap](docs/roadmap.md) | Planned and completed work |
| [Releases](docs/deployment.md) | Publishing and verifying a version |
| [Security review](docs/security-review.md) | Threat model, findings and controls |
| [Privacy policy](PRIVACY.md) | What is stored and sent |
| [CLI notes](docs/cli-notes.md) | What was checked against the real Proton Drive CLI |
| [Performance review](docs/performance.md) | Measurements and optimisations |

## Privacy and security

NucleoDrive collects nothing: no telemetry, analytics or crash reports. Your files go only to Proton, encrypted
by Proton's CLI, and NucleoDrive never sees your password. Details in **[PRIVACY.md](PRIVACY.md)**.

Found a security problem? Please report it privately, as described in **[SECURITY.md](SECURITY.md)**.

## Licence

[MIT](LICENSE) for NucleoDrive's own code. "Proton" and "Proton Drive" are trademarks of Proton AG.
Third-party components: [THIRD-PARTY-NOTICES.md](nucleodrive-net/THIRD-PARTY-NOTICES.md).
