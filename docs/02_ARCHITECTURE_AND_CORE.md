# AtomToolBox: architecture and core

Applies to version `0.2.8`.

## 1. Module layout

All modules compile into one assembly, `AtomToolbox.exe` (`src/AtomToolbox/AtomToolbox.csproj`).
The folders keep the layer boundaries.

| Module | Path | Job | Depends on |
|---|---|---|---|
| Domain | `src/AtomToolbox/Atom.Toolbox.Domain/` | Catalog entities (`TweakDefinition`, `TweakAction`), power, maintenance and history records, `OperationResult` | Nothing |
| Application | `src/AtomToolbox/Atom.Toolbox.Application/` | Interfaces (`Abstractions/`), `TweakService` (execute → save state → history), `HistoryService` (revert) | Domain |
| Infrastructure | `src/AtomToolbox/Atom.Toolbox.Infrastructure/` | Registry, services, `powercfg`, AppX, cleaner, startup, backups, catalog loading, licence, integrity | Domain, Application |
| UI | `src/AtomToolbox/Ui/` | WPF shell, page view models, views, themes, scrolling, transitions | All of the above |
| Composition root | `src/AtomToolbox/Program.cs` | Elevation, single instance, builds every service by hand | All of the above |
| Self-test | `src/AtomToolbox/SelfTest*.cs` | Headless engine check (`--self-test`). `SelfTestFakeWindows.cs` is a registry, services, power and process runner in memory | Infrastructure |
| Installer | `installer/AtomToolboxSetup.cs` | Standalone setup and uninstaller (.NET Framework 4.x, WinForms, AnyCPU). `InstallEngine` does the work (extract, verify, replace file by file, shortcuts via `IShellLinkW`, Apps & Features entry, rollback); `SetupLog` writes `AtomToolBox-Setup.log`. Tests: `installer/AtomToolboxSetupTest.cs` | None |
| Catalog builder | `tools/Atom.CatalogBuilder/` | Turns the 0.2.0 JSON + `.bat` files into `tweaks.json` | None |
| Licence issuer | `tools/Atom.LicenseIssuer/` | Makes RSA key pairs and licence tokens | None |
| Resource tool | `tools/Atom.ResourceTransfer/` | Copies icon and version resources into an exe | None |

## 2. Startup sequence

1. `Program.Main`: exits on non-Windows; runs `SelfTest.RunAsync` if `--self-test` is passed.
2. `Program.Main`: if not elevated and `ATOM_NO_ELEVATION` is not `1`, relaunches with `runas` and exits.
3. `Program.Main`: takes mutex `Local\AtomToolBox.SingleInstance`. A second instance sets event `Local\AtomToolBox.Activate`, waits up to 2 seconds in case the first one is closing, and exits. `Warmup` then reads the catalog and prepares WPF text and graphics on two other threads.
4. `AtomApplication.Configure`: builds `EnvironmentService`, `RegistryStore`, `ServiceHost`, loads the catalog (`CatalogResources.Tweaks`) and the stores.
5. `ThemeManager.Initialize` loads the saved theme plus `Styles.xaml` and `Templates.xaml`. `SmoothScroll.Enable` registers a window-level `PreviewMouseWheel` handler that sends the wheel to the innermost scroll area under the mouse that can still move, then the page.
6. Builds the remaining services, `PageFactory` and `ShellViewModel`, then shows `MainWindow`, never larger than the screen's work area.
7. `StartActivationListener` starts a background thread that waits on the activation event.
8. `MainWindow.OnLoaded` → `ShellViewModel.InitializeAsync`: opens `dashboard` (or `ATOM_START_PAGE`), reads the header facts, runs `IntegrityService.VerifyAsync`, then builds the search index (`SearchIndex`) when the window is idle. A background task marks tweaks that stopped half-way (crash) as ON, so they can be switched off.
9. A 30-second `DispatcherTimer` refreshes the header (CPU, GPU, OS, uptime).

### 2.1 Pages and lists

- `ShellViewModel` keeps one view model per page and `PageDeck` keeps its view. Leaving a page hides it; the next visit calls `Activate` and `LoadAsync`, which change only what is different. A load that still runs is shared.
- `RowPanel` draws the rows of a list that fit on the screen first (35 ms at most) and the rest in steps of 15 ms while the window is idle.
- `AppChanges` counts installs and removals, so a list read before a change is read again.
- `Motion.Allowed` is false without hardware graphics, over remote desktop, or with Windows animations off. Page transitions and smooth scrolling are then skipped.

### 2.2 Closing and errors

- `RunningChanges` knows every running change. `MainWindow.OnClosing` waits for it; `ProcessRunner.StopAll` ends only programs this app started, never an installer or uninstaller of another program.
- `OnSessionEnding` saves and asks Windows to wait only while a change runs.
- `TweakStateStore` and `JsonFile` retry a locked file, repeat a failed save later and log it.
- `ErrorGate` shows one error box, logs up to 20 errors per 10 seconds and closes the app at 100 per 10 seconds.

## 3. Data, configs and assets

| Item | Path | Format | Validated by |
|---|---|---|---|
| Tweak catalog | `Atom.Toolbox.Infrastructure/Catalog/tweaks.json` (embedded) | JSON, pages → tweaks → `apply`/`revert` actions | SHA-256 against `catalog.sha256`; `TweakCatalog.Validate` (known kinds, page id and title) |
| Catalog hash | `Catalog/catalog.sha256` (embedded) | Hex text | `IntegrityService` |
| Apps | `Catalog/apps.json` (embedded) | JSON list with `publishers` (names from the signed files; empty = unknown, the app asks). Type `bundled`: no URL, the file is embedded from `Assets/` | HTTPS and file type at download, signer before the start |
| Debloat groups | `Catalog/debloat.json` (embedded) | JSON list | Package-name regex at removal |
| Power plans | `Catalog/powerplans.json` + 20 `Catalog/*.pow` (embedded) | JSON + binary | Plan dropped if its `.pow` is missing |
| Shortcuts | `Catalog/shortcuts.json` (embedded) | JSON | None |
| Licence public key | `Catalog/license-public.pem` (embedded) | PEM | `RSA.ImportFromPem` |
| UI assets | `src/AtomToolbox/Assets/` | PNG, ICO | WPF resources |
| Themes | `src/AtomToolbox/Ui/Design/Theme.{Dark,Oled,Light}.xaml`, `Styles.xaml`, `Templates.xaml` | XAML | WPF load |

Catalog JSON keys map to `TweakDefinition` by name (case-insensitive). The key `check` maps to
`TweakDefinition.Check`; 176 tweaks have one, and only 9 of them need it (§4). `warning` is the
question shown before the tweak runs; `undoNote` says what undo cannot bring back.

## 4. Execution pipeline

`TweakService.ToggleAsync` → `TweakExecutor.ApplyAsync`. The action list runs on a pool thread,
so no action blocks the window. Actions run in order. The first error stops the list, and what
already ran is taken back (§4.1). The toggle succeeds only if every action succeeded.

| Step type | What it does | Severity | Timeout | Cleanup |
|---|---|---|---|---|
| `registry` | Writes a value (`dword`, `qword`, `binary`, `expand`, `multistring`, `string`) in the 64-bit view | Error stops the tweak and takes it back | None (in-process) | None |
| `registry-delete` | Deletes a value, or a key tree when no name is given | As above | None | None |
| `service` | Sets start mode (`disabled`, `manual`, `automatic`, `delayed`) or stops/starts via `advapi32` (`StartService`, `ControlService`). `automatic` keeps the existing delayed-start flag, so a revert restores services that are "Automatic (Delayed)" by default, such as `WSearch`. | As above. A start that does not reach RUNNING, or stops again, is an error; a slow stop is not | 20 s state wait | None |
| `powercfg` | Runs `powercfg.exe` with the listed arguments | As above | 45 s | Process tree killed on timeout |
| `power-scheme` | Duplicates a template scheme once, caches its GUID, activates it | As above | 20–30 s per `powercfg` call | None |
| `process` | Runs an executable with arguments | As above | 90 s | Process tree killed |
| `powershell` | `powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -Command` | As above | 180 s | Process tree killed |
| `accent` | Writes DWM and Explorer accent values, broadcasts `ImmersiveColorSet`, restarts Explorer | As above | 2 s broadcast | None |
| `restart-explorer` | Restarts Explorer; changes no setting | As above | None | None |

Every program is started by `ProcessRunner` with its full path below `%WINDIR%` or
`%ProgramFiles%` and a clean environment (`CleanStart`): no variables of the user, a fixed
`PATH` and `PSModulePath`, and a temp folder only administrators can write to. After a timeout the
process tree is stopped, and the app waits at most 3 s for output that another process holds open.

State verification (`TweakExecutor.VerifyAsync`):

| Tweaks | How the state is read |
|---|---|
| 171 with only `registry` and `registry-delete` actions | Every value is read back; DWORD and QWORD values are compared as unsigned numbers |
| 54 with services, `powercfg`, `bcdedit`, `netsh` or per-device values | `SystemState` reads the same settings undo uses |
| 9 with scripts | The `check` command (PowerShell, read-only, exit code 0 = ON). `VerifyManyAsync` runs a page's commands in one process; a check without an answer runs on its own, 30 s limit |

### 4.1 Undo

| Part | What it does |
|---|---|
| `TweakTargets` | Derives from the catalog entry which settings a tweak touches: registry value, service, power value, active plan, boot value, network setting, DNS per adapter |
| `SystemState` | Reads and restores one setting, including "did not exist", the value type, the service start mode, delayed flag and running state |
| `UndoLedger` | `undo.json` in the protected folder. Per setting a list of {tweak, before, after}. Written and flushed before the first change; the last good copy is `undo.json.bak` |

- Applying twice keeps the first saved state.
- A failed step is taken back at once. If that also fails, the tweak shows ON and can be switched off. The same happens after a crash.
- Two tweaks that share a setting can be switched off in either order; the setting returns to the first state when the last one goes off.
- A value that something else changed after the tweak stays, and the log says so. A setting whose power plan or service was removed is skipped.
- If everything was already set before the tweak, the first OFF changes nothing and says so; the next OFF uses the general undo.
- Without a record (changed by 0.2.7 or older, by Windows or by another tool) the app asks, then runs the catalog's `revert` list and says so in the log. Settings that other active tweaks use are left alone. Policy values are removed, not set to another value.
- The record is only read for settings of the same catalog entry, so a changed file cannot reach another key, service or command. HKCU settings carry the account they belong to.

### 4.2 Protected folder and user rights

`%ProgramData%\AtomToolBox.Protected` holds `undo.json`, `blocked.json`, `backups\` and `temp\`.
`AdminFolder` creates it with access for administrators and SYSTEM only (the signed-in user can
read). A folder that already exists with another owner or other rights is moved aside and not used.

`UserRights` runs work with the rights Explorer has: cleaning the user's folders, deleting caches in
a repair, copying portable apps, the audit report, and uninstallers from HKCU or the user's profile.
Files in the user's profile that the app itself writes are refused when a link is in the path (`Links`).

## 5. Changes to the system

| Area | What changes | Where in the code |
|---|---|---|
| Registry (HKCU, HKLM, HKCR, HKU, HKCC) | Tweak values and deletes | `Registry/RegistryStore.cs`, `Tweaks/TweakExecutor.cs` |
| Services | Start mode, stop, start | `Registry/ServiceHost.cs` |
| Power schemes | List (power API, powercfg fallback), activate, import `.pow`, duplicate, rename, delete | `Power/PowerPlanService.cs`, `Power/NativePowerSchemes.cs` |
| AppX packages | Remove installed and provisioned packages for all users; temporary end-of-life marker for components Windows marks as not removable; `Deprovisioned` marker | `Apps/DebloatService.cs`, `Apps/InstalledAppService.cs` |
| Startup | `Explorer\StartupApproved\Run` / `Run32` values; startup-folder files renamed to `.disabled` | `Startup/StartupService.cs` |
| Context menu | HKCU `Software\Classes\...\shell\<verb>` keys; HKLM `Shell Extensions\Blocked` values. Verbs that need PowerShell get the clicked path through the `ATOM_PATH` variable, set by `cmd /s /c` inside double quotes, never pasted into PowerShell code. Take Ownership has a file form (`takeown /f`) and a folder form (`takeown /f /r /d y`, `icacls /t`). | `ContextMenu/ContextMenuService.cs` (`ContextMenuCommands`) |
| IFEO | `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\<exe>\Debugger` = `where.exe` | `Maintenance/MonitorService.cs` |
| Files deleted by Cleaner | User and Windows `Temp`, `Prefetch`, `Recent`, Recycle Bin, 5 event logs, DNS cache, `SoftwareDistribution\Download`, `thumbcache_*`, `Minidump`, `CrashDumps` | `Maintenance/CleanerService.cs` |
| Restore points | `SRSetRestorePointW`; `SystemRestorePointCreationFrequency` set to 0 during the call, then restored | `Maintenance/BackupService.cs` |
| Repairs | Services, policies, caches, AppX re-registration, `netsh` resets (including `netsh advfirewall reset`), display modes. Caches in the user's profile are deleted with the user's rights. The Bluetooth repair sets Bluetooth-related services to Manual or Automatic but never touches `SENS`, `EventSystem` or `RpcSs` | `Fixes/SystemFixService.cs` |
| App installs | Runs vendor MSI/EXE installers elevated after a file type, signature and publisher check; portable apps copied to `%LOCALAPPDATA%\AtomToolBox\Programs\`. The embedded Atom StartMenu setup runs with the user's rights, because it starts the menu at the end and the menu starts other programs | `Apps/AppInstallerService.cs`, `Security/Authenticode.cs` |
| Installed apps | `%ProgramFiles%\AtomToolBox`, shortcuts, uninstall key | `installer/AtomToolboxSetup.cs` |

## 6. Removal logic and allowlists

- **Debloat:** only the 37 groups in `debloat.json`. Package names must match `^[A-Za-z0-9._-]+$`. At most 100 groups per run. Packages marked `NonRemovable` are counted as protected and not selectable. After removal the app rescans and reports any package still present.
- **Installed Apps:** desktop apps use their own `UninstallString`, split into program and arguments without `cmd`; MSI product codes run `msiexec /x <code> /norestart`. Entries from HKCU or with a program in the user's profile run without administrator rights. The app then checks that the entry is gone. Store apps use `Remove-AppxPackage -AllUsers` for the exact `PackageFullName`. Each uninstall asks for confirmation.
- **Tweaks that remove software:** `remove_teams`, `remove_phone_link`, `remove_dev_home`, `remove_edge`, `remove_onedrive` and `disable_windows_ai` (PowerShell). They fail when nothing was found or the app is still there. The removal cannot be undone.
- **Always kept:** built-in power plans (Balanced, High Performance, Power Saver, Ultimate Performance); protected processes (§9).

## 7. Safety gates and verification

| Gate | When | On failure |
|---|---|---|
| Elevation check | Start | Relaunch with `runas`; message box if cancelled |
| Single-instance mutex | Start | Second instance activates the first and exits; it starts normally when the first one ends within 2 s |
| Catalog validation | First catalog access | `CatalogIntegrityException`; app shows "could not start" |
| Catalog SHA-256 and debugger check | After first page load | Header shows `INTEGRITY_WARN`; app keeps running |
| Elevation per action | Before running tweak actions | Toggle fails with "Administrator rights are required" |
| Registry read-back | CHECK STATE and audit | Tweak shown as OFF |
| Confirmation dialogs | Debloat, uninstall, registry restore, revert all, 18 repairs, 23 tweak rows with a `warning`, undo without a saved state | Nothing runs |
| Input validation | Power-plan GUIDs, executable names, backup file names, download URLs, package names | Operation refused |
| Post-change read-back | Context menu, startup, power plan activate/rename | Reported as failed or unverified |
| Context-menu command migration | App start (background) and each Context Menu page load | A verb still holding an exact 0.2.6 command is rewritten to the safe form; hand-edited commands are left alone. Errors go to `app.log` |
| Installer signature (`WinVerifyTrust`, no UI, no online revocation) | Before an MSI or EXE from App Installer runs | Unsigned, invalid, or another or unknown publisher: warning with signer and URL, default No; on No the install stops |
| Repair result check | End of each script repair | "Not fixed: … is Stopped/disabled" when the main service is not running (5 s wait) or disabled; missing services are skipped |
| Registry backup import | Before a `.reg` file is imported | Refused when it has a key outside the 6 exported branches, a damaged line, or is a link |
| Startup with unusable data folder | Creating `%LOCALAPPDATA%\AtomToolBox` or reading `license.token` fails | App starts; state is not saved |

History revert (`HistoryService`): tweak entries use the undo of §4.1, startup entries re-enable or
disable the item by id, context-menu entries call `IContextMenuService.SetAsync`. A successful
revert removes the entry. Entries never carry a command; any other entry fails with "no revert
data". The list is locked, so tweaks toggled from pool threads cannot corrupt it.

## 8. Logging

| Log | Path | Never logged |
|---|---|---|
| App log (errors, command failures, theme and window events) | `%LOCALAPPDATA%\AtomToolBox\logs\app.log` (or `%ATOM_DATA_ROOT%\AtomToolBox\logs\`) | Licence token contents |
| Page console | In memory, last 400 lines per page | — |
| Self-test report | `%TEMP%\atom-selftest.txt` | — |
| Audit report | `%USERPROFILE%\Downloads\AtomToolBox-Audit-*.txt` | — |

At 1 MB `app.log` is renamed to `app.old.log` (replacing the last one) and a new file starts. Information lines are written by a background thread, errors at once. If the log folder cannot be created, nothing is logged.

## 9. Protected resources

- Processes that cannot be killed or blocked: `system`, `idle`, `registry`, `memory compression`, `secure system`, `smss`, `csrss`, `wininit`, `winlogon`, `services`, `lsass`, `fontdrvhost`, `dwm`, `svchost`, `audiodg`, `wudfhost`.
- Power plans that cannot be deleted: GUIDs `381b4222-…` (Balanced), `8c5e7fda-…` (High Performance), `a1841308-…` (Power Saver), `e9a42b02-…` (Ultimate Performance).
- AppX packages flagged `NonRemovable` by Windows.
- Process ids 0–4.

## 10. External services and secrets

| Service | Used for | Setting name | Where it is stored |
|---|---|---|---|
| App vendor download URLs | App Installer downloads | `url` per entry | `Catalog/apps.json` |
| atom-os.com | "Get Atom Optimizer" link | `optimizerUrl` constant | `Ui/ShellViewModel.cs` |
| YouTube, Discord, X | Links on the Settings page | Link URLs | `Ui/ViewModels/Pages/SettingsViewModel.cs` |
| Licence signing key | Issuing PRO tokens | Private key PEM | Owner's `tools/keys/` folder, git-ignored. Never committed. |
| Licence token | PRO flag | `license.token` | `%APPDATA%\AtomToolBox\` on the user's PC |
