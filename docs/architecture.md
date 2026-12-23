# Architecture

Technical overview of **NucleoDrive**, an unofficial Linux client for Proton Drive, for developers and reviewers. It
describes the system as built. How the app behaves for users is in the [app guide](../nucleodrive-net/README.md), planned
work in the [roadmap](roadmap.md), security findings in the [security review](security-review.md), measurements in the
[performance review](performance.md) and releases in [deployment.md](deployment.md).

The structure loosely follows [arc42](https://arc42.org). Paths such as `src/` and `tests/` are relative to
[`nucleodrive-net/`](../nucleodrive-net).

| You are … | Start with |
|---|---|
| New to the project | 1 Context · 3 Solution strategy · 4 Building blocks |
| Changing sync | 5 Runtime · 7 Stored data · 6 Cross-cutting concepts |
| Security reviewer | 1 Context · 6 Cross-cutting concepts · 9 Risks |

Status: in development, before version 1.0. Released as a .deb and an AppImage for x86_64.

## 1. Context and scope

NucleoDrive keeps chosen Drive folders identical with a local folder, backs up other folders one way, and lets you browse
Drive. It has no server of its own. All Drive access goes through Proton's official `proton-drive` command-line tool.

```mermaid
flowchart LR
    user(["User<br/>desktop, tray, terminal"])
    nd["NucleoDrive<br/>app, daemon, nucleodrivectl"]
    files[("Local folders<br/>sync folder, backup folders")]
    trash[("Desktop Trash")]
    cli["proton-drive CLI<br/>by Proton"]
    keyring[("System keyring<br/>Proton session")]
    drive["Proton Drive"]
    site["proton.me<br/>CLI downloads"]
    github["GitHub Releases<br/>NucleoDrive updates"]

    user --> nd
    nd <--> files
    nd --> trash
    nd -- "starts a process per operation" --> cli
    cli --> keyring
    cli -- "encrypted files and names" --> drive
    nd -- "release index, download" --> site
    nd -- "latest release, download" --> github
```

**In scope:** two-way sync of folders in My files, one-way backup, browsing with upload and download, sign-in through the
browser, installing and updating the CLI, updating the AppImage.

**Not in scope as built:** online-only placeholder files, "Shared with me", Photos and Devices, Proton Docs and Sheets. The
[README](../README.md#limits-of-the-proton-drive-cli) explains which of these limits come from the CLI.

## 2. Quality goals and constraints

The repository has no ranked list of quality goals. These recur in its documents and code:

| Goal | What it means here |
|---|---|
| **No data loss** | Deletions go to a trash and are never erased. Incomplete information stops a pass instead of looking like deletions. |
| **Drive content is untrusted** | Names and folder structures from Drive must not lead to writes outside the sync folder or run anything ([threat model](security-review.md#threat-model)). |
| **Privacy** | No telemetry. NucleoDrive never handles the Proton password or session ([privacy policy](../PRIVACY.md)). |
| **Few CLI calls** | Each call costs about 1.5 s, so the number of calls decides the speed ([measurements](performance.md#measurements)). |

### Constraints

- The CLI has no event feed and lists one folder at a time. Changes made elsewhere need a full crawl.
- Proton asks third-party apps not to traverse the file tree frequently, and allows them for personal, non-commercial use only.
- The CLI's JSON and messages are undocumented. What was checked, and against which version, is in the [CLI notes](cli-notes.md).
- Linux only: systemd user services, inotify, `flock`, `statx`, Unix sockets, Freedesktop Trash and XDG paths.

## 3. Solution strategy

| Concern | Approach |
|---|---|
| Drive access | A thin wrapper runs the official CLI. Encryption and the session stay in Proton's code. |
| Processes | A background daemon syncs. The app and `nucleodrivectl` are clients, so sync continues when the window is closed. |
| Two-way sync | Three-way comparison of local state, remote state and a stored baseline. Planning is pure code, separate from execution. |
| Detecting changes | inotify for local changes, periodic crawls for Drive. The wait between crawls grows while nothing changes. |
| Communication | JSON-RPC over a Unix socket. The daemon pushes status changes to its clients. |
| State | SQLite for what was synced, a JSON file for settings that people can edit. |
| User interface | Avalonia with view models (CommunityToolkit.Mvvm). Services sit behind interfaces so view models can be tested without a window. |
| Delivery | Self-contained .NET builds, packaged as a .deb and an AppImage by one script. |

## 4. Building blocks

### 4.1 Processes

```mermaid
flowchart TB
    subgraph session["User session"]
        app["nucleodrive<br/>window and tray"]
        ctl["nucleodrivectl"]
        subgraph daemon["nucleodrive-daemon, systemd user service"]
            rpc["RpcServer"]
            backup["SyncWorker<br/>one-way backup"]
            twoway["TwoWaySyncWorker<br/>two-way sync"]
        end
        cli["proton-drive CLI"]
        config[("config.json")]
        db[("state.db")]
    end

    app -- "JSON-RPC, daemon.sock" --> rpc
    ctl -- "JSON-RPC, daemon.sock" --> rpc
    rpc --> backup
    rpc --> twoway
    twoway -- "status" --> backup
    backup --> cli
    twoway --> cli
    app -- "browse, sign in" --> cli
    daemon --> config
    daemon --> db
    ctl -. "only if the daemon is stopped" .-> config
    ctl -. "only if the daemon is stopped" .-> db
```

The app runs the CLI itself for browsing, uploads, downloads and signing in; these don't pass through the daemon. The first-run
setup also writes `config.json` directly when the daemon is stopped.

### 4.2 Projects

| Project | Responsibility | Uses |
|---|---|---|
| `src/NucleoDrive.Cli` | `IDriveClient` and its implementation `ProtonDriveCli`, listing parser, error classification, path escaping, CLI installer | – |
| `src/NucleoDrive.Sync` | Settings, SQLite state, scanner, change watcher, backup engine, two-way sync (`TwoWay/`), desktop Trash, paths | Cli |
| `src/NucleoDrive.Ipc` | RPC contract, `DaemonClient`, reconnecting `DaemonMonitor` | – |
| `src/NucleoDrive.Daemon` | Host, single-instance lock, the two workers, RPC server, peer check | Sync, Ipc |
| `src/NucleoDrive.Ctl` | The `nucleodrivectl` command | Sync, Ipc |
| `src/NucleoDrive.App` | Avalonia app: `Views/`, `ViewModels/`, `Services/` (tray, setup, updates, autostart), `Styles/` | Cli, Sync, Ipc |

The Backup page exists in the app but is hidden (`MainWindowViewModel.ShowBackup`). Backups are managed with `nucleodrivectl`.

### 4.3 Two-way sync (`src/NucleoDrive.Sync/TwoWay`)

| Type | Role |
|---|---|
| `TwoWaySyncEngine` | Runs one pass for one folder: takes snapshots, plans, executes |
| `LocalSnapshot`, `RemoteSnapshot` | What exists on each side now. The remote crawl lists several folders in parallel |
| `SyncPlanner` | Pure function from baseline and both snapshots to an ordered `SyncPlan`. Its comment holds the full decision table |
| `SyncExecutor` | Carries out the plan in batches, checks each local file again before replacing it, updates the baseline |
| `Posix` | `statx` for inode, exact modification time and symlink detection |

## 5. Runtime view

### 5.1 A two-way sync pass

```mermaid
sequenceDiagram
    autonumber
    participant W as TwoWaySyncWorker
    participant E as TwoWaySyncEngine
    participant C as proton-drive CLI
    participant P as SyncPlanner
    participant X as SyncExecutor
    participant S as state.db
    W->>E: full or local pass for a folder
    E->>S: load baseline
    E->>C: list folders
    C-->>E: names, IDs, revisions
    Note over E: A failed listing ends the pass here
    E->>E: take local snapshot
    E->>P: baseline, local, remote
    P-->>E: ordered plan, deletions held if too many
    E->>X: execute plan
    X->>C: upload, download, move, trash
    X->>S: record each finished item
    X-->>W: counts and problems
    W->>W: publish status, schedule next check
```

| Pass | Trigger | What it checks on Drive |
|---|---|---|
| Full | Start, check interval, **Sync now**, resume, changed folder choice, confirmed deletions | The whole folder tree |
| Local | inotify event after a short quiet period | Only the folders that contain local changes. With more than `MaxLocalPassChecks` such folders it becomes a full pass |
| First sync | Empty or missing local folder and no baseline | One recursive download into staging, then a crawl to record the baseline |

Rules that protect data:

- **Conflicts:** same SHA-1 on both sides is only recorded. Otherwise the newer modification time wins. A losing local file goes
  to the desktop Trash, a losing Drive version stays in Drive's version history.
- **Moves:** the same Drive ID or the same inode at a new path becomes a move, not a deletion and a new transfer.
- **Deletion guard:** more deletions than `max_deletes_without_confirm` on one side are held until the user confirms. The rest of the
  plan still runs.
- **Missing folders:** a synced folder that is gone locally or on Drive is an error for that folder, never a mass deletion.
- **Downloads** go to `.nucleodrive-staging` in the sync folder and are then moved into place. If the local file changed meanwhile, it
  is left for the next pass.

### 5.2 One-way backup

`SyncWorker` runs a cycle on an interval, on watcher events and when a file that was still being written becomes old enough.
`SyncEngine` scans the folders, compares size and modification time with the `files` table, and uploads new or changed files in
batches per Drive folder. If a batch fails, it retries the files one by one. It never deletes on either side.

### 5.3 Status and control

`DaemonMonitor` in the app keeps a connection to the daemon and reconnects every few seconds. On connecting it asks for the
status once, then receives `StatusChanged` notifications. `SyncWorker` holds the combined status of both workers, so clients
get one `DaemonStatus`. Progress notifications are throttled. Pausing is stored in `state.db`, cancels a running pass and
applies to both workers.

### 5.4 Updating the AppImage

1. A minute after start and every 12 hours, `AppUpdater` asks GitHub for the latest release, unless switched off.
2. If the user agrees, it downloads the AppImage next to the current file and compares its SHA-256 with the release's `SHA256SUMS`.
3. It renames the new file over the old one, restarts the background service if that service runs this AppImage, and starts the
   new version, which waits for the old process to end.

The .deb and `install.sh` installations only get a link to the release.

## 6. Cross-cutting concepts

### Security

- **Process calls:** arguments are passed as a list, never through a shell. Bare names follow `--`, so a file called `--help`
  isn't read as an option (SEC-002).
- **Local writes:** `SyncExecutor` refuses paths that pass through a symlink below the sync folder (SEC-001).
- **Control socket:** mode 0600 in a 0700 folder. The daemon also checks the peer's user ID with `SO_PEERCRED` (SEC-005).
- **Files:** the settings and state folders are 0700, `config.json` and `state.db` are 0600 (SEC-004).
- **CLI installation:** only from Proton's download address, checked against the published SHA-512, and tested before it is put in place.
- **Service hardening:** the systemd units of the .deb and `install.sh` set hardening options. The AppImage's unit can't (SEC-007).

Details and evidence are in the [security review](security-review.md#findings).

### Errors and cancellation

- `ProtonDriveCli` turns a failed run into a `DriveException`, or an `AuthException` if the text looks like a sign-in problem.
  `AuthHeuristics` and `CliErrorText` keep the text matching in one file each.
- A problem with one file is collected and reported while the pass continues. Sign-in problems end the pass.
- Every CLI call can be cancelled: first SIGINT, then a kill after a grace period. Upload timeouts and those of downloads with a known size
  grow with the size. The first full download of a folder has no timeout.
- Errors during a pass show in the status and the worker waits for its next run. If the control socket can't be served, the daemon exits with
  an error so that systemd restarts it.
- Logs go to the systemd journal. They contain folder and file names.

### Concurrency

- An `flock` on `daemon.lock` allows one daemon per state folder. The app has its own socket, `app.sock`: a second start asks the
  running app to show its window.
- Both workers run independently. Settings validation refuses backup folders that overlap the sync folder.
- Listings and downloads run in parallel up to `parallel_listings`. Uploads run one folder at a time.

### Testing

Tests use xUnit v3, one project per source project except Ipc and Ctl. `tests/NucleoDrive.FakeCli` is an executable that stands in
for `proton-drive`, so the tests start real processes but never reach a Drive account. The planner is tested without I/O. The app
is tested headless, which also renders the screenshots. Run everything with `./test.sh`
([why not `dotnet test`](../nucleodrive-net/README.md#develop)).

## 7. Stored data

| Location | Contents |
|---|---|
| `~/.config/nucleodrive/config.json` | Settings, see the [app guide](../nucleodrive-net/README.md#using-it). Replaced atomically |
| `~/.config/nucleodrive/` | Also small files for the theme, the update check and the completed setup |
| `~/.local/state/nucleodrive/state.db` | SQLite in WAL mode, tables below |
| `~/.local/share/nucleodrive/cli/` | The CLI, if installed from the app |
| `$XDG_RUNTIME_DIR/nucleodrive/` | `daemon.sock` and `app.sock` |

| Table | Key | Purpose |
|---|---|---|
| `sync_base` | synced folder, path | The two-way baseline: Drive ID and revision, local size, modification time and inode at the last sync |
| `files` | local root, remote root, relative path | Size and modification time of each file last uploaded by a backup |
| `meta` | key | Pause, time of the last backup, marker for the import from the Python prototype |

Removing a folder from sync deletes its baseline and leaves the files on both sides. There is no schema version: tables are
created with `CREATE TABLE IF NOT EXISTS`. `NucleoDrivePaths.MigrateFromPdrive` moves the folders of the app's former name.

## 8. Delivery

```mermaid
flowchart LR
    change["Push to main or pull request"] --> ci["CI<br/>build, tests, shell syntax"]
    tag["Tag v*"] --> pack["Tests, package.sh,<br/>package checks"]
    pack --> attest["Build provenance"]
    attest --> release["GitHub Release<br/>.deb, AppImage, zsync, SHA256SUMS"]
```

| Installation | Program | Background service | Updates |
|---|---|---|---|
| .deb | `/opt/nucleodrive` | systemd user unit, enabled for all users | Link to the release |
| AppImage | The file itself | `packaging/appimage/AppRun` writes a user unit on first start | Replaces itself |
| `install.sh` | `~/.local/lib/nucleodrive` | User unit | Link to the release |

The AppImage doesn't set up its service if other users could replace the file (SEC-003). Steps for a release are in
[deployment.md](deployment.md#publish-a-release).

## 9. Risks and technical debt

| Risk or debt | Impact | Today | Next step |
|---|---|---|---|
| Dependence on undocumented CLI output | A new CLI version can break parsing or the detection of sign-in problems | Tolerant parser, text matching in one place, [CLI notes](cli-notes.md) | Check each new CLI version |
| Changes on Drive are found only by crawling | Delay of up to hours, long checks for large trees | Back-off, parallel listings, **Sync now** | None without an event feed in the CLI |
| The AppImage service has no systemd hardening | A bug in the daemon is less contained | Accepted, [SEC-007](security-review.md#residual-risks) | Use the .deb or `install.sh` |
| `SHA256SUMS` is not signed, and the self-updater was added after the security review | The checksum comes from the same release as the file | Build provenance can be verified by hand | [Sign the checksums](security-review.md#proposed-improvements) |
| Names that differ only in Unicode normalisation | Duplicates or repeated uploads | None | [Detect and keep online-only](security-review.md#proposed-improvements) |
| Linux-specific code in the shared projects | A port needs replacements for several services | None | [Roadmap](roadmap.md#windows-and-macos-clients) |

## 10. Where to find what

| Topic | Place |
|---|---|
| Sync decisions | `src/NucleoDrive.Sync/TwoWay/SyncPlanner.cs`, `tests/NucleoDrive.Sync.Tests/SyncPlannerTests.cs` |
| When Drive is checked | `src/NucleoDrive.Daemon/TwoWaySyncWorker.cs`, `NextCheckAfter` in `src/NucleoDrive.Sync/SyncConfig.cs` |
| CLI arguments and timeouts | `src/NucleoDrive.Cli/ProtonDriveCli.cs` |
| Settings and their validation | `src/NucleoDrive.Sync/SyncConfig.cs` |
| RPC methods and status types | `src/NucleoDrive.Ipc/Contract.cs` |
| App start and wiring | `src/NucleoDrive.App/App.axaml.cs` |
| AppImage update | `src/NucleoDrive.App/Services/AppUpdate.cs` |
| Packages and systemd units | `package.sh`, `install.sh`, `packaging/appimage/AppRun` |
| CI and release | [`.github/workflows/`](../.github/workflows) |
