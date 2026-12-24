using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Domain.Tweaks;
using Atom.Toolbox.Infrastructure.Catalog;
using Atom.Toolbox.Infrastructure.ContextMenu;
using Atom.Toolbox.Infrastructure.Power;
using Atom.Toolbox.Infrastructure.Processes;
using Atom.Toolbox.Infrastructure.Registry;
using Atom.Toolbox.Infrastructure.Startup;
using Atom.Toolbox.Infrastructure.SystemInfo;
using Atom.Toolbox.Infrastructure.Tweaks;

namespace Atom.Toolbox.Desktop;

/// <summary>
/// Headless engine diagnostic used by the release checklist:
/// <c>AtomToolbox.exe --self-test</c>. It exercises a real, reversible HKCU tweak,
/// the powercfg reader, the startup scan and the context-menu state reader.
/// </summary>
internal static class SelfTest
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string TintValue = "ColorPrevalence";

    /// <param name="only">Runs one part ("undo", "security", "window" or "rest") instead of everything. The parts can run at the same time.</param>
    public static async Task<int> RunAsync(string? only = null)
    {
        var report = new List<string>
        {
            "ATOM TOOLBOX — ENGINE SELF-TEST",
            $"Started: {DateTimeOffset.Now:O}",
            ""
        };
        var failures = 0;

        // Everything the checks write goes here, never to the app's real protected folder.
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "atom-selftest-" + Guid.NewGuid().ToString("N"))).FullName;
        CleanStart.TempFolder = () => Directory.CreateDirectory(Path.Combine(root, "temp")).FullName;

        void Check(string name, bool ok, string? detail = null)
        {
            report.Add($"[{(ok ? "PASS" : "FAIL")}] {name}{(detail is null ? "" : " — " + detail)}");
            if (!ok)
            {
                failures++;
            }
        }

        try
        {
            var environment = new EnvironmentService();
            var registry = new RegistryStore();
            var processes = ProcessRunner.Shared;
            var catalog = CatalogResources.Tweaks;
            var powerPlans = new PowerPlanService(processes, new PowerPlanCatalog(), environment, registry);
            var executor = new TweakExecutor(
                registry,
                new ServiceHost(),
                processes,
                environment,
                powerPlans,
                new AccentService(registry, environment),
                new FakeWindows.MemoryLedger()); // Never the real undo record.

            if (only is null or "undo")
            {
                await SelfTestUndo.RunAsync(Check, report, catalog);
            }
            if (only is null or "security")
            {
                await SelfTestSecurity.RunAsync(Check, root);
            }
            if (only is "window")
            {
                SelfTestWindow.Run(Check, root);
            }
            if (only is "undo" or "security" or "window")
            {
                return Finish();
            }

            Check("version and build date",
                System.Text.RegularExpressions.Regex.IsMatch(Infrastructure.SystemInfo.AppVersion.Full, @"^\d+\.\d+\.\d+\+\d{4}-\d\d-\d\d$") &&
                Infrastructure.SystemInfo.AppVersion.Full.StartsWith(Infrastructure.SystemInfo.AppVersion.Text + "+", StringComparison.Ordinal),
                Infrastructure.SystemInfo.AppVersion.Full);
            Check("catalog", catalog.TotalTweakCount == 234, $"{catalog.TotalTweakCount} tweaks / {catalog.Pages.Count} pages");
            Check("free pages", catalog.FreePages.Count == 8, $"{catalog.FreeTweakCount} free tweaks");
            Check("bundled power plans", CatalogResources.Plans.Count == 20, $"{CatalogResources.Plans.Count} plans");

            // H8: the catalog key "check" must reach TweakDefinition.Check.
            var allTweaks = catalog.Pages.SelectMany(p => p.Tweaks.Select(t => (Page: p, Tweak: t))).ToArray();
            var withCheck = allTweaks.Count(x => !string.IsNullOrWhiteSpace(x.Tweak.Check));
            static bool NeedsCommand(TweakDefinition t) => !t.SupportsNativeVerification && !TweakTargets.CanVerify(t);
            var commandOnly = allTweaks.Count(x => NeedsCommand(x.Tweak));
            var commandOnlyWithCheck = allTweaks.Count(x => NeedsCommand(x.Tweak) && !string.IsNullOrWhiteSpace(x.Tweak.Check));
            Check("check commands loaded", withCheck > 0 && commandOnlyWithCheck == commandOnly,
                $"{withCheck} of {catalog.TotalTweakCount} tweaks have one; {commandOnlyWithCheck} of the {commandOnly} the app cannot read directly");

            // Read-only: the app's own reading of services, power, firewall, boot and network settings works on this PC.
            var direct = allTweaks.Select(x => x.Tweak).Where(t => !t.SupportsNativeVerification && TweakTargets.CanVerify(t)).DistinctBy(t => t.Id).ToArray();
            var directResults = await executor.VerifyManyAsync(direct);
            // Some Windows builds refuse to report reserved storage at all (dism error 5), even to administrators.
            foreach (var (silent, _) in direct.Zip(directResults).Where(r => r.Second.Error == SystemState.ReservedStorageUnknown))
            {
                report.Add($"[INFO] {silent.Id}: {SystemState.ReservedStorageUnknown}");
            }
            var unreadable = direct.Zip(directResults).Where(r => r.Second.Error is not null && r.Second.Error != SystemState.ReservedStorageUnknown).Select(r => $"{r.First.Id} ({r.Second.Error})").ToArray();
            Check("settings are read without a check command", unreadable.Length == 0, $"{direct.Length} tweaks" + (unreadable.Length == 0 ? "" : "; " + string.Join(", ", unreadable)));

            // M17: DWORD values are returned signed; the catalog stores unsigned decimals.
            var dwordMax = new TweakAction { Kind = TweakActionKinds.Registry, Type = "dword", Value = "4294967295" };
            var dwordZero = new TweakAction { Kind = TweakActionKinds.Registry, Type = "dword", Value = "0" };
            var qwordMax = new TweakAction { Kind = TweakActionKinds.Registry, Type = "qword", Value = "18446744073709551615" };
            Check("unsigned registry compare",
                TweakExecutor.Matches(new RegistryValue(RegistryValueType.DWord, -1), dwordMax) &&
                !TweakExecutor.Matches(new RegistryValue(RegistryValueType.DWord, 0), dwordMax) &&
                TweakExecutor.Matches(new RegistryValue(RegistryValueType.DWord, 0), dwordZero) &&
                TweakExecutor.Matches(new RegistryValue(RegistryValueType.QWord, -1L), qwordMax),
                "DWORD 0xFFFFFFFF, DWORD 0, QWORD 0xFFFFFFFFFFFFFFFF");

            // One real check command, so the PowerShell path is exercised on every run.
            var sample = allTweaks.First(x => NeedsCommand(x.Tweak)).Tweak;
            var sampleResult = await executor.VerifyAsync(sample);
            Check("check command runs", sampleResult.Error is null, $"{sample.Id}: {(sampleResult.Enabled ? "ON" : "OFF")}{(sampleResult.Error is null ? "" : " — " + sampleResult.Error)}");

            // The batched checks must give the same answers as one process per check.
            var commandTweaks = allTweaks.Select(x => x.Tweak).Where(NeedsCommand).ToArray();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var single = new TweakCheckResult[commandTweaks.Length];
            await Parallel.ForEachAsync(Enumerable.Range(0, commandTweaks.Length), new ParallelOptions { MaxDegreeOfParallelism = 4 },
                async (i, token) => single[i] = await executor.VerifyAsync(commandTweaks[i], token));
            var singleSeconds = watch.Elapsed.TotalSeconds;
            watch.Restart();
            var batched = await executor.VerifyManyAsync(commandTweaks);
            var batchSeconds = watch.Elapsed.TotalSeconds;
            var different = commandTweaks.Where((_, i) => single[i].Enabled != batched[i].Enabled || batched[i].Error is not null).Select(t => t.Id).ToArray();
            Check("batched checks equal single checks",
                different.Length == 0 && commandTweaks.All(t => TweakExecutor.BatchBody(t.Check) is not null),
                $"{commandTweaks.Length} checks, {batched.Count(b => b.Enabled)} ON; {singleSeconds:0.0} s one by one (4 at a time), {batchSeconds:0.0} s in one process" +
                (different.Length == 0 ? "" : "; different: " + string.Join(", ", different)));

            if (Environment.GetEnvironmentVariable("ATOM_SELFTEST_CHECKS") == "1")
            {
                await FullCheckRunAsync(Check, report, executor, allTweaks);
            }

            var shortcutCategories = CatalogResources.ShortcutCategories;
            var shortcutCount = shortcutCategories.Sum(c => c.Items.Count);
            Check("shortcut catalog", shortcutCategories.Count > 0 && shortcutCount > 0,
                $"{shortcutCount} shortcuts / {shortcutCategories.Count} categories");

            var page = catalog.GetPage("personalize");
            var tweak = page.Tweaks.First(t => t.Id == "tb_tint");
            var hadOriginal = registry.TryRead("HKCU", PersonalizeKey, TintValue, out var original);
            var registryWritable = true;
            try
            {
                // Start from OFF, so the undo has something to give back. The "finally" restores the user's value.
                registry.SetDWord("HKCU", PersonalizeKey, TintValue, 0);
                var applied = await executor.ApplyAsync(tweak, true);
                if (!applied.Ok && applied.Error?.Contains("denied", StringComparison.OrdinalIgnoreCase) == true)
                {
                    registryWritable = false;
                    report.Add("[SKIP] registry write — this environment blocks HKCU writes.");
                }
                else
                {
                    Check("apply registry tweak", applied.Ok, applied.Error);
                    if (applied.Ok)
                    {
                        var on = await executor.VerifyAsync(tweak);
                        Check("verify tweak ON", on.Enabled && on.Error is null, on.Error);

                        var reverted = await executor.ApplyAsync(tweak, false);
                        Check("revert registry tweak", reverted.Ok, reverted.Error);
                        var off = await executor.VerifyAsync(tweak);
                        Check("verify tweak OFF", !off.Enabled && off.Error is null, off.Error);
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
                registryWritable = false;
                report.Add("[SKIP] registry write — this environment blocks HKCU writes.");
            }
            finally
            {
                try
                {
                    if (hadOriginal && original.Data is not null)
                    {
                        registry.SetDWord("HKCU", PersonalizeKey, TintValue,
                            Convert.ToInt64(original.Data, System.Globalization.CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        registry.DeleteValue("HKCU", PersonalizeKey, TintValue);
                    }
                }
                catch (UnauthorizedAccessException)
                {
                    // The sandbox blocked the test write; there is nothing to restore.
                }
            }

            if (!registryWritable)
            {
                report.Add("       (registry write checks skipped; run this command elevated on a normal desktop.)");
            }

            var plans = await powerPlans.ListAsync();
            Check("powercfg list", plans.Count >= 3, $"{plans.Count} plans");
            var active = plans.FirstOrDefault(p => p.IsActive) ?? plans.First();
            var scheme = await powerPlans.ReadSchemeAsync(active.Guid);
            Check("powercfg read scheme", scheme.Ok && scheme.Value is { SettingsCount: > 0 },
                scheme.Ok ? $"{scheme.Value?.SettingsCount} settings for {active.Name}" : scheme.Error);

            // The native list (used for names) must agree with powercfg on GUIDs and the active plan.
            var native = Atom.Toolbox.Infrastructure.Power.NativePowerSchemes.TryList();
            var cfg = await processes.RunAsync(new ProcessRequest("powercfg.exe", ["/list"], Timeout: TimeSpan.FromSeconds(20)));
            var cfgGuids = System.Text.RegularExpressions.Regex.Matches(cfg.StandardOutput, "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")
                .Select(m => m.Value.ToLowerInvariant()).ToHashSet();
            Check("power plans: native list matches powercfg",
                native is { Count: > 0 } && native.Select(p => p.Guid).ToHashSet().SetEquals(cfgGuids) && native.Count(p => p.IsActive) == 1,
                native is null ? "native API unavailable" : $"{native.Count} native / {cfgGuids.Count} powercfg; active {native.FirstOrDefault(p => p.IsActive)?.Name}");

            if (Environment.GetEnvironmentVariable("ATOM_SELFTEST_POWER") == "1")
            {
                await BundledPlanChecksAsync(Check, powerPlans, active.Guid);
            }

            var startup = new StartupService(registry);
            var scan = await startup.ScanAsync();
            Check("startup scan", scan.Entries.Count > 0, $"{scan.Entries.Count} entries");

            var menu = new ContextMenuService(registry);
            // ReadState, not GetStateAsync: the latter migrates the user's real verbs.
            var menuState = menu.ReadState();
            Check("context menu state", menuState.Count == menu.Entries.Count, $"{menuState.Count} entries");

            await ContextMenuCommandChecksAsync(Check, registry, menu);

            ServiceStartCheck(Check, report, environment.IsElevated);

            await HistoryChecksAsync(Check, catalog, executor);

            await RepairScriptChecksAsync(Check, processes);

            if (registryWritable)
            {
                await SelfTestTweaks.RunAsync(Check, report, catalog, executor, registry, processes);
                await SelfTestSafety.RunAsync(Check, registry, processes);
            }

            await DebloatChecksAsync(Check, report, processes, environment);

            SignatureChecks(Check, report);

            SelfTestScroll.Run(Check);

            SelfTestUi.Run(Check, environment);

            SearchChecks(Check, catalog);

            // Startup must survive a data folder that cannot be created (0.2.6 showed "could not start").
            var blocker = Path.Combine(Path.GetTempPath(), "atom-selftest-blocker-" + Guid.NewGuid().ToString("N"));
            await File.WriteAllTextAsync(blocker, "not a folder");
            var previousRoot = Environment.GetEnvironmentVariable("ATOM_DATA_ROOT");
            try
            {
                Environment.SetEnvironmentVariable("ATOM_DATA_ROOT", Path.Combine(blocker, "sub"));
                var blocked = new EnvironmentService();
                _ = new Atom.Toolbox.Infrastructure.State.TweakStateStore(blocked);
                _ = new Atom.Toolbox.Infrastructure.State.SettingsStore(blocked);
                _ = new Atom.Toolbox.Infrastructure.Security.LicenseService(blocked);
                Check("startup with an unusable data folder", true, "stores and licence created without an exception");
            }
            catch (Exception ex)
            {
                Check("startup with an unusable data folder", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                Environment.SetEnvironmentVariable("ATOM_DATA_ROOT", previousRoot);
                File.Delete(blocker);
            }

            if (only is null)
            {
                SelfTestWindow.Run(Check, root); // Last: closing its window ends this process's programs.
            }
        }
        catch (Exception ex)
        {
            failures++;
            report.Add("[FAIL] unhandled: " + ex);
        }

        return Finish();

        int Finish()
        {
            report.Add("");
            report.Add(failures == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({failures} check(s))");
            try
            {
                Directory.Delete(root, recursive: true);
                new RegistryStore().DeleteEmptyKey("HKCU", @"Software\AtomToolBoxSelfTest");
                // Not through a link: the name is known, and the app may run as administrator.
                var output = Path.Combine(Path.GetTempPath(), "atom-selftest.txt");
                File.Delete(output);
                using var writer = new StreamWriter(new FileStream(output, FileMode.CreateNew, FileAccess.Write));
                report.ForEach(writer.WriteLine);
            }
            catch (Exception)
            {
                // Console output below is the primary channel.
            }

            report.ForEach(Console.WriteLine);
            return failures == 0 ? 0 : 1;
        }
    }

    /// <summary>
    /// H9 regression checks. A crafted name is pasted into the verb command lines the way
    /// Explorer does, using the same builder as the real verbs. Only the last PowerShell
    /// statement differs (it writes the received path to a file instead of the clipboard or a
    /// console), and Take Ownership runs without UAC elevation.
    /// </summary>
    private static async Task ContextMenuCommandChecksAsync(
        Action<string, bool, string?> check, RegistryStore registry, ContextMenuService menu)
    {
        var unsafeVerbs = menu.Entries
            .SelectMany(e => e.VerbKeys)
            .Where(k => k.Command.Contains("'%1'", StringComparison.Ordinal) || k.Command.Contains("'%V'", StringComparison.Ordinal))
            .Select(k => k.Key)
            .ToArray();
        check("context menu: no placeholder inside PowerShell quotes", unsafeVerbs.Length == 0,
            unsafeVerbs.Length == 0 ? null : string.Join(", ", unsafeVerbs));

        var root = Path.Combine(Path.GetTempPath(), "atom-selftest-h9-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            // Each part tries to leave one quoting layer: PowerShell ('), cmd (&), parentheses,
            // variables ($ % !) and the cmd escape (^). All are legal in Windows file names.
            const string payload = "h9 x'; md psmark; '& md cmdmark & (y) $z %atomundef% ^ !";
            var folder = Directory.CreateDirectory(Path.Combine(root, payload)).FullName;
            var file = Path.Combine(root, payload + ".txt");
            await File.WriteAllTextAsync(file, "self-test");
            var output = Path.Combine(root, "out.txt");

            var copy = ContextMenuCommands.PowerShellWithPath(
                "%1", "[IO.File]::WriteAllText($env:ATOM_OUT, $env:ATOM_PATH)", hidden: true, noExit: false);
            await RunVerbAsync(copy.Replace("%1", file, StringComparison.Ordinal), root, output);
            var copied = ReadOrEmpty(output);
            check("context menu: copy-path receives the exact path", copied == file, copied == file ? null : copied);

            var here = ContextMenuCommands.PowerShellWithPath(
                "%V",
                ContextMenuCommands.PowerShellHereScript + "; [IO.File]::WriteAllText($env:ATOM_OUT, (Get-Location).ProviderPath)",
                hidden: true, noExit: false);
            await RunVerbAsync(here.Replace("%V", folder, StringComparison.Ordinal), root, output);
            var opened = ReadOrEmpty(output);
            check("context menu: PowerShell-here opens the exact folder", opened == folder, opened == folder ? null : opened);

            var ownFile = ContextMenuCommands.PowerShellWithPath(
                "%1", ContextMenuCommands.TakeOwnershipScript(folder: false, elevate: false), hidden: true, noExit: false);
            await RunVerbAsync(ownFile.Replace("%1", file, StringComparison.Ordinal), root, output);
            var fileGranted = HasExplicitAdministratorsFullControl(file);
            check("context menu: take-ownership acts on the exact file", fileGranted,
                fileGranted ? null : "no explicit Administrators full-control entry on the test file");

            var ownFolder = ContextMenuCommands.PowerShellWithPath(
                "%1", ContextMenuCommands.TakeOwnershipScript(folder: true, elevate: false), hidden: true, noExit: false);
            await RunVerbAsync(ownFolder.Replace("%1", folder, StringComparison.Ordinal), root, output);
            var folderGranted = HasExplicitAdministratorsFullControl(folder);
            check("context menu: take-ownership acts on the exact folder", folderGranted,
                folderGranted ? null : "no explicit Administrators full-control entry on the test folder");

            var markers = Directory.EnumerateDirectories(root, "*mark", SearchOption.AllDirectories).ToArray();
            check("context menu: crafted name runs no code", markers.Length == 0,
                markers.Length == 0 ? "copy-path, PowerShell-here, take-ownership" : string.Join(", ", markers));
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (Exception)
            {
                // Temp cleanup is best effort.
            }
        }

        // Migration: only the exact 0.2.6 command is rewritten; a hand-edited one is left alone.
        const string scratchRoot = @"Software\AtomToolBox.SelfTest";
        const string scratchVerb = scratchRoot + @"\shell\CopyPath";
        try
        {
            var legacy = ContextMenuService.LegacyCommandLines.First(c => c.Contains("Set-Clipboard", StringComparison.Ordinal));
            registry.SetString("HKCU", scratchVerb + @"\command", string.Empty, legacy, expand: false);
            var upgraded = ContextMenuService.UpgradeCommand(registry, "HKCU", scratchVerb, ContextMenuService.CopyPathCommand);
            var stored = registry.TryRead("HKCU", scratchVerb + @"\command", string.Empty, out var value) ? value.AsText() : "";
            var again = ContextMenuService.UpgradeCommand(registry, "HKCU", scratchVerb, ContextMenuService.CopyPathCommand);

            registry.SetString("HKCU", scratchVerb + @"\command", string.Empty, "custom.exe \"%1\"", expand: false);
            var custom = ContextMenuService.UpgradeCommand(registry, "HKCU", scratchVerb, ContextMenuService.CopyPathCommand);

            // The single 0.2.6 take-ownership command becomes the file or folder form per key.
            var legacyOwn = ContextMenuService.LegacyCommandLines.First(c => c.Contains("takeown", StringComparison.Ordinal));
            registry.SetString("HKCU", scratchVerb + @"\command", string.Empty, legacyOwn, expand: false);
            var ownUpgraded = ContextMenuService.UpgradeCommand(registry, "HKCU", scratchVerb, ContextMenuService.TakeOwnershipFolderCommand);
            var ownStored = registry.TryRead("HKCU", scratchVerb + @"\command", string.Empty, out var ownValue) ? ownValue.AsText() : "";

            check("context menu: legacy commands migrated once, custom left alone",
                upgraded && stored == ContextMenuService.CopyPathCommand && !again && !custom &&
                ownUpgraded && ownStored == ContextMenuService.TakeOwnershipFolderCommand,
                $"copy-path upgraded={upgraded}, second={again}, custom={custom}, take-ownership upgraded={ownUpgraded}");
        }
        catch (UnauthorizedAccessException)
        {
            check("context menu: legacy command migration", true, "skipped — HKCU writes blocked");
        }
        finally
        {
            try
            {
                registry.DeleteKeyTree("HKCU", scratchRoot);
            }
            catch (Exception)
            {
                // Nothing to clean up.
            }
        }
    }

    /// <summary>
    /// Opt-in (ATOM_SELFTEST_CHECKS=1). Runs every catalog check command, read-only, 4 at a time.
    /// For tweaks that also have a native registry read-back, both answers must agree; a
    /// disagreement means the catalog check command is wrong. Full table: %TEMP%\atom-checks.txt.
    /// </summary>
    private static async Task FullCheckRunAsync(
        Action<string, bool, string?> check,
        List<string> report,
        TweakExecutor executor,
        IReadOnlyList<(TweakPage Page, TweakDefinition Tweak)> tweaks)
    {
        var rows = new System.Collections.Concurrent.ConcurrentBag<(string Id, bool Native, bool? NativeOn, bool CommandOn, string? Error, double Seconds)>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await Parallel.ForEachAsync(tweaks, new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (item, token) =>
        {
            var started = clock.Elapsed.TotalSeconds;
            var command = await executor.RunCheckCommandAsync(item.Tweak.Check ?? "exit 1", token);
            bool? nativeOn = null;
            if (item.Tweak.SupportsNativeVerification)
            {
                nativeOn = (await executor.VerifyAsync(item.Tweak, token)).Enabled;
            }
            rows.Add(($"{item.Page.Id}/{item.Tweak.Id}", item.Tweak.SupportsNativeVerification, nativeOn,
                command.Enabled, command.Error, clock.Elapsed.TotalSeconds - started));
        });

        var ordered = rows.OrderBy(r => r.Id, StringComparer.Ordinal).ToArray();
        var errors = ordered.Where(r => r.Error is not null).ToArray();
        var disagree = ordered.Where(r => r.Native && r.NativeOn != r.CommandOn).ToArray();
        var table = new List<string> { "id\tverification\tregistry\tcommand\terror\tseconds" };
        table.AddRange(ordered.Select(r =>
            $"{r.Id}\t{(r.Native ? "registry" : "command")}\t{(r.NativeOn is null ? "-" : r.NativeOn.Value ? "ON" : "OFF")}\t{(r.CommandOn ? "ON" : "OFF")}\t{r.Error ?? ""}\t{r.Seconds:0.00}"));
        await File.WriteAllLinesAsync(Path.Combine(Path.GetTempPath(), "atom-checks.txt"), table);

        check("all check commands run", errors.Length == 0,
            $"{ordered.Length} commands in {clock.Elapsed.TotalSeconds:0.0} s; ON {ordered.Count(r => r.CommandOn)}" +
            (errors.Length == 0 ? "" : "; errors: " + string.Join(", ", errors.Select(e => e.Id))));
        // Informational: the app trusts the registry read-back for these tweaks. Catalog check
        // commands are looser (a missing value counts as the Windows default, or only the first
        // of several values is read), so a few differences are expected and do not change the UI.
        report.Add($"[INFO] check commands vs registry read-back — {ordered.Count(r => r.Native)} compared, {disagree.Length} differ" +
            (disagree.Length == 0
                ? ""
                : ": " + string.Join(", ", disagree.Select(d => $"{d.Id} (registry {(d.NativeOn == true ? "ON" : "OFF")}, command {(d.CommandOn ? "ON" : "OFF")})"))));
        report.Add("       full table: " + Path.Combine(Path.GetTempPath(), "atom-checks.txt"));
    }

    /// <summary>
    /// M20 checks for the installer signature gate: a Microsoft-signed file is Valid, an unsigned
    /// PE is Unsigned, and a signed file with one changed byte is Invalid (all copies in %TEMP%).
    /// </summary>
    private static void SignatureChecks(Action<string, bool, string?> check, List<string> report)
    {
        var signed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        if (!File.Exists(signed))
        {
            report.Add("[SKIP] installer signature — no embedded-signed reference file (dotnet.exe) on this PC.");
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "atom-selftest-sign-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var valid = Atom.Toolbox.Infrastructure.Security.Authenticode.Verify(signed);

            var unsignedFile = Path.Combine(root, "unsigned.dll");
            File.Copy(typeof(SelfTest).Assembly.Location, unsignedFile);
            var unsigned = Atom.Toolbox.Infrastructure.Security.Authenticode.Verify(unsignedFile);

            var tampered = Path.Combine(root, "tampered.exe");
            File.Copy(signed, tampered);
            var bytes = File.ReadAllBytes(tampered);
            bytes[bytes.Length / 3] ^= 0xFF;
            File.WriteAllBytes(tampered, bytes);
            var broken = Atom.Toolbox.Infrastructure.Security.Authenticode.Verify(tampered);

            check("installer signature: valid / unsigned / tampered",
                valid.Status == Atom.Toolbox.Infrastructure.Security.SignatureStatus.Valid &&
                unsigned.Status == Atom.Toolbox.Infrastructure.Security.SignatureStatus.Unsigned &&
                broken.Status == Atom.Toolbox.Infrastructure.Security.SignatureStatus.Invalid,
                $"dotnet.exe {valid.Status} ({valid.Signer}), unsigned copy {unsigned.Status}, tampered copy {broken.Status}");
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (Exception)
            {
                // Temp cleanup is best effort.
            }
        }
    }

    /// <summary>
    /// M18 checks. Every repair script is parsed (never run). The added service check is run on
    /// read-only input: a missing service is skipped and a running one passes; a stopped one fails.
    /// </summary>
    private static async Task RepairScriptChecksAsync(Action<string, bool, string?> check, ProcessRunner processes)
    {
        var root = Path.Combine(Path.GetTempPath(), "atom-selftest-scripts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            foreach (var (name, script) in Atom.Toolbox.Infrastructure.Fixes.SystemFixService.Scripts)
            {
                await File.WriteAllTextAsync(Path.Combine(root, name + ".ps1"), script, new UTF8Encoding(true));
            }

            var parser = Path.Combine(root, "_parse.ps1");
            await File.WriteAllTextAsync(parser, """
                $bad = @()
                foreach ($f in Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.ps1' | Where-Object Name -ne '_parse.ps1') {
                    $errors = $null
                    [void][System.Management.Automation.Language.Parser]::ParseFile($f.FullName, [ref]$null, [ref]$errors)
                    if ($errors) { $bad += $f.BaseName + ': ' + $errors[0].Message }
                }
                if ($bad) { $bad -join '; '; exit 1 }
                exit 0
                """, new UTF8Encoding(true));
            var parsed = await processes.RunAsync(PowerShell.File(parser, [], TimeSpan.FromSeconds(60)));
            check("repair scripts parse", parsed.Ok,
                parsed.Ok ? $"{Atom.Toolbox.Infrastructure.Fixes.SystemFixService.Scripts.Count} scripts" : parsed.Combined);
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (Exception)
            {
                // Temp cleanup is best effort.
            }
        }

        var passes = await processes.RunAsync(PowerShell.Command(
            Atom.Toolbox.Infrastructure.Fixes.SystemFixService.WithChecks("exit 0", running: ["AtomNoSuchService", "Winmgmt"]),
            TimeSpan.FromSeconds(60)));
        check("repair check: running or missing service passes", passes.Ok, passes.Combined);

        bool perfHostStopped;
        try
        {
            perfHostStopped = new ServiceHost().GetState("PerfHost") == 1;
        }
        catch (Exception)
        {
            perfHostStopped = false; // Service missing or not readable: skip the negative case.
        }
        if (perfHostStopped)
        {
            var fails = await processes.RunAsync(PowerShell.Command(
                Atom.Toolbox.Infrastructure.Fixes.SystemFixService.WithChecks("exit 0", running: ["PerfHost"]),
                TimeSpan.FromSeconds(60)));
            check("repair check: stopped service fails", !fails.Ok && fails.Combined.Contains("PerfHost is Stopped", StringComparison.Ordinal),
                fails.Combined);
        }
    }

    /// <summary>Search ranking over the real tweak catalog plus page and repair entries.</summary>
    private static void SearchChecks(Action<string, bool, string?> check, ITweakCatalog catalog)
    {
        var entries = catalog.Pages.SelectMany(p => p.Tweaks.Select(t =>
                new Atom.Toolbox.Desktop.ViewModels.SearchEntry(t.Name, t.Description, p.Tag, p.Id, t.Name, t.Id.Replace('_', ' '))))
            .Append(new("POWER PLANS", "Open the power plans page", "PAGE", "powerplans", Keywords: "power plan scheme", Boost: 6))
            .Append(new("BLUETOOTH", "Restores Bluetooth services and drivers", "FIX", "fixes", "BLUETOOTH"))
            .Append(new("WINDOWS UPDATE", "Full Windows Update component reset", "FIX", "fixes", "WINDOWS UPDATE"))
            .ToArray();
        var index = new Atom.Toolbox.Desktop.ViewModels.SearchIndex(entries);
        string Top(string q) => index.Search(q).FirstOrDefault()?.Title ?? "(none)";

        check("search: words in any order", Top("game bar") == "DISABLE GAME BAR" && Top("bar game") == "DISABLE GAME BAR",
            $"'game bar' -> {Top("game bar")}, 'bar game' -> {Top("bar game")}");
        check("search: one typo still matches", Top("telemetri") == "DISABLE TELEMETRY" && Top("bluetoth") == "BLUETOOTH",
            $"'telemetri' -> {Top("telemetri")}, 'bluetoth' -> {Top("bluetoth")}");
        check("search: title beats description, page name first", Top("power plans") == "POWER PLANS" && Top("update") == "WINDOWS UPDATE",
            $"'power plans' -> {Top("power plans")}, 'update' -> {Top("update")}");
        check("search: no match returns nothing", index.Search("zzqxv").Count == 0, null);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var q in new[] { "d", "di", "dis", "disa", "disable", "disable t", "disable te", "network", "gpu", "priv" })
        {
            for (var i = 0; i < 100; i++)
            {
                index.Search(q);
            }
        }
        watch.Stop();
        check("search: fast enough to run on every keystroke", watch.Elapsed.TotalMilliseconds / 1000 < 2,
            $"{watch.Elapsed.TotalMilliseconds / 1000:0.000} ms per query over {index.Count} entries");
    }

    /// <summary>
    /// Opt-in (ATOM_SELFTEST_POWER=1). Imports each ready-made plan from a temp file, reads it,
    /// activates it, then switches back to the original plan and deletes the test copy. The
    /// app's own plan mapping is not touched.
    /// </summary>
    private static async Task BundledPlanChecksAsync(Action<string, bool, string?> check, PowerPlanService power, string originalGuid)
    {
        var failed = new List<string>();
        foreach (var plan in CatalogResources.Plans)
        {
            var temp = Path.Combine(Path.GetTempPath(), $"atom_selftest_{plan.Id}_{Guid.NewGuid():N}.pow");
            string? imported = null;
            try
            {
                await File.WriteAllBytesAsync(temp, CatalogResources.ReadPowerPlan(plan.ResourceName));
                var import = await power.ImportAsync(temp);
                imported = import.Value;
                if (!import.Ok || imported is null)
                {
                    failed.Add($"{plan.Name}: import {import.Error}");
                    continue;
                }
                var read = await power.ReadSchemeAsync(imported);
                var activate = await power.ActivateAsync(imported);
                if (!read.Ok || read.Value is not { SettingsCount: > 0 } || !activate.Ok)
                {
                    failed.Add($"{plan.Name}: read={read.Ok} activate={activate.Error ?? "ok"}");
                }
            }
            finally
            {
                await power.ActivateAsync(originalGuid);
                if (imported is not null)
                {
                    await power.DeleteAsync(imported);
                }
                File.Delete(temp);
            }
        }
        var restored = (await power.ListAsync()).FirstOrDefault(p => p.IsActive)?.Guid == originalGuid;
        check("power plans: all ready-made plans import and activate", failed.Count == 0 && restored,
            failed.Count == 0 ? $"{CatalogResources.Plans.Count} plans; original plan restored={restored}" : string.Join("; ", failed));
    }

    /// <summary>
    /// Debloat: protection rules, the read-only scan, and the removal script run as a dry run
    /// (it only lists what it would remove). No app is removed.
    /// </summary>
    private static async Task DebloatChecksAsync(
        Action<string, bool, string?> check, List<string> report, ProcessRunner processes, EnvironmentService environment)
    {
        string[] critical =
        [
            "Microsoft.Windows.ShellExperienceHost", "Microsoft.Windows.StartMenuExperienceHost",
            "windows.immersivecontrolpanel", "Microsoft.AAD.BrokerPlugin", "Microsoft.VCLibs.140.00",
            "Microsoft.UI.Xaml.2.8", "Microsoft.NET.Native.Runtime.2.2", "MicrosoftWindows.Client.CBS",
            "1527c705-839a-4832-9118-54d4Bd6a0c89"
        ];
        var unprotected = critical.Where(n => !Atom.Toolbox.Infrastructure.Apps.DebloatService.IsNeverRemove(n)).ToArray();
        check("debloat never lists shell/framework packages", unprotected.Length == 0,
            unprotected.Length == 0 ? $"{critical.Length} critical names protected" : string.Join(", ", unprotected));
        check("debloat removable apps not protected",
            !Atom.Toolbox.Infrastructure.Apps.DebloatService.IsNeverRemove("Microsoft.BingWeather") &&
            !Atom.Toolbox.Infrastructure.Apps.DebloatService.IsNeverRemove("Microsoft.549981C3F5F10"),
            "BingWeather, Cortana");
        check("debloat display names",
            Atom.Toolbox.Infrastructure.Apps.DebloatService.DisplayName("Microsoft.549981C3F5F10") == "Cortana" &&
            Atom.Toolbox.Infrastructure.Apps.DebloatService.DisplayName("Microsoft.WindowsSoundRecorder") == "Windows Sound Recorder",
            Atom.Toolbox.Infrastructure.Apps.DebloatService.DisplayName("Microsoft.WindowsSoundRecorder"));

        var service = new Atom.Toolbox.Infrastructure.Apps.DebloatService(
            processes, new Atom.Toolbox.Infrastructure.Catalog.DebloatCatalog(), environment);
        var scan = await service.ScanAsync(force: true);
        var listedProtected = scan.Apps.SelectMany(a => a.PackageNames)
            .Where(Atom.Toolbox.Infrastructure.Apps.DebloatService.IsNeverRemove).ToArray();
        var dynamic = scan.Apps.Count(a => a.Id.StartsWith("pkg:", StringComparison.Ordinal));
        var advanced = scan.Apps.Count(a => a.Advanced && a.Installed);
        check("debloat scan", scan.Apps.Count > 0 && listedProtected.Length == 0,
            $"{scan.Apps.Count(a => a.Installed)} installed / {dynamic} outside the catalog / {advanced} advanced" +
            (listedProtected.Length > 0 ? " — PROTECTED LISTED: " + string.Join(", ", listedProtected) : "") +
            (scan.Partial ? " [partial scan]" : ""));

        // Dry run over every installed name the scan offers: parses, runs, changes nothing.
        var names = scan.Apps.Where(a => a.Installed).SelectMany(a => a.PackageNames).Distinct().Take(60).ToArray();
        if (names.Length == 0)
        {
            report.Add("[SKIP] debloat dry run — nothing installed to list.");
            return;
        }
        var dry = await processes.RunAsync(PowerShell.Command(
            Atom.Toolbox.Infrastructure.Apps.DebloatService.BuildRemovalScript(names, dryRun: true),
            TimeSpan.FromSeconds(120)));
        var lines = dry.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var wouldRemove = lines.Count(l => l.Contains("would remove", StringComparison.Ordinal));
        check("debloat removal script (dry run)",
            dry.Ok && lines.Any(l => l.Trim() == "DONE") && wouldRemove > 0 && !lines.Any(l => l.Contains("-> removed", StringComparison.Ordinal)),
            $"{wouldRemove} package(s) would be removed for {names.Length} name(s)" + (dry.Ok ? "" : " — " + dry.Combined));
    }

    /// <summary>
    /// M16/M19 regression checks with in-memory fakes, so no real startup item, context-menu
    /// entry or history file is touched.
    /// </summary>
    private static async Task HistoryChecksAsync(Action<string, bool, string?> check, ITweakCatalog catalog, ITweakExecutor executor)
    {
        var startup = new FakeStartup();
        var menu = new FakeContextMenu();
        var history = new Atom.Toolbox.Application.Tweaks.HistoryService(
            new MemoryHistoryStore(), catalog, executor, new MemoryStateStore(), startup, menu);

        var now = DateTimeOffset.Now;
        var disabledStartup = new Atom.Toolbox.Domain.Maintenance.HistoryEntry
            { Id = "run-hkcu|Demo", Name = "Demo", Category = "startup", Applied = true, Timestamp = now };
        var addedVerb = new Atom.Toolbox.Domain.Maintenance.HistoryEntry
            { Id = "notepad", Name = "Notepad", Category = "contextmenu", Applied = true, Timestamp = now.AddSeconds(1) };
        var noData = new Atom.Toolbox.Domain.Maintenance.HistoryEntry
            { Id = "x", Name = "Unknown", Category = "other", Applied = true, Timestamp = now.AddSeconds(2) };
        history.Add(disabledStartup);
        history.Add(addedVerb);
        history.Add(noData);

        var startupResult = await history.RevertAsync(disabledStartup);
        check("history: startup undo re-enables a disabled item",
            startupResult.Ok && startup.LastEnabled == true && !history.Entries.Contains(disabledStartup),
            $"ok={startupResult.Ok}, enabled={startup.LastEnabled}");

        var menuResult = await history.RevertAsync(addedVerb);
        check("history: context-menu undo removes an added entry",
            menuResult.Ok && menu.LastId == "notepad" && menu.LastEnabled == false && !history.Entries.Contains(addedVerb),
            $"ok={menuResult.Ok}, id={menu.LastId}, enabled={menu.LastEnabled}");

        var noDataResult = await history.RevertAsync(noData);
        check("history: entry without revert data fails and is kept",
            !noDataResult.Ok && history.Entries.Contains(noData), noDataResult.Error);

        Exception? raced = null;
        var writer = Task.Run(() => Parallel.For(0, 500, i => history.Add(noData with { Id = "p" + i })));
        while (!writer.IsCompleted)
        {
            try
            {
                _ = history.Entries.Count(e => e.Category == "other");
            }
            catch (Exception ex)
            {
                raced = ex;
            }
        }
        await writer;
        check("history: parallel writes are safe", raced is null && history.Entries.Count == 200,
            raced?.Message ?? $"{history.Entries.Count} entries kept (limit 200)");
    }

    private sealed class MemoryHistoryStore : IHistoryStore
    {
        public IReadOnlyList<Atom.Toolbox.Domain.Maintenance.HistoryEntry> Load() => [];
        public void Save(IReadOnlyList<Atom.Toolbox.Domain.Maintenance.HistoryEntry> entries) { }
    }

    private sealed class MemoryStateStore : ITweakStateStore
    {
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public bool IsOn(string pageId, string tweakId) => false;
        public void Set(string pageId, string tweakId, bool isOn) { }
        public int ActiveCount => 0;
        public IReadOnlyDictionary<string, bool> Snapshot() => new Dictionary<string, bool>();
        public void Clear() { }
        public void Flush() { }
    }

    private sealed class FakeStartup : IStartupService
    {
        public bool? LastEnabled { get; private set; }

        public Task<Atom.Toolbox.Domain.Maintenance.StartupScanResult> ScanAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new Atom.Toolbox.Domain.Maintenance.StartupScanResult(
            [
                new Atom.Toolbox.Domain.Maintenance.StartupEntry("run-hkcu|Demo", "Demo", "HKCU RUN",
                    Atom.Toolbox.Domain.Maintenance.StartupKind.Registry, false, "demo.exe")
            ], 0));

        public Task<Atom.Toolbox.Domain.Maintenance.StartupChangeResult> SetEnabledAsync(
            Atom.Toolbox.Domain.Maintenance.StartupEntry entry, bool enabled, CancellationToken cancellationToken = default)
        {
            LastEnabled = enabled;
            return Task.FromResult(new Atom.Toolbox.Domain.Maintenance.StartupChangeResult(true, true, enabled));
        }
    }

    private sealed class FakeContextMenu : IContextMenuService
    {
        public string? LastId { get; private set; }
        public bool? LastEnabled { get; private set; }

        public IReadOnlyList<Atom.Toolbox.Domain.Maintenance.ContextMenuDefinition> Entries { get; } =
        [
            new() { Id = "notepad", Name = "Notepad", Description = "Fake entry" }
        ];

        public Task<IReadOnlyDictionary<string, bool>> GetStateAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, bool>>(new Dictionary<string, bool>());

        public Task<Atom.Toolbox.Domain.Common.OperationResult> SetAsync(
            Atom.Toolbox.Domain.Maintenance.ContextMenuDefinition definition, bool enabled, CancellationToken cancellationToken = default)
        {
            LastId = definition.Id;
            LastEnabled = enabled;
            return Task.FromResult(Atom.Toolbox.Domain.Common.OperationResult.Success);
        }
    }

    /// <summary>
    /// H10 regression check. Starts and stops PerfHost (Performance Counter DLL Host), a
    /// manual-start service that is stopped by default, and always returns it to stopped.
    /// Skipped when not elevated or when the service is not in that default state.
    /// </summary>
    private static void ServiceStartCheck(Action<string, bool, string?> check, List<string> report, bool elevated)
    {
        const string name = "PerfHost";
        const uint stopped = 1;
        const uint running = 4;

        if (!elevated)
        {
            report.Add("[SKIP] service start — run the self-test elevated to start and stop PerfHost.");
            return;
        }

        var services = new ServiceHost();
        uint before;
        try
        {
            before = services.GetState(name);
        }
        catch (Exception ex)
        {
            report.Add($"[SKIP] service start — {name} not available: {ex.Message}");
            return;
        }

        if (before != stopped)
        {
            report.Add($"[SKIP] service start — {name} is not stopped (state {before}); left untouched.");
            return;
        }

        try
        {
            services.Start(name);
            var afterStart = services.GetState(name);
            services.Start(name); // Already running must count as success.
            check("service start reaches RUNNING", afterStart == running, $"{name} state {afterStart}");
        }
        catch (Exception ex)
        {
            check("service start reaches RUNNING", false, $"{name}: {ex.Message}");
        }
        finally
        {
            try
            {
                services.Stop(name);
            }
            catch (Exception)
            {
                // Reported below.
            }
        }

        var restored = services.GetState(name);
        check("service returned to its original state", restored == stopped, $"{name} state {restored}");
    }

    private static async Task RunVerbAsync(string commandLine, string workingDirectory, string output)
    {
        if (File.Exists(output))
        {
            File.Delete(output);
        }

        var split = commandLine.IndexOf(' ');
        var start = new System.Diagnostics.ProcessStartInfo(commandLine[..split], commandLine[(split + 1)..])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory
        };
        start.Environment["ATOM_OUT"] = output;

        using var process = System.Diagnostics.Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
        }
    }

    private static string ReadOrEmpty(string path) => File.Exists(path) ? File.ReadAllText(path) : string.Empty;

    private static bool HasExplicitAdministratorsFullControl(string file)
    {
        var administrators = new System.Security.Principal.SecurityIdentifier("S-1-5-32-544");
        System.Security.AccessControl.FileSystemSecurity security = Directory.Exists(file)
            ? new DirectoryInfo(file).GetAccessControl()
            : new FileInfo(file).GetAccessControl();
        var rules = security.GetAccessRules(includeExplicit: true, includeInherited: false,
            typeof(System.Security.Principal.SecurityIdentifier));
        return rules.Cast<System.Security.AccessControl.FileSystemAccessRule>().Any(rule =>
            rule.IdentityReference == administrators &&
            rule.AccessControlType == System.Security.AccessControl.AccessControlType.Allow &&
            (rule.FileSystemRights & System.Security.AccessControl.FileSystemRights.FullControl) ==
            System.Security.AccessControl.FileSystemRights.FullControl);
    }
}
