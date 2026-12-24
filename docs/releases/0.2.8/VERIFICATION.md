# AtomToolBox 0.2.8: verification

| Item | Value |
|---|---|
| File | `publish/AtomToolbox-Setup.exe`, uploaded as `AtomToolBox-Setup-0.2.8.exe` |
| Size | 64379392 bytes |
| SHA-256 | `5BD68518D3C4D564498AF2A7D0C2F4E5A6C0B7101224650175EA3F66F163EEBE` |
| Built | 2026-12-24 13:51, product version `0.2.8+2026-12-24` |
| Signed | No |
| Antivirus scan | Not run. Microsoft Defender does not run on the build PC |

An earlier 0.2.8 was built on 2026-12-07 and never published. Its SHA-256 starts with `4E8E4574`. Do not use it. A second one, built 2026-12-22 03:15 (SHA-256 starts with `F3550155`), was not published either. A third one, built 2026-12-22 05:18 (SHA-256 starts with `B067044F`), has the same 242 app files as the second and a newer setup program; it was not published. The file above adds Atom StartMenu to App Installer: 2 of its 242 app files differ from the third build, the setup program is the same code. The self-test runs of the installed files, the stress, start, 30-minute and state-file checks and the speed values below come from the second build; the real install and the start from a "Low" folder come from the third. Of these, only the self-test was repeated with the file above.

## Passed

| Check | Result |
|---|---|
| `./build.ps1 -Task Test` from a clean build | 0 warnings, 0 errors; 130 self-test and 9 installer checks, 139/139 PASS |
| Files in the installer | 242 files, all equal to a second clean publish by SHA-256; no key, source, debug or log file; administrator manifest present |
| Install engine with the finished installer, temp folders only | Clean install; over 0.2.7; over the 0.2.8 of 2026-12-22; a locked file and a failed update bring the old version back; a folder with other files is refused; uninstall leaves only files that are not its own |
| Real install into `C:\Program Files\AtomToolBox` on the build PC, new install, UAC off | 242 files, 0 warnings; shortcuts and the Apps & Features entry made; all files equal the clean publish; the app started without an error in its log |
| Setup started from a folder with a "Low" integrity label | Stops with exit code 2 and says what to do; nothing written to the target |
| Files unpacked by this installer, self-test started as `AtomToolbox.exe` from drive C, UAC off | 130/130 PASS |
| Atom StartMenu setup inside the app | Same SHA-256 as the released `AtomStartMenu-Setup-0.0.1.exe` (`EA7E0511...`); a stand-in program started the same way runs and its result is read |
| Earlier build: installed files, self-test started as `AtomToolbox.exe` with full administrator rights | 128/128 PASS |
| Earlier build: installed files, self-test through `dotnet` | 128/128 PASS; all 234 read-only check commands run |
| Stress | 500 random page changes with scans, then 200 fast scrolls: no error, no program left behind, managed memory 27 to 29 MB, handles 617 to 629. Run twice, once with full rights |
| 50 starts and closes | All 50 end normally; start 488 ms (middle), 522 ms (worst) |
| 30 minutes with Background Monitor refreshing (same code, built before the date was added) | Private memory 80 to 82 MB, handles 578 to 591, no error; one pause of 135 ms |
| Second start, start during closing (12 times), damaged and locked state files | The first window stays; 12 of 12 starts work; damaged files are kept as `.damaged`; the app opens |
| Closing during a scan, 13 times | No PowerShell left behind |

## Speed

Middle and worst value on the build PC (4 logical CPUs, 16 GB, Windows 10 19045), Release files in test mode, both versions in turn.
"Before" is the source of 2026-12-07. The UAC question is not part of the start time.

Both versions ran from a folder with a "Low" integrity label, so Windows gave them fewer rights than an installed app has. The comparison is like for like, but the times are not those of an installed app. Apart from the self-test and one stress run named above, the checks that started `AtomToolbox.exe` ran the same way.

| Measure | Before | 0.2.8 |
|---|---|---|
| Start to first picture (6 runs) | 648 / 687 ms | 468 / 483 ms |
| Start, 2 logical CPUs (6 runs) | 667 / 715 ms | 506 / 587 ms |
| Start, 1 logical CPU (5 runs) | 716 / 788 ms | 707 / 731 ms |
| Start without the graphics card (5 runs) | 631 / 639 ms | 468 / 550 ms |
| First start from a fresh copy (5 runs) | 1341 / 1745 ms | 1121 / 1207 ms |
| Slowest page, first visit (5 runs) | 125 / 127 ms | 87 / 94 ms |
| Slowest page, second visit (5 runs) | 59 / 65 ms | 2.5 / 2.7 ms |
| Private memory after start | 100 / 101 MB | 80 / 81 MB |
| Private memory after 10 rounds over all pages (1 run) | 121 MB | 125 MB |
| Processor time when idle (1 run) | 156 ms per minute | 94 ms per minute |

Release files again with full rights, program and data on drive C, 0.2.8 only (no "before" value):

| Measure | 0.2.8 |
|---|---|
| Start to first picture (8 runs) | 615 / 632 ms |
| Slowest page, first visit (5 runs) | 100 / 110 ms |
| Slowest page, second visit (5 runs) | 3.4 / 27 ms |
| Longest pause while opening pages (5 runs) | 113 / 128 ms |
| Debloat list complete, first visit (5 runs) | 649 / 856 ms |
| Private memory after start (8 runs) | 79 / 80 MB |

- One logical CPU: the start is not measurably faster.
- The time until a page has all its data did not get shorter on the first visit. Windows needs that time to list apps and plans.
- Working set after opening every page is about 24 MB higher, because visited pages are kept.
- ReadyToRun was not measured: its compiler is not on the build PC. `TieredPGO` off gave no clear gain and is not used.

## Not verified

- INSTALL for Atom StartMenu: the real setup was not started from the app, and not on a PC with UAC on.
- The update over 0.2.7 in `C:\Program Files`, the uninstall there, and any install on a PC with UAC on.
- The app with administrator rights on a PC with UAC on.
- Any real tweak and its undo, repair, Cleaner run, Debloat removal, BLOCK, app install or restore on a live system.
- Windows 11, a non-English Windows, a real weak PC (it was simulated on the build PC), sleep and wake, a full disk.
