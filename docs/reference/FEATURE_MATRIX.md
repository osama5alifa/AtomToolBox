# Feature matrix

Applies to version `0.2.8`. Counts taken on 2026-12-24 from the catalog files with a script.

## 1. Pages

| Sidebar group | Page | Page id | Content | Mechanism | View model |
|---|---|---|---|---|---|
| System | Dashboard | `dashboard` | CPU, memory, disk, uptime, 9 info cards | Win32 (`GetSystemTimes`, `GlobalMemoryStatusEx`, `EnumDisplayDevices`) | `DashboardViewModel` |
| System | Background Monitor | `monitor` | Top 40 processes by memory, kill, block | `Process` API, IFEO `Debugger` value | `MonitorViewModel` |
| System | Shortcuts | `shortcuts` | 85 shortcuts in 9 categories | ShellExecute | `ShortcutsViewModel` |
| Optimizations | Windows | `windows` | 90 tweaks | Catalog engine | `TweakPageViewModel` |
| Optimizations | Gaming | `gaming` | 15 tweaks | Catalog engine | `TweakPageViewModel` |
| Optimizations | GPU | `gpu` | 28 tweaks | Catalog engine | `TweakPageViewModel` |
| Optimizations | Power | `power` | 20 tweaks | Catalog engine | `TweakPageViewModel` |
| Optimizations | Network | `network` | 12 tweaks | Catalog engine | `TweakPageViewModel` |
| Optimizations | Privacy Settings | `privacy` | 29 tweaks | Catalog engine | `TweakPageViewModel` |
| Tools & Utilities | Fixes & Repairs | `fixes` | 18 repair actions in 5 cards | PowerShell scripts, registry, `dism`, `sfc`, display APIs | `FixesViewModel` |
| Tools & Utilities | Context Menu | `contextmenu` | 18 entries | Registry (HKCU verbs, HKLM `Shell Extensions\Blocked`) | `ContextMenuViewModel` |
| Tools & Utilities | Brave Debloater | `brave` | 19 tweaks | Catalog engine | `TweakPageViewModel` |
| Tools & Utilities | Windows Debloat | `debloat` | 37 AppX app groups | PowerShell `Get-AppxPackage` / `Remove-AppxPackage` | `DebloatViewModel` |
| Tools & Utilities | Cleaner | `cleaner` | 9 categories | File deletion, `SHEmptyRecycleBin`, `wevtutil`, `ipconfig` | `CleanerViewModel` |
| Tools & Utilities | Power Plans | `powerplans` | Installed schemes + 20 bundled plans | `powercfg` | `PowerPlansViewModel` |
| Tools & Utilities | Startup Manager | `startup` | 4 Run keys + 2 startup folders | `StartupApproved` values, `.disabled` rename | `StartupViewModel` |
| Tools & Utilities | Personalize | `personalize` | 21 tweaks | Catalog engine (10 accent colours) | `TweakPageViewModel` |
| Advanced | Advanced Power, Windows Update, DNS Optimizer, Driver Hub | `advpower`, `winupdate`, `dns`, `drivers` | Placeholder pages marked PRO. No function. | — | `ProGateViewModel` |
| Advanced | Get Atom Optimizer | `optimizer` | Opens `https://www.atom-os.com/optimizer` | Browser | `ShellViewModel.Navigate` |
| Management & Safety | Backup & Restore | `backup` | Restore points, registry export/import of 6 branches | `SRSetRestorePointW`, `reg.exe` | `BackupViewModel` |
| Management & Safety | App Installer | `apps` | 52 apps in 5 categories: 51 downloads and the bundled Atom StartMenu | `HttpClient` download, file type, signature and publisher check, vendor installer; the bundled setup runs with the user's rights | `AppsViewModel` |
| Management & Safety | Installed Apps | `applist` | Desktop and Store apps, uninstall | Uninstall registry keys, PowerShell AppX | `InstalledAppsViewModel` |
| Management & Safety | History | `history` | Up to 200 entries, revert, revert all | `history.json` | `HistoryViewModel` |
| Management & Safety | Settings | `settings` | Theme, smooth scrolling, clear saved toggle state, audit export, links | `settings.json` | `SettingsViewModel` |

## 2. Catalog action counts

| Action kind | In apply lists | In revert lists |
|---|---|---|
| `registry` | 257 | 103 |
| `registry-delete` | 0 | 152 |
| `service` | 28 | 24 |
| `powercfg` | 45 | 47 |
| `power-scheme` | 1 | 0 |
| `process` | 14 | 14 |
| `powershell` | 9 | 1 |
| `accent` | 10 | 10 |
| `restart-explorer` | 1 | 1 |

| Fact | Value |
|---|---|
| Pages / tweaks | 8 / 234 (all free) |
| Tweaks marked `requiresAdmin` | 127 |
| Tweaks verified by registry read-back | 171 |
| Tweaks verified by reading the service, power, boot or network setting | 54 |
| Tweaks that rely on a `check` command | 9 |
| Tweak rows that ask before they run (`warning`) | 23 |
| Tweaks with no general revert actions | 8: `remove_teams`, `remove_phone_link`, `remove_dev_home`, `remove_edge`, `remove_onedrive`, `disable_bitlocker` (cannot be undone); `disable_remote`, `msi_mode` (undone from the saved state only) |

Per-tweak detail: [TWEAK_CATALOG.md](TWEAK_CATALOG.md). Builder coverage report: `tools/catalog-report.txt`.

## 3. Data catalogs

| Catalog | File | Entries |
|---|---|---|
| Apps | `apps.json` | 52 (40 `exe_inno`, 9 `msi`, 1 `zip_extract`, 1 `portable`, 1 `bundled`); 41 with a known publisher |
| Debloat | `debloat.json` | 37 groups |
| Power plans | `powerplans.json` + `*.pow` | 20 + 20 files |
| Shortcuts | `shortcuts.json` | 9 categories, 85 items |
