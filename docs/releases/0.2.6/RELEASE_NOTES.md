# AtomToolBox 0.2.6

This release adds a Fixes & Repairs page and a new single-file installer.
Search results now open the right page.

## What is new

- Fixes & Repairs page with 18 repair actions in 5 groups: display refresh, NVIDIA Control Panel, Windows Update, DISM/SFC, WMI, Windows Security, Windows Search, Bluetooth, microphone access, device rescan, time sync, Microsoft Store, shell and icon cache, audio, print spooler, Xbox and Gaming Services, network and Wi-Fi reset, page file.
- One installer file that installs to `%ProgramFiles%\AtomToolBox` without using `%TEMP%`.
- Search results rebuild on each keystroke and open the clicked page.

## Before you install

- The installer is not code-signed. SmartScreen may warn.
- The network repair resets all firewall rules. The Windows Update repair deletes the update cache. The Search repair deletes the search index.
- Known defects: 64 tweaks cannot verify their state, service start actions fail, and startup and context-menu History entries cannot be reverted. See `docs/03_BUILD_AND_OPERATIONS.md` §9.

## Download

| File | Size | SHA-256 |
|---|---|---|
| `AtomToolbox-Setup.exe` | 62157312 bytes | `8EC6664DF4A497995F4BA68CEB0DC17A7DEB415583B45C7ED556973556FF8640` |
