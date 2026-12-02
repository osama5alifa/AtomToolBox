# AtomToolBox 0.2.7: full changes

Replaces `0.2.6`. Built from commit `7855cf7` plus uncommitted changes in 30 tracked files and
2 new files (`Security/Authenticode.cs`, `System/AppVersion.cs`).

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
- Self-test grows from 12 to 33 checks, plus 1 opt-in full check-command run (`ATOM_SELFTEST_CHECKS=1`).
