# AtomToolBox: product

Applies to version `0.2.7`.

## 1. Problem and concept

Windows spreads its performance, privacy and repair settings over Settings, Group Policy, the
registry, services and command-line tools. Users who tune a PC end up running loose scripts
with no record of what changed.

AtomToolBox puts these changes in one window. Each tweak is a typed list of actions in an
embedded catalog. The app shows the saved state of each tweak, applies changes through native
APIs where it can, and records each change so it can be reverted.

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
| L6 | Debloat only removes package names listed in `debloat.json` that match `^[A-Za-z0-9._-]+$`. | `DebloatService.RemoveAsync` |
| L7 | Built-in Windows power plans cannot be deleted. | `PowerPlanService.DeleteAsync` |
| L8 | Protected system processes cannot be killed or blocked. | `MonitorService.Protected` |
| L9 | Downloads use HTTP or HTTPS URLs from `apps.json` only. | `AppInstallerService.DownloadAsync` |
| L10 | An MSI or EXE installer runs only with a valid Authenticode signature, or after the user confirms a warning (default No). | `Authenticode.Verify`, `AppInstallerService.InstallAsync` |
| L11 | A clicked file or folder path never becomes part of PowerShell code in a context-menu command. | `ContextMenuCommands.PowerShellWithPath` |
| L12 | History never runs a command stored in `history.json`. | `HistoryService.RevertAsync` |

## 4. Profiles, modes and tiers

| Name | For | Difference |
|---|---|---|
| Community (default) | Everyone | All 8 tweak pages and all tools. |
| PRO | Licence holders | Unlocks nothing in 0.2.7. The four Advanced pages are placeholders. See §8. |
| Test mode | Developers | `ATOM_NO_ELEVATION=1` skips elevation; build with `-p:AtomNoElevation=true` to drop the admin manifest. |
| Portable data | Testing | `ATOM_DATA_ROOT` (for example `D:\AtomData`) moves all per-user files under one folder. |

## 5. Options and their effects

| Option | Values | Default | Exact effect | Can be undone |
|---|---|---|---|---|
| Tweak toggle | On / Off | Saved state, else Off | Runs the tweak's `apply` or `revert` actions. List: `reference/TWEAK_CATALOG.md` | Yes, except 7 tweaks with no revert actions |
| CHECK STATE | Button | — | Re-reads the live state of every tweak on the page: 170 by registry read-back, 64 by their PowerShell check | Not applicable: read-only |
| Theme | Dark, OLED, Light | Dark | Swaps the theme dictionary; saved in `settings.json` | Yes |
| Smooth scrolling | On / Off | On | Eased wheel scrolling | Yes |
| Clear saved toggle state | Button | — | Marks every saved toggle OFF inside the app. It does **not** change or revert anything in Windows. | No |
| Registry audit export | Button | — | Verifies all 234 tweaks and writes a text report to Downloads | Not applicable: read-only |
| Context-menu entry | On / Off | Live registry state | Adds or removes a shell verb, or a CLSID in `Shell Extensions\Blocked` | Yes |
| Startup entry | Enabled / Disabled | Live state | Writes a `StartupApproved` value, or renames a shortcut to `.disabled` | Yes |
| Debloat remove | Selected groups | None selected | Removes installed and provisioned AppX packages for all users | No (reinstall from the Store) |
| Cleaner category | 9 categories | — | Deletes files; see `02_ARCHITECTURE_AND_CORE.md` §5 | No |
| Repair action | 18 actions | — | Runs one repair; 17 ask for confirmation first. Script repairs report "Not fixed" when their main service is still not running. The network repair resets all firewall rules and warns first. | No |
| App install | Per app | — | Downloads, checks the installer signature, runs the installer | Uninstall from Installed Apps |
| Block process | Button | — | Sets IFEO `Debugger` to `where.exe` and kills the process | Yes (UNBLOCK restores the old value) |

## 6. Screens and flow

1. Start: UAC prompt, then the 1280×800 window (minimum 960×600) opens on Dashboard.
2. Sidebar: 5 groups, 27 entries. `Ctrl+K` focuses search; search covers tweak names, descriptions, ids and page titles (12 results).
3. Tweak page: list of toggles, a console panel, a live preview of active actions, and CHECK STATE.
4. Tool pages: rows with an action button, or a page-specific view (Dashboard, Power Plans, Debloat, Installed Apps).
5. A toast at the bottom confirms each change for 2.8 seconds.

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
| Toggle states | `%LOCALAPPDATA%\AtomToolBox\tweak-state.json` (written 0.7 s after a change and on exit) | Settings → Clear saved toggle state (state only) |
| Undo history (200 entries) | `%LOCALAPPDATA%\AtomToolBox\history.json` | History page → REVERT or REVERT ALL. Tweak, startup and context-menu entries can be reverted; a reverted entry is removed, a failed one stays |
| Blocked processes | `%APPDATA%\AtomToolBox\blocked.json` | Background Monitor → UNBLOCK |
| Power plan GUID cache | `%LOCALAPPDATA%\AtomToolBox\power-schemes.json` | Delete the file; plans are re-imported |
| Registry backups | `%APPDATA%\AtomToolBox\backups\*.reg` | Backup & Restore → RESTORE |
| Restore points | Windows System Restore, description `AtomToolBox` | Backup & Restore → OPEN SYSTEM RESTORE |
| Helper scripts | `%LOCALAPPDATA%\AtomToolBox\engine\src\scripts\` | Recreated when needed |
| Log | `%LOCALAPPDATA%\AtomToolBox\logs\app.log` | Delete the file |
| Audit report | `%USERPROFILE%\Downloads\AtomToolBox-Audit-*.txt` | Delete the file |

If `%LOCALAPPDATA%\AtomToolBox` cannot be created, the app still starts; settings, state and
history are then not saved.

## 8. Access and licensing

The app is free under the MIT licence. All 234 tweaks are free. The app needs a Windows
administrator account.

The code still contains an offline licence check. A token file `license.token` in
`%APPDATA%\AtomToolBox` is verified with an embedded RSA public key
(`Catalog/license-public.pem`). A valid token with tier `pro` sets the PRO flag, but in 0.2.7
no page or tweak depends on it. Tokens are made with `tools/Atom.LicenseIssuer`; the private key
location is described in `03_BUILD_AND_OPERATIONS.md` §8.
