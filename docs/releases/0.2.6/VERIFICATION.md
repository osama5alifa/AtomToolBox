# AtomToolBox 0.2.6: verification

| Item | Value |
|---|---|
| File | `publish/AtomToolbox-Setup.exe` |
| Size | 62157312 bytes |
| SHA-256 | `8EC6664DF4A497995F4BA68CEB0DC17A7DEB415583B45C7ED556973556FF8640` |
| Built | 2026-11-24 23:03 (file time) |
| Signed | No (`Get-AuthenticodeSignature`: `NotSigned`) |
| Antivirus scan | Not run |

The installer has no version resource. It contains the UTF-16 string `0.2.6` and no `0.2.5`
string, and it was built 11 minutes before the `v0.2.6` commit time. Checked on 2026-12-01.

## Passed

| Check | Result |
|---|---|
| `./build.ps1 -Task Test` (2026-12-01, commit `7855cf7`) | Build 0 warnings, 0 errors; self-test 12/12 PASS, `RESULT: PASS` |
| Self-test detail | 234 tweaks / 8 pages; 20 plans; 85 shortcuts / 9 categories; HKCU apply, verify ON, revert, verify OFF; 4 power plans; 140 settings for Balanced; 5 startup entries; 18 context-menu entries |
| `Get-FileHash publish\AtomToolbox-Setup.exe -Algorithm SHA256` | Value above |

## Not verified

- The GitHub release asset was not compared with this file (GitHub CLI not signed in).
- The installer was not run in this pass. Install, shortcuts, uninstall key and uninstall: Not verified.
- The 18 repair actions: Not tested on a live system.
- Windows 11: Not verified.
- UI smoke test and manual checklist (`03_BUILD_AND_OPERATIONS.md` §2): not run in this pass.
