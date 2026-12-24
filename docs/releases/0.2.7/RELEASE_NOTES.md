# AtomToolBox 0.2.7

This release fixes security, state and undo problems found in 0.2.6 and makes the app more stable.
It has no new pages; existing tweaks and data files are kept.

## What is new

- Windows Debloat can remove any installed app, including Windows components that Windows marks as not removable (ADVANCED). Removed apps are not reinstalled by feature updates. Shell, Start, Settings and sign-in parts are never offered.
- Power Plans: activating a plan no longer reports a false failure; names show correctly on every Windows language; imported plans can be deleted.
- The mouse wheel scrolls every page smoothly, also over lists and text boxes.
- Search finds pages, tweaks, repairs, apps, shortcuts and power plans, in any word order and with one typo, and highlights the result on its page.
- Stronger repairs: full Windows Update reset, Store, Audio, Windows Security, Time and Network.
- Copy as path, Open PowerShell here and Take Ownership no longer run code hidden in a file or folder name. Entries added by 0.2.6 are upgraded when the app starts.
- Take Ownership now works on files, not only folders.
- CHECK STATE and the audit now read the real state of 64 tweaks that 0.2.6 could not check (services, power, removals and more).
- Turning off "disable search" and "disable sechealth" starts the service again.
- History undo works for startup and context-menu entries; a reverted entry leaves the list.
- Repairs say "Not fixed" when the main service is still not running.
- App Installer checks the installer's digital signature and asks before running an unsigned one.
- Settings → "Clear saved toggle state" (was "Reset all tweaks") now says it does not change Windows.
- Service changes no longer freeze the window, and the app starts even if its data folder cannot be created.
- A more reliable installer: works on custom Windows builds without Windows Script Host, explains when a PC cannot run AtomToolBox, writes a log (`%TEMP%\AtomToolBox-Setup.log`), restores the old version if an install fails, and can launch the app when it finishes.

## Before you install

- Needs 64-bit Windows 10 or 11 and an administrator account. The installer is not code-signed, so SmartScreen may warn: choose "More info", then "Run anyway".
- If setup fails, the message shows where its log is.
- The Network repair resets Windows Firewall to its defaults and deletes custom rules. The app now warns first.
- Install over 0.2.6 directly. Settings, toggle state and history are kept.

## Download

| File | Size | SHA-256 |
|---|---|---|
| `AtomToolbox-Setup.exe` | 62219776 bytes | `01F8EE001C3B0BE6D8343F18A7328BBE43DED31ADDB3D120DEDFD42D8AB15457` |
