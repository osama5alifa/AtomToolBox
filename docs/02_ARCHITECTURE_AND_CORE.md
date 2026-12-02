# AtomToolBox: architecture and core

Applies to version `0.2.7`.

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
| Self-test | `src/AtomToolbox/SelfTest.cs` | Headless engine check (`--self-test`) | Infrastructure |
| Installer | `installer/AtomToolboxSetup.cs` | Standalone setup and uninstaller (.NET Framework 4.x, WinForms, AnyCPU). `InstallEngine` does the work (extract, verify, shortcuts via `IShellLinkW`, Apps & Features entry, rollback); `SetupLog` writes `AtomToolBox-Setup.log` | None |
| Catalog builder | `tools/Atom.CatalogBuilder/` | Turns the 0.2.0 JSON + `.bat` files into `tweaks.json` | None |
| Licence issuer | `tools/Atom.LicenseIssuer/` | Makes RSA key pairs and licence tokens | None |
| Resource tool | `tools/Atom.ResourceTransfer/` | Copies icon and version resources into an exe | None |

## 2. Startup sequence

1. `Program.Main`: exits on non-Windows; runs `SelfTest.RunAsync` if `--self-test` is passed.
2. `Program.Main`: if not elevated and `ATOM_NO_ELEVATION` is not `1`, relaunches with `runas` and exits.
3. `Program.Main`: takes mutex `Local\AtomToolBox.SingleInstance`. A second instance sets event `Local\AtomToolBox.Activate` and exits.
4. `AtomApplication.Configure`: builds `EnvironmentService`, `RegistryStore`, `ServiceHost`, loads the catalog (`CatalogResources.Tweaks`) and the stores.
5. `ThemeManager.Initialize` loads the saved theme plus `Styles.xaml` and `Templates.xaml`. `SmoothScroll.Enable` registers the wheel handler.
6. Builds the remaining services, `PageFactory` and `ShellViewModel`, then shows `MainWindow`.
7. `StartActivationListener` starts a background thread that waits on the activation event.
8. `MainWindow.OnLoaded` → `ShellViewModel.InitializeAsync`: opens `dashboard` (or `ATOM_START_PAGE`), reads the header facts, runs `IntegrityService.VerifyAsync`.
9. A 30-second `DispatcherTimer` refreshes the header (CPU, GPU, OS, uptime).

## 3. Data, configs and assets

| Item | Path | Format | Validated by |
|---|---|---|---|
| Tweak catalog | `Atom.Toolbox.Infrastructure/Catalog/tweaks.json` (embedded) | JSON, pages → tweaks → `apply`/`revert` actions | SHA-256 against `catalog.sha256`; `TweakCatalog.Validate` (known kinds, page id and title) |
| Catalog hash | `Catalog/catalog.sha256` (embedded) | Hex text | `IntegrityService` |
| Apps | `Catalog/apps.json` (embedded) | JSON list | URL scheme check at download |
| Debloat groups | `Catalog/debloat.json` (embedded) | JSON list | Package-name regex at removal |
| Power plans | `Catalog/powerplans.json` + 20 `Catalog/*.pow` (embedded) | JSON + binary | Plan dropped if its `.pow` is missing |
| Shortcuts | `Catalog/shortcuts.json` (embedded) | JSON | None |
| Licence public key | `Catalog/license-public.pem` (embedded) | PEM | `RSA.ImportFromPem` |
| Helper scripts | `Atom.Toolbox.Infrastructure/Assets/Scripts/**/*.ps1` (embedded as `scripts/...`) | PowerShell | Extracted on first batch use, stamped with the assembly version |
| UI assets | `src/AtomToolbox/Assets/` | PNG, ICO | WPF resources |
| Themes | `src/AtomToolbox/Ui/Design/Theme.{Dark,Oled,Light}.xaml`, `Styles.xaml`, `Templates.xaml` | XAML | WPF load |

Catalog JSON keys map to `TweakDefinition` by name (case-insensitive). The key `check` maps to
`TweakDefinition.Check`; all 234 tweaks have one. (0.2.6 named the property `LegacyCheck`, so no
check command was loaded.)

## 4. Execution pipeline

`TweakService.ToggleAsync` → `TweakExecutor.ApplyAsync`. The action list runs on a pool thread,
so no action blocks the window. Actions run in order. An error is collected and the next action
still runs. The toggle succeeds only if every action succeeded.

| Step type | What it does | Severity | Timeout | Cleanup |
|---|---|---|---|---|
| `registry` | Writes a value (`dword`, `qword`, `binary`, `expand`, `multistring`, `string`) in the 64-bit view | Error stops nothing; reported | None (in-process) | None |
| `registry-delete` | Deletes a value, or a key tree when no name is given | As above | None | None |
| `service` | Sets start mode (`disabled`, `manual`, `automatic`, `delayed`) or stops/starts via `advapi32` (`StartService`, `ControlService`). `automatic` keeps the existing delayed-start flag, so a revert restores services that are "Automatic (Delayed)" by default, such as `WSearch`. | As above. A start that does not reach RUNNING, or stops again, is an error; a slow stop is not | 20 s state wait | None |
| `powercfg` | Runs `powercfg.exe` with the listed arguments | As above | 45 s | Process tree killed on timeout |
| `power-scheme` | Duplicates a template scheme once, caches its GUID, activates it | As above | 20–30 s per `powercfg` call | None |
| `process` | Runs an executable with arguments | As above | 90 s | Process tree killed |
| `powershell` | `powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -Command` | As above | 180 s | Process tree killed |
| `batch` | Writes `%TEMP%\atom_<guid>.bat`, runs it with `cmd.exe` in the engine folder | As above | 180 s | `.bat` deleted |
| `accent` | Writes DWM and Explorer accent values, broadcasts `ImmersiveColorSet`, restarts Explorer | As above | 2 s broadcast | None |
| `shell` | ShellExecute of an executable | As above | None | None |

State verification (`TweakExecutor.VerifyAsync`): a tweak whose apply list has only `registry`
and `registry-delete` actions (170 tweaks) is checked by reading every value back; DWORD and QWORD
values are compared as unsigned numbers. The other 64 tweaks run their `check` command
(PowerShell, read-only, exit code 0 = ON, 30 s limit). `VerifyPageAsync` runs native checks 16 at
a time and command checks 4 at a time. All 234 commands take about 22 s on the build PC.

The catalog check commands are looser than the read-back for 3 registry tweaks (`desk_userfiles`,
`start_recent`, `disable_activity_history`); the app uses the read-back for those.

## 5. Changes to the system

| Area | What changes | Where in the code |
|---|---|---|
| Registry (HKCU, HKLM, HKCR, HKU, HKCC) | Tweak values and deletes | `Registry/RegistryStore.cs`, `Tweaks/TweakExecutor.cs` |
| Services | Start mode, stop, start | `Registry/ServiceHost.cs` |
| Power schemes | Activate, import `.pow`, duplicate, rename | `Power/PowerPlanService.cs` |
| AppX packages | Remove installed and provisioned packages for all users | `Apps/DebloatService.cs`, `Apps/InstalledAppService.cs` |
| Startup | `Explorer\StartupApproved\Run` / `Run32` values; startup-folder files renamed to `.disabled` | `Startup/StartupService.cs` |
| Context menu | HKCU `Software\Classes\...\shell\<verb>` keys; HKLM `Shell Extensions\Blocked` values. Verbs that need PowerShell get the clicked path through the `ATOM_PATH` variable, set by `cmd /s /c` inside double quotes, never pasted into PowerShell code. Take Ownership has a file form (`takeown /f`) and a folder form (`takeown /f /r /d y`, `icacls /t`). | `ContextMenu/ContextMenuService.cs` (`ContextMenuCommands`) |
| IFEO | `Image File Execution Options\<exe>\Debugger` = `where.exe` | `Maintenance/MonitorService.cs` |
| Files deleted by Cleaner | User and Windows `Temp`, `Prefetch`, `Recent`, Recycle Bin, 5 event logs, DNS cache, `SoftwareDistribution\Download`, `thumbcache_*`, `Minidump`, `CrashDumps` | `Maintenance/CleanerService.cs` |
| Restore points | `SRSetRestorePointW`; `SystemRestorePointCreationFrequency` set to 0 during the call, then restored | `Maintenance/BackupService.cs` |
| Repairs | Services, policies, caches, AppX re-registration, `netsh` resets (including `netsh advfirewall reset`), display modes. The Bluetooth repair sets Bluetooth-related services to Manual or Automatic but never touches `SENS`, `EventSystem` or `RpcSs` | `Fixes/SystemFixService.cs` |
| App installs | Runs vendor MSI/EXE installers elevated after a signature check; portable apps copied to `%LOCALAPPDATA%\AtomToolBox\Programs\` | `Apps/AppInstallerService.cs`, `Security/Authenticode.cs` |
| Installed apps | `%ProgramFiles%\AtomToolBox`, shortcuts, uninstall key | `installer/AtomToolboxSetup.cs` |

## 6. Removal logic and allowlists

- **Debloat:** only the 37 groups in `debloat.json`. Package names must match `^[A-Za-z0-9._-]+$`. At most 100 groups per run. Packages marked `NonRemovable` are counted as protected and not selectable. After removal the app rescans and reports any package still present.
- **Installed Apps:** desktop apps use their own `UninstallString`; MSI product codes run `msiexec /x <code> /norestart`. Store apps use `Remove-AppxPackage -AllUsers` for the exact `PackageFullName`. Each uninstall asks for confirmation.
- **Tweaks that remove software:** `remove_teams`, `remove_phone_link`, `remove_dev_home`, `remove_edge` (PowerShell) and `remove_onedrive` (batch). They have no revert actions.
- **Always kept:** built-in power plans (Balanced, High Performance, Power Saver, Ultimate Performance); protected processes (§9).

## 7. Safety gates and verification

| Gate | When | On failure |
|---|---|---|
| Elevation check | Start | Relaunch with `runas`; message box if cancelled |
| Single-instance mutex | Start | Second instance activates the first and exits |
| Catalog validation | First catalog access | `CatalogIntegrityException`; app shows "could not start" |
| Catalog SHA-256 and debugger check | After first page load | Header shows `INTEGRITY_WARN`; app keeps running |
| Elevation per action | Before running tweak actions | Toggle fails with "Administrator rights are required" |
| Registry read-back | CHECK STATE and audit | Tweak shown as OFF |
| Confirmation dialogs | Debloat, uninstall, registry restore, revert all, 17 repairs | Nothing runs |
| Input validation | Power-plan GUIDs, executable names, backup file names, download URLs, package names | Operation refused |
| Post-change read-back | Context menu, startup, power plan activate/rename | Reported as failed or unverified |
| Context-menu command migration | App start (background) and each Context Menu page load | A verb still holding an exact 0.2.6 command is rewritten to the safe form; hand-edited commands are left alone. Errors go to `app.log` |
| Installer signature (`WinVerifyTrust`, no UI, no online revocation) | Before an MSI or EXE from App Installer runs | Unsigned or invalid: warning with signer and URL, default No; on No the install stops |
| Repair result check | End of each script repair | "Not fixed: … is Stopped/disabled" when the main service is not running (5 s wait) or disabled; missing services are skipped |
| Startup with unusable data folder | Creating `%LOCALAPPDATA%\AtomToolBox` or reading `license.token` fails | App starts; state is not saved |

History revert (`HistoryService`): tweak entries use the catalog, startup entries re-enable or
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

The log has no size limit or rotation in 0.2.7. If the log folder cannot be created, nothing is logged.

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
