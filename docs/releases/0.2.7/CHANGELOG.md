# AtomToolBox 0.2.7: full changes

Replaces `0.2.6`. Sections 1–9 are in commit `7e14b2b` (installer hardening in `09841a0`); sections
10–16 were added on 2026-12-02 before the release was published.

## 1. Context-menu command injection (Known Issues H9)

- Copy as path, PowerShell here and Take Ownership pasted `%1`/`%V` inside single-quoted PowerShell, so a name containing `'` ran code; Take Ownership ran it elevated. Proven on 0.2.6 with a folder named `y'; md ps_injected; '`.
- New `ContextMenuCommands` builder: `cmd /d /v:off /s /c "set "ATOM_PATH=%1" && powershell ... $env:ATOM_PATH"`. The path is data, never code. "Open CMD here" was not affected and is unchanged.
- Verbs holding an exact 0.2.6 command are rewritten at app start (background) and on Context Menu page load. Hand-edited commands are left alone.
- Take Ownership: separate file form (`takeown /f`, `icacls`) and folder form (`/r /d y`, `/t`). 0.2.6 used `/r` on files, which `takeown` rejects.
- Files: `ContextMenu/ContextMenuService.cs`, `Program.cs`.

## 2. Service start (H10)

- `ServiceHost.Start` called `ControlService` with code 0, which Windows rejects. It now calls `StartService` and waits up to 20 s for RUNNING; a service that stops again or times out is an error. Stop is unchanged.
- "automatic" keeps the delayed-start flag on purpose, so reverts restore services such as `WSearch` to "Automatic (Delayed)".
- Files: `Registry/ServiceHost.cs`.

## 3. State checks (H8, M17)

- `TweakDefinition.LegacyCheck` renamed to `Check`, matching the catalog key `check`. All 234 check commands load; 64 tweaks without registry read-back can now be verified.
- DWORD and QWORD values are compared as unsigned. `power/disable_bw_saving` (`NetworkThrottlingIndex = 4294967295`) now verifies as ON.
- Page scans run 4 check commands at a time (was 2).
- Files: `Domain/Tweaks/TweakDefinition.cs`, `Tweaks/TweakExecutor.cs`, `Application/Tweaks/TweakService.cs`.

## 4. History and settings (M16, M20)

- Startup undo set the same state again (`Applied = !desired` was passed through `!`). It now re-enables a disabled item and the reverse.
- Context-menu history entries are now revertible through `IContextMenuService`.
- A successful revert removes its entry; Revert All keeps the entries that failed (0.2.6 cleared all).
- The `cmd:` revert path is removed. 0.2.6 would run a command stored in the user-writable `history.json` with administrator rights.
- "Reset all tweaks" renamed "Clear saved toggle state", with text saying Windows is not changed. The Settings integrity row no longer shows a fixed `SYSTEM_SECURE`.
- Files: `Application/Tweaks/HistoryService.cs`, `Domain/Maintenance/HistoryEntry.cs`, `Ui/ViewModels/Pages/ShortcutsHistoryViewModels.cs`, `SettingsViewModel.cs`.

## 5. Stability (M19)

- History list access is locked; `Entries` returns a copy.
- All tweak actions run on a pool thread, so service waits and Explorer restarts never freeze the window. The display repair and process blocking also run off the UI thread.
- Toggle state: race-free delayed save plus `Flush()` on exit.
- The app starts when `%LOCALAPPDATA%\AtomToolBox` cannot be created or the licence token cannot be read (0.2.6 showed "could not start").
- Files: `TweakExecutor.cs`, `State/TweakStateStore.cs`, `System/EnvironmentService.cs`, `Security/LicenseService.cs`, `Maintenance/MonitorService.cs`, `Fixes/SystemFixService.cs`, `Program.cs`.

## 6. Repairs (M18)

- Each PowerShell repair ends with a check (for example Audio: `Audiosrv` and `AudioEndpointBuilder` running) instead of `exit 0`. Missing services are skipped.
- Bluetooth repair no longer sets `SENS` and `EventSystem` to Manual or touches `RpcSs`; two invalid lines fixed (`Remove-ItemProperty`, `SystemRadioState` default value).
- Network repair: explicit warning that all custom firewall rules are deleted.
- Files: `Fixes/SystemFixService.cs`, `Ui/ViewModels/Pages/FixesViewModel.cs`.

## 7. App Installer (M20)

- New `Authenticode.Verify` (`WinVerifyTrust`, no UI, no online revocation). MSI and EXE installers must be validly signed; otherwise a warning with signer and URL asks for confirmation (default No). Portable and ZIP apps are not run and not checked.
- MSI exit code 3010 (restart needed) counts as success.
- Files: `Security/Authenticode.cs`, `Apps/AppInstallerService.cs`, `Application/Abstractions/MaintenanceServices.cs`, `Ui/ViewModels/Pages/BackupAppsViewModels.cs`.

## 8. Installer

- Built as AnyCPU (was x64-only). 32-bit Windows, Windows before 10 and Windows 10 on ARM get a clear message instead of failing.
- Global error handler and a setup log, `AtomToolBox-Setup.log` in `%TEMP%` (else `%LOCALAPPDATA%`, else next to the setup file). Every error message shows its path.
- Administrator check at start, and only one setup can run at a time.
- Shortcuts use the Windows shell link API (`IShellLinkW`); `WScript.Shell`, which custom Windows builds often remove, is only a fallback. Shortcut, uninstaller or registry failures become warnings; the app is still installed.
- An existing install is renamed and restored if the new install fails; if it cannot be renamed it is replaced in place, and a locked file is named in the error. The old folder is deleted after success.
- Installed files are verified (`AtomToolbox.exe` and `.dll`), payload paths are checked to stay inside the install folder, and "Launch AtomToolBox when setup finishes" is on by default.
- Uninstall finds the real install folder and refuses any folder without `AtomToolbox.exe`; it also removes `Uninstall.exe` and the folder after exit. Apps & Features gets `QuietUninstallString`, `EstimatedSize` and `InstallDate`.
- Files: `installer/AtomToolboxSetup.cs`, `build.ps1`.

## 9. Version and tests

- Version `0.2.7` in `Directory.Build.props`, both manifests, `build.ps1` and the installer. The app reads it from the assembly through `AppVersion`.
- Self-test grows from 12 to 52 checks, plus opt-in runs of all check commands (`ATOM_SELFTEST_CHECKS=1`) and of all 20 ready-made power plans (`ATOM_SELFTEST_POWER=1`).

## 10. Windows Debloat removes any app

- 0.2.6 only listed the `debloat.json` groups; on a typical PC just 2 of them were installed, so most preinstalled apps (Cortana, Photos, Paint 3D, 3D Viewer, Wallet, Store, extensions…) could not be removed.
- The scan now also lists every other installed app package under OTHER INSTALLED APPS, and packages Windows marks as not removable under WINDOWS COMPONENTS (ADVANCED), with readable names.
- Removal per package: `Remove-AppxPackage -AllUsers`; if Windows refuses, the AppX end-of-life marker is set for every account and removal is retried, then per user. Provisioned copies are removed and a `Deprovisioned` marker stops feature updates from reinstalling the app.
- Never listed or removed: shell, Start, Settings, sign-in, lock screen, Windows Search, print dialog, frameworks and runtimes (`DebloatService.NeverRemove`). Badges ADVANCED and CAUTION; SELECT ALL skips both; the confirmation names them.
- Files: `Apps/DebloatService.cs`, `Domain/Maintenance/MaintenanceModels.cs`, `Ui/ViewModels/Pages/DebloatViewModel.cs`, `Ui/Views/DebloatView.xaml`.

## 11. Power Plans

- Activation always reported "did not become active": the active-plan read-back searched powercfg output with an anchored GUID pattern and never matched. The same bug failed tweaks that switch power schemes. Fixed with an unanchored pattern.
- Plans are listed through the Windows power API (`powrprof.dll`), so names are correct on non-English Windows; powercfg is the fallback. A plan name containing `*` is no longer taken for the active one.
- Imports and applies run one at a time (the new plan is found by comparing lists). Ready-made plans show ACTIVE or ACTIVATE once installed. Imported plans can be deleted (not built-in, not active).
- On Modern Standby PCs a failed activation explains why.
- Files: `Power/PowerPlanService.cs`, `Power/NativePowerSchemes.cs` (new), `Ui/ViewModels/Pages/PowerPlansViewModel.cs`, `Ui/Views/PowerPlansView.xaml`.

## 12. Tweaks

- Verified all 234: 170 registry tweaks pass apply → ON → revert → OFF in a sandbox key; 245 PowerShell actions and checks parse; all 234 checks run.
- A service that the Windows edition does not have is skipped with a log line instead of failing the whole tweak.
- Switching off one of the 7 one-way tweaks now says it cannot be undone (0.2.6 reported success and changed nothing).
- Files: `Tweaks/TweakExecutor.cs`.

## 13. Repairs

- Windows Update: full component reset (stop and wait, rename caches to `*.atom.bak`, clear the BITS queue, default service permissions and start types, WinHTTP proxy reset, re-register update libraries, re-enable update tasks, start a scan).
- Store: restores Delivery Optimization and the other services it needs, removes Store block policies, clears the cache, re-registers Store, purchase and App Installer packages, reinstalls the Store if missing.
- Audio: real restart of the audio stack and vendor audio services; audio effects devices re-enabled.
- Windows Security: re-registered the wrong package name (`Microsoft.SecHealthUI`), so the app was never repaired; now `Microsoft.Windows.SecHealthUI`. Also clears real-time protection policies and updates definitions.
- Time: three time servers; re-registers the time service when a resync fails, and reports failure if it still fails.
- Network: also resets the WinHTTP and user proxy, TCP auto-tuning, DHCP/DNS service start types, ARP and NetBIOS caches.
- WMI rebuilds performance counters; Shell also removes the legacy `IconCache.db`.
- Files: `Fixes/SystemFixService.cs`, `Ui/ViewModels/Pages/FixesViewModel.cs`.

## 14. Scrolling

- The wheel did nothing over text boxes and over lists that were not scrollable (the whole Installed Apps list): their inner scroll area took the wheel. It also stopped at the end of an inner list, and item-based lists jumped about 138 rows per notch.
- The wheel is now routed at the window to the innermost area that can still move, then the page, with smooth scrolling on or off. Item-based lists scroll a few rows; dragging the scrollbar or a page change stops the animation.
- Files: `Ui/SmoothScroll.cs`, `Ui/ScrollReset.cs`.

## 15. Search

- Covers pages, tweaks, repairs, App Installer apps, shortcuts, cleaner tasks and ready-made power plans (0.2.6: tweaks only, 12 results).
- Ranked: every word must match in any order; title before keywords before description; one typo allowed; up to 40 results, about 0.1 ms per query; the index is built while the window is idle.
- Up/Down move the highlight while typing; Enter opens it; the page scrolls to the row and outlines it.
- Files: `Ui/SearchIndex.cs` (new), `Ui/SearchFocus.cs` (new), `Ui/ShellViewModel.cs`, `Ui/MainWindow.xaml(.cs)`.

## 16. Tests

- New self-test files `SelfTestTweaks.cs` and `SelfTestScroll.cs`; checks for debloat, native plan list, power plans (opt-in), tweaks, scrolling and search. 52 checks in the default run.
