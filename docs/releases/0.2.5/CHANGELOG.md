# AtomToolBox 0.2.5: full changes

Replaces `0.2.0` (Electron). Moved here from the old root changelog and feature matrix
(`docs/archive/CHANGELOG_ORIGINAL.md`, `docs/archive/FEATURE_MATRIX.md`).

## 1. Runtime

- Complete C#/.NET 8 WPF rewrite. One assembly; no Electron, Node.js, WebView or NuGet packages.
- Native code for registry, service control, power plans, startup approval, context-menu verbs, accent colours, cleanup, restore points and hardware facts.
- The in-repository Electron tree was removed. Catalog regeneration reads a clone of the 0.2.0 repository.

## 2. Tweak catalog

- 234 tweaks, all free. Apply lists hold 251 registry writes, 27 service operations and 45 `powercfg` operations.
- The 79-entry PRO catalog was removed. 12 entries were moved into the free pages.
- 6 entries added: svchost splitting, BitLocker, Reserved Storage, device companion blocking, full Delivery Optimization disable, full MPO disable.
- 11 PowerShell actions and 1 batch action remain (AppX removal, OneDrive, Edge, BitLocker, AI, svchost and helper cases).
- Native read-back verification for registry tweaks; page scans run 16 native checks at a time.

## 3. Pages compared with 0.2.0

| Page | 0.2.0 | 0.2.5 |
|---|---|---|
| Windows | 79 tweaks | 90 |
| GPU | 27 tweaks | 28 |
| Privacy | 23 tweaks | 29 |
| Context Menu | 21 entries, 3 inert | 18 working entries |
| Power Plans | Settings editor, timer, 20 plans | Plan switcher and the 20 bundled plans; editor, timer and plan CRUD removed by request |
| Cleaner | PowerShell per category | Native file deletion; locked files skipped |
| State | `localStorage` | JSON under `%LOCALAPPDATA%\AtomToolBox` |

Gaming (15), Power (20), Network (12), Personalize (21), Brave (19), Shortcuts (85 in 9 categories), App Installer (51), Startup Manager, Installed Apps, Backup & Restore, History and Settings kept their scope.

## 4. Fixes over 0.2.0

- Power-plan APPLY no longer imports a new copy on every click; the GUID is cached.
- Accent, startup, context-menu and cleaner actions no longer start PowerShell.
- 3 context-menu entries with invented CLSIDs removed: Include in library, Edit with Paint, Set as desktop.
- Page scroll resets on navigation (`Ui/ScrollReset.cs`).
- Toggles are keyboard-focusable and have automation names.
- Power-plan GUID parsing repaired.
- The `Warning` resource name collision removed (`AdminWarning` style).
- A second launch activates the running window.

## 5. Hardening

- Catalog SHA-256 check, debugger check, elevation guard, single-instance activation, input validation, error log.
