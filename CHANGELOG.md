# Changelog

## 0.2.7 - 2026-12-02

- Added: Authenticode check before App Installer runs an installer; unsigned or broken signatures need confirmation.
- Changed: "Reset all tweaks" is now "Clear saved toggle state" and says it does not change Windows. The installer runs on any CPU, logs every step, restores the old version on failure and no longer needs Windows Script Host.
- Fixed: context-menu entries no longer run code from file names; 64 tweaks can report their state again; service start works; History undo for startup and context-menu entries; repairs report real failures; the app starts even when its data folder cannot be created.
- Removed: History no longer runs commands stored in `history.json`.

Details: `docs/releases/0.2.7/`

## 0.2.6 - 2026-11-24

- Added: Fixes & Repairs page with 18 repair actions.
- Changed: one standalone C# installer replaces the NSIS and portable packages; it does not extract to `%TEMP%`.
- Fixed: search results rebuild on every keystroke and clicked results open their page.
- Removed: nothing.

Details: `docs/releases/0.2.6/`

## 0.2.5 - 2026-11-12

- Added: native C#/.NET 8 WPF app with a typed catalog of 234 free tweaks on 8 pages.
- Changed: replaces the 0.2.0 Electron app; registry, services, power plans, cleaner, startup and accent run natively.
- Fixed: bundled power plans are imported once; 3 inert context-menu entries removed; scroll resets between pages.
- Removed: the 79-entry PRO catalog and the in-repository Electron code.

Details: `docs/releases/0.2.5/`

## 0.2.0 and older

Electron versions. Source: tag `0.2.0` in this repository.
