# AtomToolBox 0.2.5: verification

| Item | Value |
|---|---|
| File | `AtomToolbox-Setup-0.2.5.exe` |
| Size | Not verified |
| SHA-256 | Not verified |
| Built | Not verified |
| Signed | No (stated in the old docs) |
| Antivirus scan | Not run |

The 0.2.5 installer is not in `publish/` or in the local release archive
(only 0.1.5 and 0.2.0 were archived). The results below are copied from
`docs/archive/QA.md` and were not re-run.

## Passed

| Check | Result |
|---|---|
| `--self-test` (as recorded in `docs/archive/QA.md`) | 234 tweaks / 8 pages, 20 plans, 85 shortcuts, 4 plans, 140 settings, 5 startup entries, 18 context-menu entries; registry write skipped (sandbox); `RESULT: PASS` |
| UI Automation smoke test (recorded) | 21 pages opened, 0 dispatcher exceptions |
| Warm start, Windows 10 19045, 4 cores, 16 GB (recorded) | 760–777 ms to window visible; working set about 126 MB |
| Installer payload test (recorded) | The old IExpress package installed 243 files into a temp folder and uninstalled cleanly. 0.2.6 replaced this installer. |

## Not verified

- All values above come from the old QA document, not from a new run.
- Shortcut creation and HKLM registration were not exercised.
- Release file size and SHA-256.
