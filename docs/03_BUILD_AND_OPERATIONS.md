# AtomToolBox: build and operations

Applies to version `0.2.7`.

## 1. Toolchain and commands

| Tool | Version |
|---|---|
| .NET SDK | 8.0 (checked with 8.0.427) |
| Target framework | `net8.0-windows`, WPF, C# 12 (`Directory.Build.props`) |
| Installer compiler | `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe` |
| 7-Zip | Any; `%ProgramFiles%\7-Zip\7z.exe` or the x86 path. Needed by `-Task Setup` only. |
| PowerShell | 5.1 or later |

```powershell
./build.ps1 -Task Build                 # restore + Release build
./build.ps1 -Task Test                  # Debug build without admin manifest + --self-test
./build.ps1 -Task Publish               # framework-dependent folder: publish/AtomToolbox-0.2.7
./build.ps1 -Task Setup                 # self-contained installer: publish/AtomToolbox-Setup.exe
./build.ps1 -Task PublishSelfContained  # self-contained folder: publish/self-contained
./build.ps1 -Task Clean                 # dotnet clean + remove publish, artifacts, installer/stage
```

Manual build:

```powershell
dotnet build src/AtomToolbox/AtomToolbox.csproj -c Release -p:UseSharedCompilation=false
```

Regenerate the tweak catalog (optional; the generated files are committed):

```powershell
./tools/Generate-Catalog.ps1 -LegacyRoot C:\path\to\AtomToolBox-0.2.0
```

The builder keeps entries already in `tweaks.json`, writes `catalog.sha256` and
`tools/catalog-report.txt`. Review the report, then rebuild.

## 2. Tests and expected results

There is no unit-test project. The only automated test is the engine self-test.

| Command | Checks | Expected |
|---|---|---|
| `./build.ps1 -Task Test` | Build (0 warnings, 0 errors), then 33 self-test checks: catalog size, free pages, 20 plans, check commands loaded, unsigned registry compare, one check command run, shortcut catalog, apply/verify/revert/verify of HKCU tweak `personalize/tb_tint`, `powercfg /list`, scheme read, startup scan, context-menu state, 7 context-menu command checks, 2 service-start checks, 4 History checks, 3 repair-script checks, installer signature check, startup with an unusable data folder (details below) | `RESULT: PASS`, 33 `[PASS]`, exit code 0 |
| `$env:ATOM_SELFTEST_CHECKS = '1'` then `./build.ps1 -Task Test` | Adds a run of all 234 catalog check commands (4 at a time) and an `[INFO]` comparison with the registry read-back; table in `%TEMP%\atom-checks.txt` | 34 `[PASS]`; about 22 s extra; 3 known differences in the `[INFO]` line |

The self-test writes and restores HKCU `...\Themes\Personalize\ColorPrevalence`. It reports
`SKIP` for that part if HKCU writes are blocked. The report is also written to
`%TEMP%\atom-selftest.txt`.

The context-menu command checks build the verb command lines with the same code as the app,
paste a crafted name (`h9 x'; md psmark; '& md cmdmark & (y) $z %atomundef% ^ !`) into a
temp file and folder, and run them. They pass when no marker folder appears and the exact path
arrives. Copy as path writes to a file instead of the clipboard, and Take Ownership runs without
UAC. They also test the 0.2.6 command migration on the scratch key
`HKCU\Software\AtomToolBox.SelfTest`, which is deleted afterwards. The real verbs are not touched.

The service-start checks start `PerfHost` (Performance Counter DLL Host), start it again to
confirm "already running" is accepted, then stop it. They run only when the self-test is
elevated and `PerfHost` is stopped; otherwise they report `SKIP` and leave it alone.

The History checks use in-memory fakes for the startup and context-menu services, so no real
item changes; they also add 500 entries from parallel threads. The repair-script checks parse all
15 scripts with the PowerShell parser (none is run) and run the added service check on
`Winmgmt`, a missing service and the stopped `PerfHost`. The signature check verifies
`dotnet.exe` (valid), a copy of the unsigned `AtomToolbox.dll` and a copy of `dotnet.exe` with one
byte changed (invalid), all in `%TEMP%`.

Manual checks before a release:

- [ ] Toggle an HKCU tweak on and off and confirm the registry value.
- [ ] Toggle a service-backed tweak and confirm the start mode in `services.msc`.
- [ ] CHECK STATE on the Windows page reports the active count.
- [ ] Apply a bundled power plan twice: it is imported once and shown active.
- [ ] Disable and re-enable a startup entry; confirm the `StartupApproved` value.
- [ ] Add and remove a context-menu verb; confirm the key.
- [ ] Create a restore point with System Protection on.
- [ ] Export and restore a registry backup.
- [ ] Install a small MSI; cancel a second download. Confirm an unsigned installer shows the warning.
- [ ] Revert a startup entry and a context-menu entry from History.
- [ ] Run one repair and confirm its result message.
- [ ] Run one Cleaner category.
- [ ] Export the registry audit and open the report.
- [ ] Switch theme, restart the app, confirm the theme is kept.
- [ ] Run the installer on a clean VM: UAC, shortcuts, Apps & Features entry, uninstall.

UI smoke test: for each of the 23 page ids (`dashboard` … `settings`, see
`reference/FEATURE_MATRIX.md`), start the Debug build with `ATOM_NO_ELEVATION=1`, a disposable
`ATOM_DATA_ROOT` and `ATOM_START_PAGE` set to the page id, wait 4 s, close it. Then confirm `app.log` has no
`dispatcher:`, `page-load:`, `fatal:` or `async-command:` entries. In a test runner that starts new
`.exe` files with a restricted token, use `dotnet AtomToolbox.dll` instead of the exe.

## 3. Packaging and publishing

1. Set the version in `Directory.Build.props` (`Version`, `FileVersion`, `AssemblyVersion`) and in the other places listed in §4.
2. Run `./build.ps1 -Task Test` and the manual checks in §2.
3. Run `./build.ps1 -Task Setup`. It publishes a self-contained `win-x64` build, checks the exe requests `requireAdministrator`, zips it with 7-Zip into `publish/payload.zip`, and compiles `installer/AtomToolboxSetup.cs` with the zip as resource `payload.zip`.
4. Output: one file, `publish/AtomToolbox-Setup.exe`. The temporary publish folder and zip are deleted.
5. Check the payload without installing: load the setup exe in Windows PowerShell 5.1 (`[Reflection.Assembly]::Load`), save resource `payload.zip`, extract it, confirm `AtomToolbox.dll` has the new version and run `dotnet exec --runtimeconfig AtomToolbox.runtimeconfig.json AtomToolbox.dll --self-test` from it.
6. Record size and SHA-256 (§7) and write `docs/releases/<version>/`.
7. Upload the installer to a GitHub release with tag `v<version>` (owner only).

Installer arguments: `--uninstall`, `--dir=<path>`, `--auto` (start at once), `--quiet` (no message boxes; exit code 0 = success).
The installer is AnyCPU on .NET Framework 4.x and logs to `%TEMP%\AtomToolBox-Setup.log` (else `%LOCALAPPDATA%`, else next to the setup file).

Test the install engine without touching Program Files or the registry: load the setup with `[Reflection.Assembly]::Load` in Windows PowerShell 5.1 and call `AtomToolboxSetup.InstallEngine.Install` with an `InstallOptions` whose `TargetDirectory` and `ShortcutFolders` are temp folders and `Register` is false.

## 4. Adding things

How to add a new tweak:

1. Add the tweak to a page in `src/AtomToolbox/Atom.Toolbox.Infrastructure/Catalog/tweaks.json` with `id`, `name`, `description`, `requiresAdmin`, `apply` and `revert` actions.
2. Prefer `registry` actions; they are verified natively.
3. Recompute `catalog.sha256` (SHA-256 of `tweaks.json`, upper-case hex) or the header will show `INTEGRITY_WARN`.
4. Update the expected count in `SelfTest.cs` (`TotalTweakCount == 234`).
5. Regenerate `docs/reference/TWEAK_CATALOG.md` and update counts in the docs.

How to add a new page: add a view model in `Ui/ViewModels/Pages/`, a case in `PageFactory.Create`, a label in `ShellViewModel.BuildNavigation` and its id in `ShellViewModel.IdFor`.

The app reads its version from the assembly (`SystemInfo/AppVersion.cs`), so set it in
`Directory.Build.props`. Separate builds keep their own copy; change these too:
`build.ps1` (`$version` and header), `installer/AtomToolboxSetup.cs` (`Version`),
`installer/AtomToolboxSetup.manifest`, `src/AtomToolbox/app.manifest`, `src/AtomToolbox/app.nomanifest`.

## 5. Never add

- Third-party NuGet packages without the owner's approval. The app ships none today.
- UI text interpolated into PowerShell or `cmd` command lines. Only validated catalog data may be used.
- An Explorer placeholder (`%1`, `%V`) inside PowerShell code. Pass it through `ContextMenuCommands.PowerShellWithPath`, which hands it over as the `ATOM_PATH` variable.
- Downloads from URLs that are not in `apps.json`, or a path that runs a downloaded installer without `Authenticode.Verify`.
- A History entry that carries a command to run.
- A self-test check that changes the owner's real state without restoring it (use `ContextMenuService.ReadState`, scratch keys and in-memory fakes).
- Any secret, private key or licence token in the repository. `tools/keys/` is git-ignored.
- Telemetry or network calls other than App Installer downloads and user-clicked links.

## 6. Definition of done

- [ ] `./build.ps1 -Task Test` passes with 0 warnings.
- [ ] Manual checks in §2 done for the changed areas.
- [ ] Version identical in every place listed in §4.
- [ ] Docs in `docs/` updated in the same change; `CHANGELOG.md` entry added.
- [ ] Release records written with real size and SHA-256.
- [ ] Project notes updated.

Release hardening, not yet done in 0.2.7:

- [ ] Authenticode-sign the installer and the app; verify with `signtool verify /pa /all`.
- [ ] Decide whether to keep the licence and PRO placeholder code.

## 7. Release folder and checksums

| File | Location | How the checksum is made |
|---|---|---|
| `AtomToolbox-Setup.exe` | `publish/` (git-ignored); attach it to the GitHub release and keep a copy in the release archive | `Get-FileHash publish\AtomToolbox-Setup.exe -Algorithm SHA256` |

The installer has no version resource (file version `0.0.0.0`). Its version comes from the
`Version` constant in `installer/AtomToolboxSetup.cs`.

## 8. Credentials and rotation

The only credential is the RSA key pair for licence tokens.

1. Generate a pair: `dotnet run --project tools/Atom.LicenseIssuer -- generate --public <file> --private <file>`.
2. Keep the private key outside the repository or in the git-ignored `tools/keys/`. Never commit it.
3. Replace `src/AtomToolbox/Atom.Toolbox.Infrastructure/Catalog/license-public.pem` with the new public key and rebuild.
4. Old tokens stop working after rotation. Re-issue them with `issue --private <file> --licensee <name> --tier pro --expires <yyyy-MM-dd>`.

## 9. Troubleshooting

| Symptom | Cause | Fix |
|---|---|---|
| CHECK STATE takes longer on the Windows page | 64 tweaks run a PowerShell check (4 at a time) | Expected; about 22 s for all 234 tweaks |
| Turning off "disable sechealth" fails with "Could not open service" | `SecurityHealthService` is missing (some custom Windows builds) | Expected; nothing to start |
| A service tweak fails with "did not reach the expected state within 20 s" or "stopped right after starting" | The service cannot start (disabled dependency, removed component) | Check the service in `services.msc` and the System event log |
| A repair shows "Not fixed: … is Stopped" | The repair ran but its main service still does not run | Restart Windows and run the repair again |
| App Installer shows "installer not verified" | Download is unsigned or its signature is broken | Choose No unless you trust the file and the URL |
| History "This entry has no revert data" | Entry from 0.2.6 without a page id (for example an old context-menu entry), or a 0.2.6 `cmd:` entry | Toggle the item on its own page |
| Settings → "Clear saved toggle state" shows everything OFF but Windows is unchanged | It clears saved state only, by design | Run CHECK STATE on each page to re-read the real state |
| A user reports "AtomToolBox could not start" | 0.2.6: `%LOCALAPPDATA%\AtomToolBox` could not be created; 0.2.7: catalog invalid or other startup error | Read `app.log`; on 0.2.6, check folder permissions or set `ATOM_DATA_ROOT` |
| A test build cannot write files, or shows "could not start", only when started as `AtomToolbox.exe` from a test runner | The runner starts new `.exe` files with a restricted token | Run `dotnet AtomToolbox.dll` instead |
| Header shows `INTEGRITY_WARN` | `tweaks.json` hash differs from `catalog.sha256`, or a debugger is attached | Recompute the hash (§4) |
| `-Task Setup` fails with "7-Zip was not found" | 7-Zip missing | Install 7-Zip |

Logs: `%LOCALAPPDATA%\AtomToolBox\logs\app.log`

## 10. Screenshots and release checklist

| Screenshot | Shows |
|---|---|
| `screenshots/01-dashboard-dark.png` | Dashboard, Dark theme |
| `screenshots/02-power-plans-dark.png` | Power Plans, Dark theme |
| `screenshots/03-settings-light.png` | Settings, Light theme |

There is no current screenshot of the Fixes & Repairs page. `artifacts/fixes-page.png` shows an older 7-repair version.

- [ ] Version updated everywhere
- [ ] Tests pass
- [ ] Release file built, size and SHA-256 recorded
- [ ] Release records written
- [ ] Project notes updated
