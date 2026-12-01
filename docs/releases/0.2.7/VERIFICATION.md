# AtomToolBox 0.2.7: verification

| Item | Value |
|---|---|
| File | `publish/AtomToolbox-Setup.exe`, attached to GitHub release `v0.2.7` as `AtomToolbox-Setup.exe` |
| Size | 62172672 bytes |
| SHA-256 | `51B88AB17186369986DB86F44593F90156983E5296D54F6FF78F9932C8534A49` |
| Built | 2026-12-02 01:13 (final build from the `v0.2.7` source) |
| Signed | No (`Get-AuthenticodeSignature`: `NotSigned`) |
| Antivirus scan | Not run (Windows Defender is not present on the build PC) |

## Passed

| Check | Result |
|---|---|
| `./build.ps1 -Task Test` (2026-12-01 and again before the final build on 2026-12-02) | Debug build 0 warnings, 0 errors; 33/33 PASS |
| `ATOM_SELFTEST_CHECKS=1` + `-Task Test` | 34/34 PASS; all 234 check commands ran in 21.6 s without error, 72 ON. Info: 3 of 170 differ from the registry read-back (`desk_userfiles`, `start_recent`, `disable_activity_history`); the app uses the read-back |
| `./build.ps1 -Task Build` | Release build 0 warnings, 0 errors; `AtomToolbox.dll` file version 0.2.7.0 |
| `./build.ps1 -Task Setup` | Installer built, 59.3 MB |
| Payload check of the final file (embedded `payload.zip` extracted, nothing installed) | 242 files; `AtomToolbox.exe` and `.dll` 0.2.7.0; manifest `requireAdministrator`; .NET runtime and WPF included; setup `Version` constant 0.2.7 |
| Self-test run from the extracted payload | `RESULT: PASS` |
| UI smoke test, 23 pages (`ATOM_START_PAGE`, disposable `ATOM_DATA_ROOT`, `dotnet AtomToolbox.dll`) | Every page opened the main window; 0 crash entries in `app.log`; working set 126–151 MB |
| Start with an unusable data folder | App opens normally (self-test check and manual run) |
| 0.2.6 context-menu injection reproduced before the fix | Marker folder created by the 0.2.6 "PowerShell here" command; 0 markers with the 0.2.7 commands |

## Not verified

- Installing the file: setup UI, shortcuts, Apps & Features entry, upgrade over 0.2.6 and uninstall were not run.
- After upload, compare the GitHub asset with the SHA-256 above.
- Clicking the context-menu verbs in Explorer, and the UAC prompt of Take Ownership.
- The 18 repairs on a live system, and turning `disable_search` / `disable_sechealth` off live.
- App Installer with a real download (signature gate tested with local files only).
- Windows 11.
- The UI smoke test ran through `dotnet AtomToolbox.dll` (the test runner gives new `.exe` files a restricted token); the elevated `AtomToolbox.exe` window was not exercised page by page.
