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

## Before you install

- The installer is not code-signed. SmartScreen may warn.
- The Network repair resets Windows Firewall to its defaults and deletes custom rules. The app now warns first.
- Install over 0.2.6 directly. Settings, toggle state and history are kept.

## Download

| File | Size | SHA-256 |
|---|---|---|
| `AtomToolbox-Setup.exe` | 62172672 bytes | `51B88AB17186369986DB86F44593F90156983E5296D54F6FF78F9932C8534A49` |
