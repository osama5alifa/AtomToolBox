# AtomToolBox 0.2.7

This release fixes security, state and undo problems found in 0.2.6 and makes the app more stable.
It has no new pages; existing tweaks, tools and data files are unchanged.

## What is new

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
| `AtomToolbox-Setup.exe` | 62188032 bytes | `52819D9FCA843EB19523682F6EC619D15A55C01157D7E5558F45E9B4FEF35ADC` |
