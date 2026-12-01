# AtomToolBox 0.2.6: full changes

Replaces `0.2.5`.

## 1. Fixes & Repairs page

- New page `fixes` with 18 actions in 5 cards. Files: `Ui/ViewModels/Pages/FixesViewModel.cs`, `Atom.Toolbox.Infrastructure/Fixes/SystemFixService.cs`, `Application/Abstractions/FixServices.cs`.
- Display refresh reset deletes `GraphicsDrivers\Configuration`, `Connectivity` and `ScaleFactors`, sets `TdrDelay=10` and `DisableDynamicPstate=1`, and re-applies the current display mode with `ChangeDisplaySettingsEx`.
- Component store repair runs `dism /Online /Cleanup-Image /RestoreHealth` (25 min limit) then `sfc /scannow` (20 min limit).
- The other repairs are PowerShell scripts with a 5-minute limit. They end with `exit 0`, so they report success even when a step fails.
- Every repair except microphone access asks for confirmation.

## 2. Installer

- `installer/AtomToolboxSetup.cs` replaces the NSIS and portable packaging. `build.ps1 -Task Setup` embeds a 7-Zip `payload.zip` of the self-contained publish.
- Setup extracts straight to `%ProgramFiles%\AtomToolBox`, moves a locked old install to `AtomToolBox.old-<yyyyMMdd-HHmmss>`, copies itself as `Uninstall.exe`, and writes the HKLM uninstall key.

## 3. Search

- Search results rebuild on every keystroke and after the query is cleared. Clicking a result opens its page. File: `Ui/MainWindow.xaml.cs`, `Ui/ShellViewModel.cs`.

## 4. Version

- `Directory.Build.props` version `0.2.6`. Git tag `v0.2.6` (commit `7b75b39`).
