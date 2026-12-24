# AtomToolBox 0.2.7: verification

| Item | Value |
|---|---|
| File | `publish/AtomToolbox-Setup.exe`, attached to GitHub release `v0.2.7` as `AtomToolbox-Setup.exe` |
| Size | 62219776 bytes |
| SHA-256 | `01F8EE001C3B0BE6D8343F18A7328BBE43DED31ADDB3D120DEDFD42D8AB15457` |
| Built | 2026-12-02 10:06 (final build: hardened installer, debloat, power plans, repairs, scrolling, search) |
| Signed | No (`Get-AuthenticodeSignature`: `NotSigned`) |
| Antivirus scan | Not run (Windows Defender is not present on the build PC) |

## Passed

| Check | Result |
|---|---|
| `./build.ps1 -Task Test` (2026-12-01 and again before the final build on 2026-12-02) | Debug build 0 warnings, 0 errors; 52/52 PASS (2026-12-02 10:10) |
| `ATOM_SELFTEST_POWER=1` + `-Task Test` | All 20 ready-made plans imported, read, activated and deleted; original plan restored |
| Sandboxed tweak cycle (default run) | 170 of 170 registry tweaks: revert OFF, apply ON, revert OFF; 245 PowerShell scripts parse |
| Debloat (default run) | Scan: 33 installed, 31 outside the catalog, 14 advanced, no protected package listed; removal script dry run: 37 packages "would remove", nothing removed |
| Scrolling and search (default run) | 5 wheel-routing checks on an off-screen window; ranking checks; 0.1 ms per query |
| Search in the running app (UI Automation, disposable data) | `bluetoth` → BLUETOOTH repair first; 0 errors in `app.log` |
| `ATOM_SELFTEST_CHECKS=1` + `-Task Test` | PASS; all 234 check commands ran in 20.9 s without error, 72 ON. Info: 3 of 170 differ from the registry read-back (`desk_userfiles`, `start_recent`, `disable_activity_history`); the app uses the read-back |
| `./build.ps1 -Task Build` | Release build 0 warnings, 0 errors; `AtomToolbox.dll` file version 0.2.7.0 |
| `./build.ps1 -Task Setup` | Installer built, 59.3 MB, AnyCPU (`MSIL`) |
| Installer engine end to end (loaded in PowerShell, temp target, no registry) | Fresh install: 242 files + `Uninstall.exe`, 0 warnings, desktop and Start-menu shortcuts point to `AtomToolbox.exe`; reinstall: old folder replaced, no `.old-*` left; locked `AtomToolbox.dll`: install refused with "Could not replace … in use", app left intact; uninstall of a folder without `AtomToolbox.exe`: refused, nothing deleted; installed app self-test `RESULT: PASS` |
| Setup window | Opens in about 2 s with title "AtomToolBox 0.2.7 Setup" and the "Launch AtomToolBox when setup finishes" checkbox |
| Payload check of the final file (embedded `payload.zip` extracted, nothing installed) | 242 files; `AtomToolbox.exe` and `.dll` 0.2.7.0; manifest `requireAdministrator`; .NET runtime and WPF included; setup `Version` constant 0.2.7 |
| Self-test run from the extracted payload | `RESULT: PASS` |
| UI smoke test, 23 pages (`ATOM_START_PAGE`, disposable `ATOM_DATA_ROOT`, `dotnet AtomToolbox.dll`) | Every page opened the main window; 0 crash entries in `app.log`; working set 126–151 MB |
| Start with an unusable data folder | App opens normally (self-test check and manual run) |
| 0.2.6 context-menu injection reproduced before the fix | Marker folder created by the 0.2.6 "PowerShell here" command; 0 markers with the 0.2.7 commands |

## Not verified

- A full install into `C:\Program Files` by double-click (registry entry, public shortcuts, upgrade over 0.2.6, uninstall) was not run on the build PC; the engine test above covers file extraction, shortcuts, reinstall and rollback.
- 32-bit Windows, Windows on ARM and older Windows: the blocking messages were reviewed in code, not run on such a PC.
- After upload, compare the GitHub asset with the SHA-256 above.
- Clicking the context-menu verbs in Explorer, and the UAC prompt of Take Ownership.
- Removing apps with Debloat on a live system (only the dry run was run).
- Wheel scrolling by hand in the elevated app; routing was tested with synthetic wheel events.
- The 18 repairs on a live system (all scripts parse; none was run), and turning `disable_search` / `disable_sechealth` off live.
- App Installer with a real download (signature gate tested with local files only).
- Windows 11.
- The UI smoke test ran through `dotnet AtomToolbox.dll` (the test runner gives new `.exe` files a restricted token); the elevated `AtomToolbox.exe` window was not exercised page by page.
