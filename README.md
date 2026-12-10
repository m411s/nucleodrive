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

## Get it

```bash
cd nucleodrive-net
./install.sh
```

That builds and installs for your user (needs the .NET 10 SDK). To build a `.deb` and an AppImage
instead, run `./package.sh`. Then choose folders on the app's **Sync** page, or run
`nucleodrivectl sync add Documents`.

Everything else (how sync behaves, safety rules, configuration, development) is in
**[nucleodrive-net/README.md](nucleodrive-net/README.md)**.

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

## Privacy and security

NucleoDrive collects nothing: no telemetry, analytics or crash reports. Your files go only to Proton, encrypted
by Proton's CLI, and NucleoDrive never sees your password. Details in **[PRIVACY.md](PRIVACY.md)**.

Found a security problem? Please report it privately, as described in **[SECURITY.md](SECURITY.md)**.

## What's in this repository

| Folder | What it is |
|---|---|
| [`nucleodrive-net/`](nucleodrive-net) | **The app**: .NET 10 + Avalonia. Sync/backup daemon (systemd user service), `nucleodrivectl`, desktop app with tray, tests, install and packaging scripts. |

Plans: [nucleodrive-net/docs/ROADMAP.md](nucleodrive-net/docs/ROADMAP.md). What was checked against the real CLI:
[nucleodrive-net/docs/cli-notes.md](nucleodrive-net/docs/cli-notes.md).

## Licence

[MIT](LICENSE) for NucleoDrive's own code. "Proton" and "Proton Drive" are trademarks of Proton AG.
