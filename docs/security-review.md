# Security review

**Last reviewed:** 2026-11-17 · **Commit:** a7bbc7f and later (no longer in the history, fixes in `c01ffe8`) · **Open findings:** none, see also the [proposed improvements](#proposed-improvements)

To report a vulnerability, see the [security policy](../SECURITY.md). What NucleoDrive stores and sends is in
the [privacy policy](../PRIVACY.md).

## Scope and limits

Reviewed: the daemon, the sync engine, the app, the CLI wrapper and installer, `install.sh`, the .deb/AppImage
packaging and the GitHub workflows.

Not covered: anything added after the review. That includes the self-updater of the AppImage (since 0.4.0), which
downloads and runs a new version after checking it against `SHA256SUMS` from the same release.

## Threat model

- **Your Drive content is untrusted input.** Names and folder structures can come from shared
  folders, other devices or a compromised account. They must never make NucleoDrive write, move or delete
  outside the sync folder, or run anything.
- **Other users on the same computer** must not be able to control the daemon or read your config.
- **Downloaded programs** (the proton-drive CLI, appimagetool) must be verified before use.
- **Out of scope:** malware already running as you (it can do anything you can), and Proton's own
  servers and CLI.

## Result

The review found eight issues, one of them High. Seven are fixed. The hardening options can't be used in the
AppImage's service, which is an [accepted risk](#residual-risks). The dependency scan
(`dotnet list package --vulnerable --include-transitive`) found **no known vulnerabilities** at the time.

## Findings

Severity: **Critical**, **High**, **Medium**, **Low**, **Info** (hardening). Status: **Open**, **Fixed**, **Accepted**,
**Rejected**. IDs are permanent.

| ID | Finding | Severity | Status | Action | Evidence |
|---|---|---|---|---|---|
| [SEC-001](#sec-001-writing-through-a-local-symlink) | Writing through a local symlink | High | Fixed | None | `c01ffe8`, `SecurityTests` |
| [SEC-002](#sec-002-cli-option-injection) | CLI option injection | Medium | Fixed | None | `c01ffe8`, `bb65aa3`, `OptionInjectionTests` |
| [SEC-003](#sec-003-appimage-login-service-from-a-shared-location) | AppImage login service from a shared location | Medium | Fixed | None | `c01ffe8` |
| [SEC-004](#sec-004-readable-config-and-state) | Readable config and state | Medium | Fixed | None | `c01ffe8` |
| [SEC-005](#sec-005-control-socket-accepts-any-peer) | Control socket accepts any peer | Low | Fixed | None | `c01ffe8` |
| [SEC-006](#sec-006-undecryptable-drive-names-are-uploaded-back) | Undecryptable Drive names are uploaded back | Low | Fixed | None | `c01ffe8`, `SecurityTests` |
| [SEC-007](#sec-007-service-units-without-hardening) | Service units without hardening | Info | Accepted | None. Fixed for the .deb and `install.sh`, not possible for the AppImage | `c01ffe8`, `8be8a43` |
| [SEC-008](#sec-008-github-actions-referenced-by-movable-tags) | GitHub Actions referenced by movable tags | Info | Fixed | None | `c01ffe8` |

### SEC-001: Writing through a local symlink

If you had a symlink inside the sync folder pointing elsewhere (e.g. `Docs/keys → ~/.ssh`), a Drive folder with the same name could have its files downloaded *through* the link, e.g. into `~/.ssh/authorized_keys`. Reproduced in a test before the fix.

**Fix:** The planner leaves everything under any ignored item alone (symlinks are ignored). The executor refuses any local write, move, folder creation or trashing whose path passes through a symlink below the sync folder, checked again right before a download is moved into place. `SecurityTests`

### SEC-002: CLI option injection

A file or folder named like `--help` or `-rf` was passed as a bare argument to `rename` / `create-folder`, so the CLI could read it as an option.

**Fix:** Names are passed after `--` (end of options), which cli-drive 0.9.0 supports for `create-folder` and `rename`, so such files sync normally; paths are always safe because they start with `/`. `OptionInjectionTests`

### SEC-003: AppImage login service from a shared location

Started from `/tmp` or another world-writable folder, the AppImage registered itself as a systemd service and autostart entry. Anyone able to replace that file would run code as you at every login.

**Fix:** Integration is skipped, with an explanation, if the AppImage or its folder is writable by others or not owned by you. Paths with `"`, `%`, `\` or line breaks (which change the meaning of unit and desktop files) are refused, also in `install.sh`.

### SEC-004: Readable config and state

`~/.config/nucleodrive` and `~/.local/state/nucleodrive` were 0775/0664 under the default umask; they list your folders and what is synced where.

**Fix:** Folders 0700, files 0600 (config, state database), existing ones tightened at daemon start.

### SEC-005: Control socket accepts any peer

The daemon trusted anyone who could connect.

**Fix:** It checks `SO_PEERCRED` and refuses other users, as defence in depth behind the 0700 runtime folder and 0600 socket.

### SEC-006: Undecryptable Drive names are uploaded back

Undecryptable Drive names would sync as placeholders ("(name unavailable) …") and be uploaded back as new files.

**Fix:** Kept online-only.

### SEC-007: Service units without hardening

The service units ran without systemd hardening options.

**Fix:** `NoNewPrivileges`, `LockPersonality`, `RestrictRealtime`, `RestrictSUIDSGID`, `SystemCallArchitectures=native` (install.sh, .deb). Not for the AppImage: in a user service each of them implies no-new-privileges, which stops the setuid `fusermount3` that mounts the AppImage, so its service couldn't start.

### SEC-008: GitHub Actions referenced by movable tags

Workflows referenced GitHub Actions by tags that can be moved to other code.

**Fix:** Pinned to commit SHAs (Dependabot keeps them current). Workflows already use least-privilege tokens and pass tag names through environment variables, not `${{ }}` in scripts.

## Existing controls

- You sign in to Proton in your browser. Your password never passes through NucleoDrive.
- Files are encrypted by Proton's CLI on your computer before upload.
- The CLI is always run with an argument list, never through a shell. Remote paths always start with `/my-files`.
- CLI installer: downloads only from `https://proton.me/download/drive/cli/`, verifies Proton's published
  SHA-512, checks it's an ELF executable and that `--version` runs, then installs atomically. Never
  replaces an existing `~/.local/bin/proton-drive` without asking.
- Sync: deletions go to the Drive trash or the desktop Trash, never erased. Mass deletions wait for
  confirmation. A failed listing aborts the pass instead of looking like deletions. Missing or unmounted folders are errors.
  Downloads go through staging and are re-checked before replacing anything. Symlinks are never followed or uploaded.
- Single instance via `flock`. The control socket is in `$XDG_RUNTIME_DIR` (0700), and the socket itself is 0600.
- No credentials are handled by NucleoDrive; the CLI keeps its session in the system keyring.
- appimagetool is pinned by SHA-256. Nothing else is downloaded at install time (Proton's badge icon was dropped).

## Residual risks

- **The AppImage's service runs without the systemd hardening options (SEC-007).** Each of them implies
  no-new-privileges, which stops the AppImage from mounting itself. Use the .deb or `install.sh` to get them.
  Decided on 2026-12-11 (`8be8a43`).

## Proposed improvements

These are ideas for more protection, not rated findings. Priority 1 comes first.

| Priority | Proposal | Why |
|---|---|---|
| 1 | **Sign releases.** Done: GitHub build-provenance attestations for the .deb and the AppImage (checked for 0.4.2 on 2026-12-22). Still to do: a minisign/GPG signature on `SHA256SUMS`. | Users can verify downloads came from this repo's CI. |
| 2 | Name collisions: two Drive files whose names differ only in Unicode normalisation (NFC/NFD, e.g. from macOS) map to different local files. Detect them and keep them online-only with a warning. | Avoids confusing duplicates and re-upload loops. |
| 2 | Stricter sandbox for the service when user namespaces are available: `ProtectSystem=strict`, `ProtectHome=read-only` plus `ReadWritePaths=` for the sync folder, backup sources, state and runtime. Needs the backup folders listed, so generate the unit from config. | Limits damage from a bug in the daemon or the CLI. |
| 3 | Deletion guard as a percentage as well (e.g. more than 20% of a folder), not only a count. | Catches mass deletions in small folders. |
| 3 | If Proton starts signing CLI releases, verify the signature as well as the checksum. | Today the checksum comes from the same server as the binary. |

## History

| Date | Scope | Commit |
|---|---|---|
| 2026-11-17 | Initial review | a7bbc7f and later |
