# AtomToolBox 0.2.8

This release makes undo exact, fixes safety problems in 0.2.7 and makes the app faster. Everyone on 0.2.7 or older should update.

## What is new

**Atom StartMenu**

- App Installer can now install Atom StartMenu 0.0.1, a small Start menu that opens in place of the Windows one. No download is needed.
- It is a release candidate and was not tested on Windows 11. It is optional. To go back, uninstall it in Windows Settings, Apps.

**Undo**

- Before a tweak changes something, the app saves your earlier setting. Switching the tweak off puts exactly that back, also after an error, a crash or an update.
- Tweaks that lower the protection of Windows, or cannot be undone, ask before they run.
- The descriptions of 128 tweaks and the questions of all 18 repairs say only what they really do.

**Speed**

- The window opens sooner: about 0.6 seconds on the build PC. The administrator question is not included.
- About 20 MB less memory after the start.
- A page you opened before is shown again at once, with fresh data.
- On PCs without a graphics card, over remote desktop, or with Windows animations switched off, the app skips animations.

**Fixes**

- Cleaner no longer follows folder links. Older versions could delete files outside the cleaned folders.
- BLOCK in Background Monitor now blocks. Older versions wrote to a registry key that Windows does not read.
- Debloat keeps your ticks while you filter, shows the result, and deletes the markers it needs for ADVANCED components.
- Repairs, the Cleaner and removal tweaks report an error when nothing happened. Older versions could report success.
- 22 download links in App Installer are renewed. The app also checks who signed a download and locks the file until the install ends.
- When you close the app during a change, it asks, finishes the current step and then closes.
- Setup no longer deletes files of other programs in its folder, and puts the old version back when an update fails. If Windows gives it too few rights, it says so before it changes anything.

**Protection**

- Scripts, downloads, backups and undo data are stored where only administrators can change them.
- Programs are started by full path, so a planted file cannot take their place.

## Before you install

- Needs 64-bit Windows 10 or 11 and an administrator account. The installer is not code-signed, so SmartScreen may warn: choose "More info", then "Run anyway".
- Install over an older version directly. Settings, toggle state, history and backups are kept.
- Tweaks you switched on with an older version have no saved earlier setting. Switching them off asks first and then sets the usual Windows values.
- If you blocked a program in 0.2.7 or older, block it again.
- ADVANCED components removed with 0.2.7 can have left markers behind. 0.2.8 does not remove those old markers.
- Settings shows the build date next to the version.

## Download

| File | Size | SHA-256 |
|---|---|---|
| `AtomToolBox-Setup-0.2.8.exe` | 64379392 bytes | `5BD68518D3C4D564498AF2A7D0C2F4E5A6C0B7101224650175EA3F66F163EEBE` |
