# AtomToolBox

AtomToolBox is a Windows desktop toolbox for people who tune their own PC. It applies system
tweaks, repairs broken Windows parts, manages startup items, power plans, context-menu entries
and apps, and keeps an undo history. It changes the registry, Windows services, power schemes,
AppX packages and files in the Windows and user temp folders.

<p align="center">
  <img src="docs/screenshots/01-dashboard-dark.png" alt="AtomToolBox dashboard" width="860">
</p>

| Fact | Value |
|---|---|
| Version | `0.2.8`, built 2026-12-24 |
| Platform | Windows 10 and 11, x64. Runs as administrator. |
| Stack | C# 12, .NET 8 WPF (`net8.0-windows`), no NuGet packages. Installer: C# on .NET Framework 4.x. |
| Licence | MIT ([LICENSE](LICENSE)). All 234 tweaks are free. |
| Download | [GitHub Releases](https://github.com/osama5alifa/AtomToolBox/releases/latest) |
| Docs | [Index](docs/README.md) · [Product](docs/01_PRODUCT.md) · [Architecture](docs/02_ARCHITECTURE_AND_CORE.md) · [Operations](docs/03_BUILD_AND_OPERATIONS.md) · [Changelog](CHANGELOG.md) |

## 1. How it works

1. The app starts elevated, loads the embedded tweak catalog and checks its SHA-256.
2. You open a page and turn a tweak on or off, or run a tool such as Cleaner or a repair.
3. The engine runs the tweak's typed actions: registry writes, service changes, `powercfg`, or a Windows tool or PowerShell script. Before the first change it saves the earlier state; switching the tweak off puts that state back.
4. The new state and a history entry are saved under `%LOCALAPPDATA%\AtomToolBox`, the undo record under `%ProgramData%\AtomToolBox.Protected`. Tweak, startup and context-menu entries can be reverted from History.
5. CHECK STATE re-reads the live state of every tweak on a page: registry, service, power, boot and network settings natively, 9 script tweaks with their PowerShell check.

## 2. What it does

- **Tweaks:** 234 tweaks on 8 pages: Windows 90, Gaming 15, GPU 28, Power 20, Network 12, Privacy 29, Personalize 21, Brave 19.
- **Fixes & Repairs:** 18 repair actions, for example Windows Update, DISM/SFC, Search, Bluetooth, audio and network. Each script-based repair checks its main service afterwards and reports failure if it is still not working.
- **Windows Debloat:** removes 37 cataloged AppX app groups for all users, including provisioned copies.
- **App Installer:** downloads and installs 51 apps in 4 categories. Downloads are checked for a valid Authenticode signature and the expected publisher before they run; anything else needs your confirmation. Atom StartMenu 0.0.1, a replacement for the Windows Start menu, ships inside the app and opens its own setup without a download.
- **Power Plans:** switches installed schemes and applies 20 bundled `.pow` plans.
- **Other tools:** Dashboard, Background Monitor (kill and block processes), 85 Shortcuts, Startup Manager, Context Menu (18 entries), Cleaner (9 categories), Backup & Restore, Installed Apps, History, Settings.

## 3. What it never does

- It never runs without administrator rights. Without them it relaunches itself elevated.
- It never downloads anything except the App Installer files you start.
- It never sends telemetry. The only network use is App Installer downloads and the links you click.
- Startup Manager never deletes a Run value or a startup shortcut. It flags or renames them.
- It does not import settings from the old 0.2.0 Electron app.

## 4. Options

| Option | Default | Effect |
|---|---|---|
| Theme | Dark | Dark, OLED or Light. Saved in `settings.json`. |
| Smooth scrolling | On | Eased mouse-wheel scrolling. Off gives instant steps. Always instant without hardware graphics, over remote desktop, or with Windows animations off. |
| `ATOM_DATA_ROOT` (env) | not set | Moves all per-user data and logs under one folder. |
| `ATOM_NO_ELEVATION=1` (env) | not set | Skips the elevation relaunch. For testing only. |
| `ATOM_START_PAGE` (env) | `dashboard` | Page id opened at start. |

## 5. Requirements and install

**Requirements**

- Windows 10 or 11, x64.
- An administrator account.
- System Protection turned on for the system drive, if you want restore points.

**Install**

1. Download `AtomToolBox-Setup-0.2.8.exe` from GitHub Releases.
2. Run it and accept the UAC prompt. The file is not code-signed, so SmartScreen may warn.
3. Setup installs to `%ProgramFiles%\AtomToolBox`, adds desktop and Start Menu shortcuts and an Apps & Features entry.
4. Uninstall from Apps & Features. Tweaks that are ON stay on: switch them off first if you want the old state back. User data in `%LOCALAPPDATA%\AtomToolBox`, `%APPDATA%\AtomToolBox` and `%ProgramData%\AtomToolBox.Protected` is kept.

## 6. Caveats

- Windows Debloat, Microsoft Edge removal, OneDrive removal, BitLocker decryption and Windows AI removal cannot be undone from the app.
- Some tweaks turn off security features (for example VBS, firewall, mitigations). The app warns and asks before they run.
- Tweaks switched on by 0.2.7 or older have no saved state. Undo then sets the usual Windows values and says so.
- The Network repair also resets Windows Firewall to its defaults and deletes all custom firewall rules (`netsh advfirewall reset`). The app warns before it runs.
- Settings → "Clear saved toggle state" only marks toggles OFF inside the app. It does not revert any Windows change.
- The installer and app are not Authenticode-signed.
- Atom StartMenu 0.0.1 is a release candidate: not tested in a virtual machine or on Windows 11. It is closed source, has its own licence and removes itself through Windows Settings → Apps.
- Checked on Windows 10 19045 only. Windows 11: Not verified. No tweak, repair or cleaner run of this build was run on a live system yet; see [VERIFICATION](docs/releases/0.2.8/VERIFICATION.md).

## 7. Build and layout

```powershell
./build.ps1 -Task Build    # Release build
./build.ps1 -Task Test     # Debug build + engine self-test + installer tests
./build.ps1 -Task Setup    # publish/AtomToolbox-Setup.exe (needs 7-Zip)
```

| Path | Contents |
|---|---|
| `src/AtomToolbox/` | The app: Domain, Application, Infrastructure and Ui folders in one assembly |
| `src/AtomToolbox/Atom.Toolbox.Infrastructure/Catalog/` | Embedded data: `tweaks.json`, `apps.json`, `debloat.json`, `powerplans.json`, `shortcuts.json`, 20 `.pow` files |
| `src/AtomToolbox/Atom.Toolbox.Infrastructure/Assets/` | The Atom StartMenu setup (own licence, not MIT) |
| `installer/` | Standalone installer source and manifest |
| `tools/` | Catalog builder, licence issuer, resource tool, `catalog-report.txt` |
| `docs/` | Product, architecture and operations docs, release records |

## 8. Release files

| File | Size | SHA-256 |
|---|---|---|
| `AtomToolBox-Setup-0.2.8.exe` | 64379392 bytes | `5BD68518D3C4D564498AF2A7D0C2F4E5A6C0B7101224650175EA3F66F163EEBE` |

Download it from the [v0.2.8 release](https://github.com/osama5alifa/AtomToolBox/releases/tag/v0.2.8) and compare the SHA-256 before you run it. The build date is shown in Settings → APP VERSION. Details: [releases/0.2.8/VERIFICATION.md](docs/releases/0.2.8/VERIFICATION.md).

## 9. Troubleshooting

| Problem | Fix |
|---|---|
| "Administrator rights required" at start | Accept the UAC prompt. If UAC is blocked, run the app from an administrator account. |
| A toggle shows FAILED | Read the console panel on the page. Details are in `%LOCALAPPDATA%\AtomToolBox\logs\app.log`. |
| Restore point fails | Turn on System Protection for the system drive. |
| SmartScreen blocks setup | Choose "More info" then "Run anyway". The file is unsigned. |
| Setup shows an error or stops | Read `%TEMP%\AtomToolBox-Setup.log`; the error message shows its exact path. |
| App Installer shows "installer not verified" | The downloaded file is unsigned or its signature is broken. Choose No unless you trust the file. |
| A repair shows "Not fixed", for example "Spooler is Stopped" | The repair ran but the service still does not start. Restart Windows and run it again; see `app.log`. |
