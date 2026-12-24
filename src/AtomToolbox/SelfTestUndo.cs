using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Application.Tweaks;
using Atom.Toolbox.Domain.Common;
using Atom.Toolbox.Domain.Maintenance;
using Atom.Toolbox.Domain.Tweaks;
using Atom.Toolbox.Infrastructure.Registry;
using Atom.Toolbox.Infrastructure.Security;
using Atom.Toolbox.Infrastructure.SystemInfo;
using Atom.Toolbox.Infrastructure.Tweaks;

namespace Atom.Toolbox.Desktop;

/// <summary>
/// Undo gives the PC back: every catalog tweak runs against <see cref="FakeWindows"/> from a random
/// starting state, is applied and undone, and the result is compared with the start.
/// </summary>
internal static class SelfTestUndo
{
    public static async Task RunAsync(Action<string, bool, string?> check, List<string> report, ITweakCatalog catalog)
    {
        var all = catalog.Pages.SelectMany(p => p.Tweaks).DistinctBy(t => t.Id).ToArray();
        // Undo also needs a saved state for tweaks without a general undo (msi_mode, disable_remote).
        var tweaks = all.Where(t => t.Revert.Count > 0 || TweakTargets.Of(t.Apply).Count > 0).ToArray();
        await RoundTripAsync(check, report, tweaks);
        await RepeatAsync(check, report, tweaks);
        await EveryStepAsync(check, report, tweaks, crash: false);
        await EveryStepAsync(check, report, tweaks, crash: true);
        await SharedAsync(check, report, tweaks);
        await LaterChangeAsync(check, report, tweaks);
        await RemovedAsync(check, report, tweaks);
        await WithoutRecordAsync(check, report, tweaks);
        await TamperedAsync(check, tweaks);
        await ServiceAsync(check, catalog);
        RealFile(check, report);
        CatalogChecks(check, report, catalog);
    }

    private static TweakExecutor Executor(FakeWindows windows) => new(
        windows.Registry, windows.Services, windows.Processes, windows.Environment, windows.Plans, windows.Accent, windows.Ledger, windows.PowerReader);

    /// <summary>All settings the tweak changes were already as wanted, so its undo changes nothing and says so.</summary>
    private static bool AlreadySet(OperationResult result) => result.Error?.StartsWith("This was already set before", StringComparison.Ordinal) == true;

    private static async Task RoundTripAsync(Action<string, bool, string?> check, List<string> report, IReadOnlyList<TweakDefinition> tweaks)
    {
        var bad = new Dictionary<string, string>();
        var slow = new Dictionary<string, string>();
        var runs = 0;
        foreach (var tweak in tweaks)
        {
            for (var seed = 1; seed <= 6; seed++)
            {
                runs++;
                var windows = RandomStart(tweaks, tweak, seed);
                var before = windows.Snapshot();
                var executor = Executor(windows);
                var saves = windows.Ledger.Saves;
                var on = await executor.ApplyAsync(tweak, true);
                var savesOn = windows.Ledger.Saves - saves;
                var verified = !TweakTargets.CanVerify(tweak) && !tweak.SupportsNativeVerification || (await executor.VerifyAsync(tweak)).Enabled;
                saves = windows.Ledger.Saves;
                var off = await executor.ApplyAsync(tweak, false);
                if (savesOn > 2 || windows.Ledger.Saves - saves > 2)
                {
                    slow.TryAdd(tweak.Id, $"{savesOn} saves for ON, {windows.Ledger.Saves - saves} for OFF");
                }
                var problem = !on.Ok ? "apply: " + on.Error
                    : !verified ? "does not read ON after apply"
                    : !off.Ok && !AlreadySet(off) ? "undo: " + off.Error
                    : FakeWindows.Difference(before, windows.Snapshot()) ??
                      (executor.GetRecord(tweak) != TweakRecord.None ? "the record is still there" : null) ??
                      (windows.Unknown.Count > 0 ? "command the test does not know: " + windows.Unknown[0] : null);
                if (problem is not null)
                {
                    bad.TryAdd(tweak.Id, $"seed {seed}: {problem}");
                }
            }
        }
        Report(check, report, "undo: apply then undo gives back the exact start", bad, $"{tweaks.Count} tweaks, {runs} runs");
        // Each save waits for the disk, so many of them would delay the toggle.
        Report(check, report, "undo: a switch saves its record at most twice", slow, $"{tweaks.Count} tweaks");
    }

    private static async Task RepeatAsync(Action<string, bool, string?> check, List<string> report, IReadOnlyList<TweakDefinition> tweaks)
    {
        var bad = new Dictionary<string, string>();
        foreach (var tweak in tweaks)
        {
            var windows = RandomStart(tweaks, tweak, 7);
            var before = windows.Snapshot();
            await Executor(windows).ApplyAsync(tweak, true);
            await Executor(windows).ApplyAsync(tweak, true);
            var off = await Executor(windows).ApplyAsync(tweak, false);
            if ((!off.Ok && !AlreadySet(off) ? off.Error : FakeWindows.Difference(before, windows.Snapshot())) is { } problem)
            {
                bad.TryAdd(tweak.Id, problem);
            }
        }
        Report(check, report, "undo: applying twice keeps the first saved state", bad, $"{tweaks.Count} tweaks");
    }

    /// <summary>
    /// Every single change (settings and record writes) fails once, or the app dies there and starts
    /// again. The start must come back: by the automatic roll-back, or by switching the tweak off.
    /// </summary>
    private static async Task EveryStepAsync(Action<string, bool, string?> check, List<string> report, IReadOnlyList<TweakDefinition> tweaks, bool crash)
    {
        var bad = new Dictionary<string, string>();
        var runs = 0;
        foreach (var tweak in tweaks)
        {
            foreach (var undoing in new[] { false, true })
            {
                for (var step = 1; ; step++)
                {
                    var windows = RandomStart(tweaks, tweak, 3);
                    var before = windows.Snapshot();
                    if (undoing)
                    {
                        await Executor(windows).ApplyAsync(tweak, true);
                    }
                    windows.ResetSteps();
                    if (crash)
                    {
                        windows.CrashAt = step;
                    }
                    else
                    {
                        windows.FailAt = step;
                    }
                    OperationResult first;
                    try
                    {
                        first = await Executor(windows).ApplyAsync(tweak, !undoing);
                    }
                    catch (FakeWindows.CrashException)
                    {
                        first = OperationResult.Fail("crashed");
                    }
                    if (windows.Steps < (crash ? step + 1 : step))
                    {
                        break; // The tweak has no more steps.
                    }
                    runs++;
                    windows.ResetSteps();

                    // The app starts again and reads the record from disk.
                    var executor = Executor(windows);
                    var record = executor.GetRecord(tweak);
                    var difference = FakeWindows.Difference(before, windows.Snapshot(), ignoreRunning: undoing && !crash);
                    string? problem = null;
                    if (difference is not null && record == TweakRecord.None)
                    {
                        problem = "changed but no record: " + difference;
                    }
                    else if (!crash && !undoing && !first.Ok && difference is not null)
                    {
                        problem = "not rolled back: " + difference;
                    }
                    else if (record != TweakRecord.None)
                    {
                        var off = await executor.ApplyAsync(tweak, false);
                        problem = !off.Ok && !AlreadySet(off) ? "undo: " + off.Error : FakeWindows.Difference(before, windows.Snapshot(), undoing && !crash);
                    }
                    if (problem is not null)
                    {
                        bad.TryAdd(tweak.Id, $"{(undoing ? "undo" : "apply")} step {step}: {problem}");
                    }
                }
            }
        }
        Report(check, report, crash
            ? "undo: a crash after any step can still be undone"
            : "undo: a failure at any step is taken back or can be undone", bad, $"{tweaks.Count} tweaks, {runs} runs");
    }

    private static async Task SharedAsync(Action<string, bool, string?> check, List<string> report, IReadOnlyList<TweakDefinition> tweaks)
    {
        var bad = new Dictionary<string, string>();
        var pairs = 0;
        var touched = tweaks.ToDictionary(t => t.Id, t => TweakTargets.Of(t.Apply).Select(x => x.Pattern.ToLowerInvariant()).ToHashSet());
        for (var i = 0; i < tweaks.Count; i++)
        {
            for (var j = 0; j < tweaks.Count; j++)
            {
                var (a, b) = (tweaks[i], tweaks[j]);
                if (i == j || !touched[a.Id].Overlaps(touched[b.Id]))
                {
                    continue;
                }
                pairs++;
                var both = new TweakDefinition { Id = a.Id + "+" + b.Id, Name = "", Description = "", Apply = [.. a.Apply, .. b.Apply], Revert = [.. a.Revert, .. b.Revert] };
                foreach (var firstOffIsA in new[] { true, false })
                {
                    var windows = RandomStart(tweaks, both, 5);
                    var start = windows.Snapshot();
                    var executor = Executor(windows);
                    await executor.ApplyAsync(a, true);
                    var onlyA = windows.Snapshot();
                    await executor.ApplyAsync(b, true);
                    var firstOff = await executor.ApplyAsync(firstOffIsA ? a : b, false);
                    string? problem = null;
                    if (!firstOffIsA)
                    {
                        problem = FakeWindows.Difference(onlyA, windows.Snapshot());
                    }
                    else if (TweakTargets.CanVerify(b) && !(await executor.VerifyAsync(b)).Enabled)
                    {
                        problem = "the tweak that is still ON was switched off too";
                    }
                    var secondOff = await executor.ApplyAsync(firstOffIsA ? b : a, false);
                    problem ??= new[] { firstOff, secondOff }.FirstOrDefault(r => !r.Ok && !AlreadySet(r))?.Error ??
                                FakeWindows.Difference(start, windows.Snapshot());
                    if (problem is not null)
                    {
                        bad.TryAdd($"{a.Id} then {b.Id}, {(firstOffIsA ? "first" : "second")} off first", problem);
                    }
                }
            }
        }
        Report(check, report, "undo: two tweaks that share a setting, switched off in either order", bad, $"{pairs} ordered pairs");
    }

    /// <summary>A value that something else changed after the tweak is the user's newer choice.</summary>
    private static async Task LaterChangeAsync(Action<string, bool, string?> check, List<string> report, IReadOnlyList<TweakDefinition> tweaks)
    {
        var bad = new Dictionary<string, string>();
        var count = 0;
        foreach (var tweak in tweaks.Where(t => t.SupportsNativeVerification && t.Apply.All(a => a.Kind == TweakActionKinds.Registry && !a.Path!.Contains('*'))))
        {
            count++;
            var windows = RandomStart(tweaks, tweak, 2);
            await Executor(windows).ApplyAsync(tweak, true);
            var action = tweak.Apply[0];
            var newer = new RegistryValue(RegistryValueType.String, "changed by the user");
            windows.Put(action.Hive!, action.Path!, action.Name!, newer);
            await Executor(windows).ApplyAsync(tweak, false);
            if (!windows.Registry.TryRead(action.Hive!, action.Path!, action.Name!, out var now) || now.AsText() != newer.AsText())
            {
                bad.TryAdd(tweak.Id, "the newer value was overwritten");
            }
        }
        Report(check, report, "undo: a value changed later by someone else stays", bad, $"{count} tweaks");
    }

    /// <summary>The power plan or service was removed after the tweak. Switching it off must still work, not fail for ever.</summary>
    private static async Task RemovedAsync(Action<string, bool, string?> check, List<string> report, IReadOnlyList<TweakDefinition> tweaks)
    {
        var bad = new Dictionary<string, string>();
        var count = 0;
        foreach (var tweak in tweaks)
        {
            var targets = TweakTargets.Of(tweak.Apply);
            var plan = targets.Any(t => t.Pattern == "scheme" || t.Pattern.StartsWith("pwr|", StringComparison.Ordinal));
            var service = targets.Where(t => t.Pattern.StartsWith("svc|", StringComparison.Ordinal)).Select(t => t.Pattern[4..]).FirstOrDefault();
            if (!plan && service is null)
            {
                continue;
            }
            count++;
            var windows = RandomStart(tweaks, tweak, 3);
            var first = windows.Scheme;
            await Executor(windows).ApplyAsync(tweak, true);
            if (plan)
            {
                windows.DeletedScheme = first;
                if (windows.Scheme == first)
                {
                    windows.Scheme = "11111111-2222-3333-4444-555555555555";
                }
            }
            if (service is not null)
            {
                windows.Registry.DeleteKeyTree("HKLM", @"SYSTEM\CurrentControlSet\Services\" + service);
            }
            var off = await Executor(windows).ApplyAsync(tweak, false);
            if ((!off.Ok && !AlreadySet(off)) || Executor(windows).GetRecord(tweak) != TweakRecord.None)
            {
                bad.TryAdd(tweak.Id, off.Error ?? "the record is still there");
            }
        }
        Report(check, report, "undo: still works when the power plan or service was removed", bad, $"{count} tweaks");
    }

    /// <summary>State from 0.2.7 or older: the general undo must work, and must not touch what other active tweaks use.</summary>
    private static async Task WithoutRecordAsync(Action<string, bool, string?> check, List<string> report, IReadOnlyList<TweakDefinition> tweaks)
    {
        var bad = new Dictionary<string, string>();
        var count = 0;
        foreach (var tweak in tweaks.Where(t => t.Revert.Count > 0))
        {
            count++;
            var windows = RandomStart(tweaks, tweak, 4);
            await Executor(windows).ApplyAsync(tweak, true);
            windows.Ledger.Text = null;
            var log = new Lines();
            var executor = Executor(windows);
            var off = await executor.ApplyAsync(tweak, false, log);
            // These set what Windows itself uses, so their general undo reads as ON.
            var usual = tweak.Id is "disable_maxstate" or "disable_cooling" or "disable_cstates" or "accent_blue";
            if (!off.Ok)
            {
                bad.TryAdd(tweak.Id, "undo: " + off.Error);
            }
            else if (!log.Text.Contains("No saved copy", StringComparison.Ordinal))
            {
                bad.TryAdd(tweak.Id, "the log does not say that no saved copy exists");
            }
            else if (!usual && (tweak.SupportsNativeVerification || TweakTargets.CanVerify(tweak)) && (await executor.VerifyAsync(tweak)).Enabled)
            {
                bad.TryAdd(tweak.Id, "still ON after the general undo");
            }
            else if (windows.Unknown.Count > 0)
            {
                bad.TryAdd(tweak.Id, "command the test does not know: " + windows.Unknown[0]);
            }
        }

        // disable_hpet, timer_resolution and optimize_games share one boot option.
        var boot = tweaks.Where(t => t.Id is "disable_hpet" or "optimize_games").OrderBy(t => t.Id, StringComparer.Ordinal).ToArray();
        var shared = RandomStart(tweaks, boot[0], 1);
        foreach (var tweak in boot)
        {
            await Executor(shared).ApplyAsync(tweak, true);
        }
        shared.Ledger.Text = null;
        var second = Executor(shared);
        second.ActiveTweaks = () => [boot[1]];
        await second.ApplyAsync(boot[0], false);
        if (!(await second.VerifyAsync(boot[1])).Enabled)
        {
            bad.TryAdd(boot[0].Id, $"undo without a record switched {boot[1].Id} off");
        }
        Report(check, report, "undo: changes from older versions use the general undo and say so", bad, $"{count} tweaks");
    }

    /// <summary>A forged record must not make the elevated app write outside the tweak's own settings.</summary>
    private static async Task TamperedAsync(Action<string, bool, string?> check, IReadOnlyList<TweakDefinition> tweaks)
    {
        var bad = new List<string>();
        string[] forged =
        [
            @"reg|HKLM|SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon|Shell",
            @"reg|HKLM|SYSTEM\CurrentControlSet\Services\Evil|ImagePath",
            "svc|WinDefend", "bcd|useplatformclock", "tcp|rss", "dns|{aaaaaaaa-0000-0000-0000-000000000001}"
        ];
        foreach (var tweak in tweaks)
        {
            var own = TweakTargets.Of(tweak.Apply);
            var windows = RandomStart(tweaks, tweak, 1);
            await Executor(windows).ApplyAsync(tweak, true);
            var foreign = forged.Where(k => !TweakTargets.Covers(own, k, "")).ToArray();
            windows.Ledger.Update(document =>
            {
                foreach (var key in foreign)
                {
                    document.Targets[key] = [new UndoEntry { Tweak = tweak.Id, Before = key.StartsWith("reg|", StringComparison.Ordinal) ? "String:evil.exe" : "yes", Applied = false }];
                }
            });
            await Executor(windows).ApplyAsync(tweak, false);
            if (windows.Snapshot().Any(s => s.Value.Contains("evil", StringComparison.OrdinalIgnoreCase) || s.Key.Contains(@"Services\Evil", StringComparison.OrdinalIgnoreCase)))
            {
                bad.Add(tweak.Id);
            }
        }
        check("undo: a forged record cannot reach settings outside its tweak", bad.Count == 0,
            bad.Count == 0 ? $"{tweaks.Count} tweaks, {forged.Length} forged entries each" : string.Join(", ", bad));
    }

    /// <summary>What the user sees: state on both pages, history, questions, failures.</summary>
    private static async Task ServiceAsync(Action<string, bool, string?> check, ITweakCatalog catalog)
    {
        var states = new States();
        FakeWindows windows = null!;
        TweakService service = null!;
        HistoryService history = null!;
        void Start(string id)
        {
            var all = catalog.Pages.SelectMany(p => p.Tweaks).ToArray();
            windows = RandomStart(all, all.First(t => t.Id == id), 1);
            states = new States();
            var active = Executor(windows);
            history = new HistoryService(new NoHistory(), catalog, active, states, null!, null!);
            service = new TweakService(active, states, history, new OpenLicense(), catalog);
        }
        (TweakPage Page, TweakDefinition Tweak) Find(string page, string id) => (catalog.GetPage(page), catalog.FindTweak(page, id)!);

        Start("disable_firewall");
        var (windowsPage, firewall) = Find("windows", "disable_firewall");
        await service.ToggleAsync(windowsPage, firewall, true);
        check("tweaks: the same tweak on two pages shows the same state",
            states.IsOn("windows", firewall.Id) && states.IsOn("gpu", firewall.Id) && history.Entries.Count == 1, $"{history.Entries.Count} history entry");
        check("tweaks: turning protection off asks first, switching it back does not",
            (await service.QuestionAsync(firewall, true))?.Contains("firewall", StringComparison.OrdinalIgnoreCase) == true &&
            await service.QuestionAsync(firewall, false) is null, null);
        windows.Ledger.Text = null;
        check("tweaks: switching off without a saved state asks first",
            (await service.QuestionAsync(firewall, false))?.Contains("no saved copy", StringComparison.Ordinal) == true &&
            history.Question(history.Entries[0]) is not null, null);

        Start("disable_xbox");
        var (servicesPage, xbox) = Find(catalog.Pages.First(p => p.Tweaks.Any(t => t.Id == "disable_xbox")).Id, "disable_xbox");
        windows.ResetSteps();
        windows.CrashAt = 2;
        await service.ToggleAsync(servicesPage, xbox, true);
        windows.ResetSteps();
        states = new States();
        history = new HistoryService(new NoHistory(), catalog, Executor(windows), states, null!, null!);
        service = new TweakService(Executor(windows), states, history, new OpenLicense(), catalog);
        var recovered = service.RecoverUnfinished();
        check("tweaks: after a crash the half-done tweak is shown as ON and can be undone",
            recovered.Count == 1 && states.IsOn(servicesPage.Id, xbox.Id) && history.Entries.Count == 1 &&
            (await service.ToggleAsync(servicesPage, xbox, false)).Ok && !states.IsOn(servicesPage.Id, xbox.Id),
            string.Join(", ", recovered));
    }

    private static void RealFile(Action<string, bool, string?> check, List<string> report)
    {
        var root = Path.Combine(Path.GetTempPath(), "atom-selftest-undo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var ledger = new UndoLedger(() => root);
            ledger.Update(d => d.Targets["bcd|useplatformclock"] = [new UndoEntry { Tweak = "a", Before = null }]);
            ledger.Update(d => d.Targets["tcp|rss"] = [new UndoEntry { Tweak = "b", Before = "enabled" }]);
            var again = new UndoLedger(() => root).Read(d => d.Targets.Count);
            File.WriteAllText(Path.Combine(root, "undo.json"), "{ broken");
            var backup = new UndoLedger(() => root).Read(d => d.Targets.Count);
            check("undo: the record survives a restart and a damaged file", again == 2 && backup == 1 && File.Exists(Path.Combine(root, "undo.json.damaged")),
                $"{again} settings after a restart, {backup} from the backup");

            // For information only: the time depends on how busy the disk is. The number of saves is checked in the round trip.
            ledger.Update(d => { for (var i = 0; i < 400; i++) d.Targets[$@"reg|HKLM|SOFTWARE\AtomToolBoxSelfTest\{i}|Value"] = [new UndoEntry { Tweak = "t" + i, Before = "dword:1", After = "dword:0" }]; });
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 20; i++)
            {
                ledger.Update(d => d.Targets["bcd|useplatformclock"][0].Applied = i % 2 == 0);
            }
            var perSave = clock.Elapsed.TotalMilliseconds / 20;
            report.Add($"[INFO] undo: one save takes {perSave:0.0} ms with 400 saved settings");

            if (!new EnvironmentService().IsElevated)
            {
                return;
            }
            var folder = Path.Combine(root, "AtomToolBox.Protected");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "undo.json"), "planted");
            var safe = AdminFolder.Ensure(folder);
            var fresh = AdminFolder.CreateNew(root);
            check("protected folder: a prepared folder is not trusted, a new one is closed to normal programs",
                AdminFolder.IsSafe(safe) && !File.Exists(Path.Combine(safe, "undo.json")) && AdminFolder.IsSafe(fresh) && !AdminFolder.IsSafe(root), null);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void CatalogChecks(Action<string, bool, string?> check, List<string> report, ITweakCatalog catalog)
    {
        var all = catalog.Pages.SelectMany(p => p.Tweaks).ToArray();
        check("catalog: tweaks.json matches catalog.sha256", IntegrityService.CatalogMatches(), null);
        var different = all.GroupBy(t => t.Id).Where(g => g.Select(t => System.Text.Json.JsonSerializer.Serialize(new { t.Apply, t.Revert, t.Warning })).Distinct().Count() > 1)
            .Select(g => g.Key).ToArray();
        check("catalog: a tweak on two pages does the same on both", different.Length == 0, string.Join(", ", different));

        string[] protection =
        [
            "disable_firewall", "disable_defender", "disable_sechealth", "disable_mitigations", "disable_spectre_meltdown", "disable_virt", "disable_vbs",
            "disable_memory_integrity", "disable_tpm", "disable_bitlocker", "disable_restore", "disable_storeauto", "disable_store_auto", "debloat_edge", "disable_rdp_warnings"
        ];
        var silent = protection.Where(id => all.Where(t => t.Id == id).DefaultIfEmpty().Any(t => string.IsNullOrWhiteSpace(t?.Warning))).ToArray();
        check("catalog: tweaks that lower protection carry a warning", silent.Length == 0, silent.Length == 0 ? $"{protection.Length} tweaks" : string.Join(", ", silent));
        var stuck = all.Where(t => t.Revert.Count == 0 && string.IsNullOrWhiteSpace(t.UndoNote)).Select(t => t.Id).Distinct().ToArray();
        check("catalog: a tweak without a general undo says why", stuck.Length == 0, string.Join(", ", stuck));
        var badTypes = all.SelectMany(t => t.Apply.Concat(t.Revert)).Count(a => a.Kind is "batch" or "shell");
        check("catalog: no batch or shell actions", badTypes == 0, null);
        report.Add($"       [INFO] {all.Count(t => t.Warning is not null)} tweaks ask before they run.");
    }

    private sealed class Lines : IProgress<string>
    {
        public string Text { get; private set; } = "";
        public void Report(string value) => Text += value + "\n";
    }

    private sealed class States : ITweakStateStore
    {
        private readonly Dictionary<string, bool> _on = [];
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public bool IsOn(string pageId, string tweakId) => _on.GetValueOrDefault(pageId + "/" + tweakId);
        public void Set(string pageId, string tweakId, bool isOn) => _on[pageId + "/" + tweakId] = isOn;
        public int ActiveCount => _on.Count(x => x.Value);
        public IReadOnlyDictionary<string, bool> Snapshot() => _on;
        public void Clear() => _on.Clear();
        public void Flush()
        {
        }
    }

    private sealed class OpenLicense : ILicenseService
    {
        public bool IsPro => false;
        public string TierName => "";
        public bool IsUnlocked(string feature) => true;
        public Task<OperationResult> ActivateAsync(string token, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class NoHistory : IHistoryStore
    {
        public IReadOnlyList<HistoryEntry> Load() => [];
        public void Save(IReadOnlyList<HistoryEntry> entries)
        {
        }
    }

    private static void Report(Action<string, bool, string?> check, List<string> report, string name, Dictionary<string, string> bad, string detail)
    {
        foreach (var (id, problem) in bad.Take(25))
        {
            report.Add($"       {id}: {problem}");
        }
        check(name, bad.Count == 0, detail + (bad.Count == 0 ? "" : $"; {bad.Count} wrong"));
    }

    /// <summary>
    /// A PC on which every value the tweak can touch is missing, already right, set to something
    /// else, or stored with another type.
    /// </summary>
    internal static FakeWindows RandomStart(IReadOnlyList<TweakDefinition> all, TweakDefinition focus, int seed)
    {
        var random = new Random(unchecked(seed * 7919 + focus.Id.Aggregate(17, (h, c) => h * 31 + c)));
        var windows = new FakeWindows();
        foreach (var action in focus.Apply.Concat(focus.Revert))
        {
            if (action.Kind is TweakActionKinds.Registry or TweakActionKinds.RegistryDelete && action.Path is not null)
            {
                foreach (var path in Expand(action.Path))
                {
                    Seed(windows, random, action, path);
                }
            }
            else if (action.Kind == TweakActionKinds.Service)
            {
                var key = @"SYSTEM\CurrentControlSet\Services\" + action.Service;
                if (windows.Registry.KeyExists("HKLM", key))
                {
                    continue;
                }
                windows.Put("HKLM", key, "Start", new RegistryValue(RegistryValueType.DWord, random.Next(2, 5)));
                if (random.Next(2) == 0)
                {
                    windows.Put("HKLM", key, "DelayedAutostart", new RegistryValue(RegistryValueType.DWord, random.Next(2)));
                }
                windows.Running[action.Service!] = random.Next(2) == 0;
            }
        }

        foreach (var scheme in new[] { FakeWindows.Balanced, "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c" })
        {
            foreach (var action in all.SelectMany(t => t.Apply.Concat(t.Revert)).Where(a => a.Kind == TweakActionKinds.PowerCfg && a.Arguments!.Count == 5))
            {
                foreach (var ac in new[] { true, false })
                {
                    windows.Power.TryAdd(FakeWindows.FakePowerKey(scheme, action.Arguments![2], action.Arguments[3], ac), (uint)random.Next(0, 101));
                }
            }
            foreach (var (sub, setting) in new[] { ("SUB_DISK", "DISKIDLE"), ("SUB_VIDEO", "VIDEOIDLE"), ("SUB_SLEEP", "STANDBYIDLE"), ("SUB_SLEEP", "HIBERNATEIDLE") })
            {
                foreach (var ac in new[] { true, false })
                {
                    windows.Power.TryAdd(FakeWindows.FakePowerKey(scheme, sub, setting, ac), (uint)random.Next(0, 90) * 60);
                }
            }
        }
        windows.Scheme = random.Next(3) == 0 ? "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c" : FakeWindows.Balanced;
        windows.Teredo = random.Next(2) == 0 ? "client" : "disabled";
        windows.Reserved = random.Next(2) == 0 ? "enabled" : "disabled";
        foreach (var name in new[] { "rss", "rsc", "ecncapability", "timestamps" })
        {
            windows.Tcp[name] = random.Next(2) == 0 ? "enabled" : "disabled";
        }
        windows.Tcp["autotuninglevel"] = new[] { "normal", "disabled", "restricted" }[random.Next(3)];
        windows.Put("HKLM", @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled", new RegistryValue(RegistryValueType.DWord, random.Next(2)));
        foreach (var profile in new[] { "DomainProfile", "StandardProfile", "PublicProfile" })
        {
            windows.Put("HKLM", @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\" + profile, "EnableFirewall",
                new RegistryValue(RegistryValueType.DWord, random.Next(2)));
        }
        foreach (var element in new[] { "260000a2", "260000a4", "260000a5" })
        {
            windows.Create("HKLM", $@"BCD00000000\Objects\{FakeWindows.BootEntry}\Elements");
            if (random.Next(2) == 0)
            {
                windows.Put("HKLM", $@"BCD00000000\Objects\{FakeWindows.BootEntry}\Elements\{element}", "Element",
                    new RegistryValue(RegistryValueType.Binary, new[] { (byte)random.Next(2) }));
            }
        }
        foreach (var adapter in new[] { FakeWindows.Wifi, "{aaaaaaaa-0000-0000-0000-000000000002}" })
        {
            foreach (var stack in new[] { "Tcpip", "Tcpip6" })
            {
                var value = random.Next(2) == 0 ? "" : stack == "Tcpip" ? "192.168.1.5,9.9.9.9" : "fd00::5";
                windows.Put("HKLM", $@"SYSTEM\CurrentControlSet\Services\{stack}\Parameters\Interfaces\{adapter}", "NameServer",
                    new RegistryValue(RegistryValueType.String, value));
            }
        }
        // One physical adapter, so the DNS tweak has something to change.
        const string network = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}\0001";
        windows.Put("HKLM", network, "NetCfgInstanceId", new RegistryValue(RegistryValueType.String, FakeWindows.Wifi));
        windows.Put("HKLM", network, "Characteristics", new RegistryValue(RegistryValueType.DWord, 0x84));
        return windows;
    }

    /// <summary>Concrete keys for a catalog path with "*" parts.</summary>
    private static IEnumerable<string> Expand(string path) => !path.Contains('*')
        ? [path]
        : path.Contains(@"\Interfaces\*", StringComparison.Ordinal)
            ? [path.Replace("*", FakeWindows.Wifi), path.Replace("*", "{aaaaaaaa-0000-0000-0000-000000000002}")]
            : [path.Replace(@"*\*", @"VEN_10DE\1"), path.Replace(@"*\*", @"VEN_8086\2")];

    private static void Seed(FakeWindows windows, Random random, TweakAction action, string path)
    {
        // A device key is only considered when it already exists and has a display or network class.
        if (path.Contains(@"\Enum\PCI\", StringComparison.Ordinal))
        {
            windows.Create("HKLM", path);
            windows.Put("HKLM", path[..path.IndexOf(@"\Device Parameters", StringComparison.Ordinal)], "ClassGUID",
                new RegistryValue(RegistryValueType.String, "{4d36e968-e325-11ce-bfc1-08002be10318}"));
        }
        var name = action.Name ?? "";
        if (windows.Registry.ValueExists(action.Hive!, path, name))
        {
            return;
        }
        RegistryValue? value = random.Next(6) switch
        {
            0 or 1 => null,
            2 => Typed(action, action.Value),
            3 => new RegistryValue(RegistryValueType.DWord, random.Next(0, 9)),
            4 => new RegistryValue(RegistryValueType.ExpandString, "%SystemRoot%\\custom" + random.Next(9)),
            _ => new RegistryValue(RegistryValueType.MultiString, new[] { "one", "two" })
        };
        if (value is not null)
        {
            windows.Put(action.Hive!, path, name, value);
        }
        else if (random.Next(2) == 0)
        {
            windows.Create(action.Hive!, path);
        }
    }

    private static RegistryValue? Typed(TweakAction action, string? value) => action.Type switch
    {
        "dword" when long.TryParse(value, out var number) => new RegistryValue(RegistryValueType.DWord, unchecked((int)(uint)number)),
        "binary" => new RegistryValue(RegistryValueType.Binary, RegistryStore.ParseBinary(value!)),
        "string" => new RegistryValue(RegistryValueType.String, value!),
        _ => null
    };
}
