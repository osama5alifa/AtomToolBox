# AtomToolBox: product

Applies to version `0.2.8`.

## 1. Problem and concept

Windows spreads its performance, privacy and repair settings over Settings, Group Policy, the
registry, services and command-line tools. Users who tune a PC end up running loose scripts
with no record of what changed.

AtomToolBox puts these changes in one window. Each tweak is a typed list of actions in an
embedded catalog. Before the first change the app saves the exact earlier state of everything the
tweak touches; switching the tweak off puts that state back.

## 2. Deliverables and output locations

| Deliverable | Location |
|---|---|
| Installer | `publish/AtomToolbox-Setup.exe` (build output), published on GitHub Releases |
| Installed app | `%ProgramFiles%\AtomToolBox\AtomToolbox.exe`, `Uninstall.exe` |
| Shortcuts | Public desktop `AtomToolBox.lnk`, Start Menu `Programs\AtomToolBox\` |
| Apps & Features entry | `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AtomToolBox` |
| Per-user data | `%LOCALAPPDATA%\AtomToolBox\` and `%APPDATA%\AtomToolBox\` (see §7) |
| Audit report | `%USERPROFILE%\Downloads\AtomToolBox-Audit-<yyyyMMdd-HHmmss>.txt` |
| Portable app downloads | `%LOCALAPPDATA%\AtomToolBox\Programs\<app id>\` |

## 3. Locked rules

| ID | Rule | Enforced by |
|---|---|---|
| L1 | The app runs elevated. A non-elevated start relaunches with `runas` and exits. | `src/AtomToolbox/app.manifest`, `Program.cs` `RelaunchElevated` |
| L2 | Only one instance runs. A second launch brings the first window to front. | `Program.cs` mutex `Local\AtomToolBox.SingleInstance` |
| L3 | The tweak catalog must hash to `catalog.sha256` and contain only known action kinds. | `IntegrityService`, `TweakCatalog.Validate` |
| L4 | A failed tweak keeps its previous toggle state. | `ToggleRowViewModel.ToggleAsync` |
| L5 | Startup Manager never deletes a Run value or a shortcut. | `StartupService` |
| L6 | Debloat only removes package names from the latest scan (the `debloat.json` groups plus every other installed app package) that match `^[A-Za-z0-9._-]+$`. Shell, Start, Settings, sign-in, Search, framework and runtime packages are never listed or removed. | `DebloatService.RemoveAsync`, `DebloatService.IsNeverRemove` |
| L7 | Built-in Windows power plans and the active plan cannot be deleted. | `PowerPlanService.DeleteAsync` |
| L8 | Protected system processes cannot be killed or blocked. Programs needed for sign-in, the desktop, UAC, security or this app can be killed but not blocked. | `MonitorService.Protected`, `MonitorService.NeverBlock` |
| L9 | Downloads use HTTPS URLs from `apps.json` only. A web page, or a file of another type, is refused: "the link is out of date". | `AppInstallerService.DownloadAsync`, `HasExpectedType` |
| L10 | An MSI or EXE installer runs only with a valid Authenticode signature of the publisher listed in `apps.json`, or after the user confirms a warning (default No). | `Authenticode.Verify`, `AppInstallerService.InstallAsync` |
| L11 | A clicked file or folder path never becomes part of PowerShell code in a context-menu command. | `ContextMenuCommands.PowerShellWithPath` |
| L12 | History never runs a command stored in `history.json`. | `HistoryService.RevertAsync` |
| L13 | Cleaner never enters a linked folder (junction or symbolic link) and refuses a drive root, the user profile and the Windows folder. | `CleanerService.DeleteContents` |
| L14 | A downloaded installer is locked against changes from its signature check until it finishes, in a folder only administrators can write to. | `AppInstallerService.HoldUnchanged`, `AdminFolder` |
| L15 | Undo only writes settings that belong to the catalog entry of that tweak, whatever the saved record says. | `TweakExecutor.UndoAsync` |
| L16 | Tweaks that lower the protection of Windows, or cannot be undone, ask first (default No), also when opened through search. | `tweaks.json` `warning`, `TweakPageViewModel.ToggleAsync` |
| L17 | Programs the app starts get a clean environment and are started by full path. Commands a normal program could have changed run without administrator rights. | `CleanStart`, `UserRights` |
| L18 | The bundled Atom StartMenu setup runs with the rights of the desktop user, never as administrator. When the desktop belongs to another account, nothing is installed. | `AppInstallerService.RunInteractiveInstallerAsync`, `UserRights.Start` |

## 4. Profiles, modes and tiers

| Name | For | Difference |
|---|---|---|
| Community (default) | Everyone | All 8 tweak pages and all tools. |
| PRO | Licence holders | Unlocks nothing in 0.2.8. The four Advanced pages are placeholders. See §8. |
| Test mode | Developers | `ATOM_NO_ELEVATION=1` skips elevation; build with `-p:AtomNoElevation=true` to drop the admin manifest. |
| Portable data | Testing | `ATOM_DATA_ROOT` (for example `D:\AtomData`) moves all per-user files under one folder. |

## 5. Options and their effects

| Option | Values | Default | Exact effect | Can be undone |
|---|---|---|---|---|
| Tweak toggle | On / Off | Saved state, else Off | On saves the earlier state, then runs the `apply` actions. Off puts the saved state back. Without a saved state (changed by 0.2.7 or older, by Windows or by another tool) Off asks first and then runs the general `revert` actions. List: `reference/TWEAK_CATALOG.md` | Yes, except removed apps, BitLocker and the Recall feature; switching one of those off says what to do. See `02_ARCHITECTURE_AND_CORE.md` §4.1 |
| CHECK STATE | Button | — | Re-reads the live state of every tweak on the page: 171 by registry read-back, 54 by reading the service, power, boot or network setting, 9 by their PowerShell check | Not applicable: read-only |
| Theme | Dark, OLED, Light | Dark | Swaps the theme dictionary; saved in `settings.json` | Yes |
| Smooth scrolling | On / Off | On | Eased wheel scrolling. It is skipped, whatever the setting, on a PC without hardware graphics, over remote desktop, or with "Show animations in Windows" off. On or off, the wheel scrolls the innermost area under the mouse that can still move, then the page (text boxes and short lists never block it) | Yes |
| Clear saved toggle state | Button | — | Marks every saved toggle OFF inside the app. It does **not** change or revert anything in Windows. | No |
| Registry audit export | Button | — | Verifies all 234 tweaks and writes a text report to Downloads | Not applicable: read-only |
| Context-menu entry | On / Off | Live registry state | Adds or removes a shell verb, or a CLSID in `Shell Extensions\Blocked` | Yes |
| Startup entry | Enabled / Disabled | Live state | Writes a `StartupApproved` value, or renames a shortcut to `.disabled` | Yes |
| Debloat remove | Selected apps: catalog groups, OTHER INSTALLED APPS, WINDOWS COMPONENTS (ADVANCED) | None selected | Removes the packages for all users and their provisioned copies, and marks them deprovisioned so feature updates do not reinstall them. ADVANCED components (marked not removable by Windows) are removed with the AppX end-of-life marker, which is deleted again afterwards; ticks are kept while filtering; SELECT ALL skips ADVANCED and CAUTION rows | No (reinstall from the Store, or a restore point) |
| Power plan delete | Imported plans | — | Deletes a plan that is neither built-in nor active | Re-apply the ready-made plan |
| Cleaner category | 9 categories | — | Deletes files; see `02_ARCHITECTURE_AND_CORE.md` §5 | No |
| Repair action | 18 actions | — | Runs one repair; every repair asks first and names what it resets or deletes. Script repairs report "Not fixed" when their main service is still not running. Windows Update is a full component reset (caches renamed to `*.atom.bak`, BITS queue, service permissions and start types, WinHTTP proxy, update libraries, new scan) and also removes update policies, including WSUS settings. The network repair resets all firewall rules and warns first. | No |
| App install | Per app | — | Downloads, checks the file type, signature and publisher, runs the installer | Uninstall from Installed Apps |
| Block process | Button | — | Sets IFEO `Debugger` to `where.exe` and kills the process. Blocks saved by 0.2.7 or older never worked; they are listed as NOT ACTIVE | Yes (UNBLOCK restores the old value) |

## 6. Screens and flow

1. Start: UAC prompt, then the 1280×800 window (minimum 960×600) opens on Dashboard.
2. Sidebar: 5 groups, 27 entries. `Ctrl+K` focuses search. Search covers pages, all 234 tweaks, the 18 repairs, App Installer apps, shortcuts, cleaner tasks and ready-made power plans. Every word must match (any order, one typo allowed); title matches rank first; up to 40 results. Up/Down move the highlight while typing, Enter opens it, and the page scrolls to the row and outlines it.
3. Tweak page: list of toggles, a console panel, a live preview of active actions, and CHECK STATE.
4. Tool pages: rows with an action button, or a page-specific view (Dashboard, Power Plans, Debloat, Installed Apps).
5. A toast at the bottom confirms each change for 2.8 seconds.
6. A visited page is kept: on the next visit it is there at once and its data is read again in the background. Filters, ticks and the scroll position start fresh.
7. Closing while a tweak, repair, install, removal or restore runs: the app asks, waits for the current step and then closes by itself. Closing again offers to stop it by force. Read-only scans are stopped at once.
8. A program error is shown once and logged. When errors do not stop, the app saves its data, waits for a running change and closes.

Toggle and action states shown on a row:

| State | Meaning |
|---|---|
| `RUNNING` | Shown as `...` while the actions run. |
| `OK` | All actions succeeded. Shown as `OK`, then the new `ON`/`OFF` state. |
| `SKIP` | Not applicable: rows have no skip state. A tweak with no actions for the requested direction reports success. |
| `FAIL` | Shown as `FAILED`, or `ADMIN` when the error mentions administrator rights. The toggle returns to its old state. |
| `TIMEOUT` | A command passed its time limit and was killed. Shown as `FAILED` with "The command timed out." |

## 7. Reports, state and undo

| What | Where | How to undo |
|---|---|---|
| Settings | `%LOCALAPPDATA%\AtomToolBox\settings.json` | Delete the file |
| Version and build date | Settings → APP VERSION; also in `app.log` and the setup log | Not applicable |
| Saved state for undo | `%ProgramData%\AtomToolBox.Protected\undo.json` (only administrators can write) | Used when a tweak is switched off. Do not delete it while tweaks are on: undo then falls back to the general catalog values |
| Toggle states | `%LOCALAPPDATA%\AtomToolBox\tweak-state.json` (written 0.7 s after a change and on exit) | Settings → Clear saved toggle state (state only) |
| Undo history (200 entries) | `%LOCALAPPDATA%\AtomToolBox\history.json` | History page → REVERT or REVERT ALL. Tweak, startup and context-menu entries can be reverted; a reverted entry is removed, a failed one stays |
| Blocked processes | `%ProgramData%\AtomToolBox.Protected\blocked.json` (older: `%APPDATA%\AtomToolBox\blocked.json`, still read) | Background Monitor → UNBLOCK |
| Power plan GUID cache | `%LOCALAPPDATA%\AtomToolBox\power-schemes.json` | Delete the file; plans are re-imported |
| Registry backups | `%ProgramData%\AtomToolBox.Protected\backups\*.reg` (older: `%APPDATA%\AtomToolBox\backups\`, still listed; checked before import) | Backup & Restore → RESTORE |
| Restore points | Windows System Restore, description `AtomToolBox` | Backup & Restore → OPEN SYSTEM RESTORE |
| Log | `%LOCALAPPDATA%\AtomToolBox\logs\app.log` | Delete the file |
| Audit report | `%USERPROFILE%\Downloads\AtomToolBox-Audit-*.txt` | Delete the file |

If `%LOCALAPPDATA%\AtomToolBox` cannot be created, the app still starts; settings, state and
history are then not saved. A state file that cannot be read is kept as `<name>.json.damaged` before a
new one is written.

## 8. Access and licensing

The app is free under the MIT licence. All 234 tweaks are free. The app needs a Windows
administrator account.

The code still contains an offline licence check. A token file `license.token` in
`%APPDATA%\AtomToolBox` is verified with an embedded RSA public key
(`Catalog/license-public.pem`). A valid token with tier `pro` sets the PRO flag, but in 0.2.8
no page or tweak depends on it. Tokens are made with `tools/Atom.LicenseIssuer`; the private key
location is described in `03_BUILD_AND_OPERATIONS.md` §8.
