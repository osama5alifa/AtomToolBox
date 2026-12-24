# Changelog

## 0.2.8 - 2026-12-24

- Added: App Installer can install Atom StartMenu 0.0.1 (release candidate). Its setup is part of the app and runs without administrator rights.
- Added: tweaks save the exact earlier state before the first change, and switching off puts it back, also after a failure, a crash or an update. Tweaks that lower protection or cannot be undone ask first. App Installer compares the publisher and says when a link is out of date. The selected search result is marked. Settings and the setup log show the build date. A 1 MB limit for `app.log`. Installer and window tests.
- Changed (speed): the window opens sooner; a visited page is kept and shown again at once; long lists draw the visible rows first; the window closes at once and read-only scans are stopped; no animations on PCs without hardware graphics, over remote desktop or with Windows animations off. CHECK STATE and the audit run their PowerShell checks in one process.
- Changed: undo of a policy removes it instead of setting another value. CHECK STATE reads services, power, boot and network settings directly. 128 tweak descriptions, the 20 power plan texts and the repair questions say only what the actions do. 22 app links renewed. Every repair asks first and names what it resets. Backups and blocked programs are stored in `%ProgramData%\AtomToolBox.Protected`; older ones stay readable.
- Fixed: undo of the HPET, timer, telemetry, Cortana, Cloudflare DNS, Edge block list and service tweaks left Windows in another state than before. A partly failed tweak could not be undone. Removal tweaks, repairs, the Cleaner and Debloat could report success when nothing happened. Cleaner could delete files through linked folders. Debloat left end-of-life markers in the registry, lost ticks while filtering and hid its result. BLOCK did not block. A helper program could make the app wait for ever. `build.ps1 -Task Test` did not stop on a failed self-test.
- Fixed (stability): closing during a change cut it off without a question; an error that repeats opened message boxes without end; a locked or damaged state file was lost; a failed save was not repeated; the window could be larger than the screen; the log panel kept closed pages in memory.
- Fixed (installer): setup deleted other files in the target folder; an update that failed on a file in use did not restore the old version; uninstall deleted files that are not its own; setup started from a folder that Windows marks as not trusted failed with "Access is denied", now it says what to do before it changes anything.
- Security: programs are started by full path with a clean environment. Scripts, downloads, backups and undo data are kept where only administrators can write. A checked installer cannot be swapped before it runs. Work in the user's folders and uninstallers of single-user apps run without administrator rights. Links, foreign keys in backups and forged undo records are refused.
- Removed: the 5 unused helper scripts and the `batch` and `shell` action kinds.

Details: `docs/releases/0.2.8/`

## 0.2.7 - 2026-12-02

- Added: Authenticode check before App Installer runs an installer; unsigned or broken signatures need confirmation. Debloat lists and removes every installed app, including ADVANCED Windows components (end-of-life marker). Imported power plans can be deleted. Search covers pages, repairs, apps, shortcuts and plans, ranks results and highlights the opened row.
- Changed: "Reset all tweaks" is now "Clear saved toggle state" and says it does not change Windows. The installer runs on any CPU, logs every step, restores the old version on failure and no longer needs Windows Script Host.
- Fixed: power plan activation always reported failure; wheel scrolling stopped over lists and text boxes; the Windows Security repair used a wrong package name; a missing service failed whole tweaks. Stronger Windows Update, Store, Audio, Time and Network repairs. Context-menu entries no longer run code from file names; 64 tweaks can report their state again; service start works; History undo for startup and context-menu entries; repairs report real failures; the app starts even when its data folder cannot be created.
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
