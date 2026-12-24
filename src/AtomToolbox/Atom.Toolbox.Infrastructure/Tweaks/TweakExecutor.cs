using System.Globalization;
using System.Text.RegularExpressions;
using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Domain.Common;
using Atom.Toolbox.Domain.Tweaks;
using Atom.Toolbox.Infrastructure.Power;
using Atom.Toolbox.Infrastructure.Registry;
using Atom.Toolbox.Infrastructure.SystemInfo;

namespace Atom.Toolbox.Infrastructure.Tweaks;

/// <summary>
/// Executes the typed catalog. Registry, service and power operations are native;
/// PowerShell remains only for the few changes that cannot be expressed as data.
/// Every change is recorded first (<see cref="UndoLedger"/>), so undo gives back what was there.
/// </summary>
public sealed partial class TweakExecutor : ITweakExecutor
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> Locks = new();

    private readonly RegistryStore registry;
    private readonly ServiceHost services;
    private readonly IProcessRunner processes;
    private readonly IEnvironmentService environment;
    private readonly IPowerPlanService powerPlans;
    private readonly AccentService accents;
    private readonly UndoLedger ledger;
    private readonly PowerValues power;
    private readonly SystemState state;
    private readonly string userSid;

    public TweakExecutor(
        RegistryStore registry,
        ServiceHost services,
        IProcessRunner processes,
        IEnvironmentService environment,
        IPowerPlanService powerPlans,
        AccentService accents,
        UndoLedger? ledger = null,
        PowerValues? power = null)
    {
        this.registry = registry;
        this.services = services;
        this.processes = processes;
        this.environment = environment;
        this.powerPlans = powerPlans;
        this.accents = accents;
        this.ledger = ledger ?? new UndoLedger(() => environment.ProtectedDirectory);
        this.power = power ?? new PowerValues();
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        userSid = identity.User!.Value;
        state = new SystemState(registry, services, processes, this.power, userSid);
    }

    /// <summary>The tweaks the app shows as ON. Used only when a tweak has no saved state.</summary>
    public Func<IEnumerable<TweakDefinition>> ActiveTweaks { get; set; } = () => [];

    public async Task<OperationResult> ApplyAsync(
        TweakDefinition tweak,
        bool enable,
        IProgress<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        if (enable && tweak.Apply.Count == 0)
        {
            log?.Report($"{tweak.Name}: nothing to change.");
            return OperationResult.Success;
        }
        if (!environment.IsElevated && (enable ? tweak.Apply : tweak.Revert).Any(RequiresElevation))
        {
            return OperationResult.Fail("Administrator rights are required for this change. Restart AtomToolBox as administrator.");
        }

        // Registry, service and accent actions are synchronous (service waits up to 20 s, accent
        // restarts Explorer). Run the whole list on a pool thread so the window never freezes.
        return await Task.Run(async () =>
        {
            var held = new List<SemaphoreSlim>();
            try
            {
                // Two tweaks that share a setting wait for each other. Sorted, so they cannot block each other.
                foreach (var name in TweakTargets.Of(tweak.Apply.Concat(tweak.Revert)).Select(t => TweakTargets.LockName(t.Pattern))
                             .Distinct().Order(StringComparer.Ordinal))
                {
                    var gate = Locks.GetOrAdd(name, _ => new SemaphoreSlim(1, 1));
                    await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                    held.Add(gate);
                }
                return enable
                    ? await ApplyRecordedAsync(tweak, log, cancellationToken).ConfigureAwait(false)
                    : await UndoAsync(tweak, log, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                held.ForEach(gate => gate.Release());
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public bool AnyUnfinished() => ledger.Read(d => d.Targets.Values.Any(entries => entries.Any(e => e.Unfinished)));

    public TweakRecord GetRecord(TweakDefinition tweak)
    {
        try
        {
            var entries = Mine(tweak).Select(m => m.Entry).ToArray();
            return entries.Length == 0 ? TweakRecord.None : entries.Any(e => e.Unfinished) ? TweakRecord.Unfinished : TweakRecord.Saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return TweakRecord.None;
        }
    }

    /// <summary>
    /// Saves the state of everything the tweak touches, then changes it. If one step fails, the
    /// steps before it are taken back. If even that fails, the record stays and undo can finish it.
    /// </summary>
    private async Task<OperationResult> ApplyRecordedAsync(TweakDefinition tweak, IProgress<string>? log, CancellationToken cancellationToken)
    {
        var before = new List<(string Key, string? State)>();
        var earlier = new Dictionary<string, List<UndoEntry>>(StringComparer.OrdinalIgnoreCase);
        IReadOnlySet<string> created = new HashSet<string>();
        try
        {
            foreach (var key in TweakTargets.Of(tweak.Apply).SelectMany(t => state.Expand(t.Pattern)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                before.Add((key, await state.ReadAsync(key, cancellationToken).ConfigureAwait(false)));
            }
            if (before.Count > 0)
            {
                var missing = before.Where(b => b.State is null).SelectMany(b => state.MissingKeys(b.Key)).ToArray();
                ledger.Update(document =>
                {
                    document.CreatedKeys.UnionWith(missing);
                    created = document.CreatedKeys;
                    foreach (var (key, found) in before)
                    {
                        var entries = document.Targets.TryGetValue(key, out var existing) ? existing : [];
                        earlier[key] = entries.Select(Copy).ToList();
                        document.Targets[key] = entries;
                        var mine = entries.FindIndex(e => IsFor(e, tweak));
                        // Applying again keeps the first saved state.
                        var first = mine >= 0 && mine == entries.Count - 1 ? entries[mine].Before : found;
                        if (mine >= 0)
                        {
                            Unlink(key, entries, mine);
                        }
                        entries.Add(new UndoEntry { Tweak = tweak.Id, Before = first });
                    }
                });
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return OperationResult.Fail("The current setting could not be saved, so nothing was changed. " + ex.Message);
        }

        var error = await RunActionsAsync(tweak.Apply, stopAtError: true, log, cancellationToken).ConfigureAwait(false);
        if (error is null)
        {
            try
            {
                var after = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                foreach (var (key, _) in before)
                {
                    after[key] = await state.ReadAsync(key, CancellationToken.None).ConfigureAwait(false);
                }
                if (before.Count > 0)
                {
                    ledger.Update(document =>
                    {
                        foreach (var (key, now) in after)
                        {
                            var entry = document.Targets[key].Last(e => IsFor(e, tweak));
                            entry.After = now;
                            entry.Applied = true;
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                // The saved state is on disk, so undo still works. It just cannot see later changes.
                log?.Report("  The result could not be recorded: " + ex.Message);
            }
            if (tweak.UndoNote is not null)
            {
                log?.Report("  Note: " + tweak.UndoNote);
            }
            return OperationResult.Success;
        }

        if (before.Count == 0)
        {
            return OperationResult.Fail(error);
        }
        log?.Report("> Failed. Putting the earlier settings back...");
        var problems = new List<string>();
        var removed = new List<string>();
        foreach (var (key, found) in Enumerable.Reverse(before))
        {
            await PutBackAsync(key, found, created, removed, problems, log).ConfigureAwait(false);
        }
        ShowChange(tweak);
        if (problems.Count > 0)
        {
            return OperationResult.Fail($"{error} Some settings could not be put back ({string.Join(" | ", problems)}). Switch the tweak off to try again.");
        }
        try
        {
            ledger.Update(document =>
            {
                document.CreatedKeys.ExceptWith(removed);
                foreach (var (key, entries) in earlier)
                {
                    document.Targets[key] = entries;
                }
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The record then still says "unfinished": switching the tweak off restores the same state again.
            log?.Report("  The record could not be updated: " + ex.Message);
        }
        return OperationResult.Fail(error + " The settings changed before the error were put back.");
    }

    /// <summary>Gives back what this tweak found, setting by setting.</summary>
    private async Task<OperationResult> UndoAsync(TweakDefinition tweak, IProgress<string>? log, CancellationToken cancellationToken)
    {
        IReadOnlyList<(string Key, UndoEntry Entry, bool Last)> mine;
        try
        {
            mine = Mine(tweak);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return OperationResult.Fail("The saved settings could not be read, so nothing was changed. " + ex.Message);
        }
        if (mine.Count == 0)
        {
            return await UndoFromCatalogAsync(tweak, log, cancellationToken).ConfigureAwait(false);
        }

        var restore = new List<(string Key, UndoEntry Entry)>();
        var problems = new List<string>();
        var done = new List<string>();
        foreach (var (key, entry, last) in mine)
        {
            try
            {
                if (!last)
                {
                    log?.Report($"  {Title(key)}: another active tweak uses it, so it stays.");
                    done.Add(key);
                }
                else if (state.IsGone(key, entry.Before))
                {
                    log?.Report($"  {Title(key)}: no longer on this PC, so there is nothing to put back.");
                    done.Add(key);
                }
                else if (!entry.Unfinished && await state.ReadAsync(key, cancellationToken).ConfigureAwait(false) is var now &&
                         !SystemState.Same(key, now, entry.After) && !SystemState.Same(key, now, entry.Before))
                {
                    log?.Report($"  {Title(key)}: Windows or another program changed it later. The newer value stays.");
                    done.Add(key);
                }
                else
                {
                    restore.Add((key, entry));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                problems.Add(ex.Message);
            }
        }

        var unchanged = done.Count == 0 && problems.Count == 0 &&
                        restore.All(r => !r.Entry.Unfinished && r.Entry.Before == r.Entry.After);
        var removed = new List<string>();
        try
        {
            // From here a crash must not look like "somebody else changed it".
            ledger.Update(document =>
            {
                foreach (var (key, _) in restore)
                {
                    document.Targets[key].Last(e => IsFor(e, tweak)).Undoing = true;
                }
            });
            var created = ledger.Read(d => d.CreatedKeys);
            foreach (var (key, entry) in Enumerable.Reverse(restore))
            {
                log?.Report($"> {Title(key)} = {entry.Before ?? "(not set)"}");
                if (await PutBackAsync(key, entry.Before, created, removed, problems, log).ConfigureAwait(false))
                {
                    done.Add(key);
                }
            }
            ShowChange(tweak);
            ledger.Update(document =>
            {
                document.CreatedKeys.ExceptWith(removed);
                foreach (var key in done)
                {
                    var entries = document.Targets[key];
                    Unlink(key, entries, entries.FindIndex(e => IsFor(e, tweak)));
                }
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problems.Add(ex.Message);
        }

        if (problems.Count > 0)
        {
            return OperationResult.Fail("Not everything could be put back: " + string.Join(" | ", problems.Distinct()) + " Switch it off again to retry.");
        }
        if (unchanged)
        {
            return OperationResult.Fail("This was already set before AtomToolBox applied it, so your earlier setting is the same. Switch it off again to use the usual Windows setting.");
        }
        if (tweak.UndoNote is not null)
        {
            log?.Report("  Note: " + tweak.UndoNote);
        }
        return OperationResult.Success;
    }

    /// <summary>
    /// For a tweak without a saved state: applied by 0.2.7 or older, or set by Windows or another
    /// tool and found by CHECK STATE. Writes the usual Windows setting and says so.
    /// </summary>
    private async Task<OperationResult> UndoFromCatalogAsync(TweakDefinition tweak, IProgress<string>? log, CancellationToken cancellationToken)
    {
        if (tweak.Revert.Count == 0)
        {
            return OperationResult.Fail(tweak.UndoNote ??
                "This is a one-way change and cannot be undone from AtomToolBox. Reinstall the app or restore a restore point to bring it back.");
        }
        log?.Report("  No saved copy of your earlier setting exists. Using the usual Windows setting instead.");

        var others = ActiveTweaks().Where(t => !t.Id.Equals(tweak.Id, StringComparison.OrdinalIgnoreCase))
            .SelectMany(t => TweakTargets.Of(t.Apply)).ToArray();
        var actions = new List<TweakAction>();
        foreach (var action in tweak.Revert)
        {
            var targets = TweakTargets.Of(action);
            var shared = targets.Any(t => others.Any(o => TweakTargets.LockName(o.Pattern) == TweakTargets.LockName(t.Pattern) &&
                                                          o.Pattern.Equals(t.Pattern, StringComparison.OrdinalIgnoreCase)));
            var stacked = targets.Where(t => !t.Pattern.StartsWith("regkey|", StringComparison.Ordinal))
                .SelectMany(t => state.Expand(t.Pattern).Select(k => (Key: k, Target: t))).ToArray();
            if (ledger.Read(d => stacked.Any(s => d.Targets.ContainsKey(s.Key))))
            {
                ledger.Update(document =>
                {
                    foreach (var (key, target) in stacked.Where(s => document.Targets.ContainsKey(s.Key)))
                    {
                        // A newer tweak saved this tweak's value as "earlier". Give it the Windows setting instead.
                        shared = true;
                        var applied = TweakTargets.Of(tweak.Apply).FirstOrDefault(t => t.Pattern.Equals(target.Pattern, StringComparison.OrdinalIgnoreCase));
                        var first = document.Targets[key][0];
                        if (target.Known && applied.Known && SystemState.Same(key, first.Before, applied.Wanted))
                        {
                            first.Before = target.Wanted;
                        }
                    }
                });
            }
            if (shared)
            {
                log?.Report($"  {Describe(action)}: another active tweak uses this setting, so it stays.");
                continue;
            }
            actions.Add(action);
        }
        var error = await RunActionsAsync(actions, stopAtError: false, log, cancellationToken).ConfigureAwait(false);
        return error is null ? OperationResult.Success : OperationResult.Fail(error);
    }

    private async Task<bool> PutBackAsync(
        string key, string? before, IReadOnlySet<string> created, List<string> removed, List<string> problems, IProgress<string>? log)
    {
        try
        {
            if (await state.ReadAsync(key, CancellationToken.None).ConfigureAwait(false) != before)
            {
                var note = await state.RestoreAsync(key, before, CancellationToken.None).ConfigureAwait(false);
                if (note is not null)
                {
                    log?.Report("  " + note);
                }
                if (!SystemState.Same(key, await state.ReadAsync(key, CancellationToken.None).ConfigureAwait(false), before))
                {
                    problems.Add($"Windows did not keep the earlier value of {Title(key)}.");
                    return false;
                }
            }
            if (before is null)
            {
                removed.AddRange(state.RemoveCreatedKeys(key, created));
            }
            return true;
        }
        catch (Exception ex)
        {
            problems.Add($"{Title(key)}: {ex.Message}");
            return false;
        }
    }

    /// <summary>The undo entries of a tweak, limited to the settings its catalog entry really touches.</summary>
    private IReadOnlyList<(string Key, UndoEntry Entry, bool Last)> Mine(TweakDefinition tweak)
    {
        var targets = TweakTargets.Of(tweak.Apply);
        return ledger.Read(document => document.Targets
            .Where(t => t.Value.Any(e => IsFor(e, tweak)) && TweakTargets.Covers(targets, t.Key, userSid))
            .Select(t => (t.Key, t.Value.Last(e => IsFor(e, tweak)), IsFor(t.Value[^1], tweak)))
            .ToArray());
    }

    /// <summary>Takes one tweak out of the chain, so the tweak after it gives back the right value later.</summary>
    private static void Unlink(string key, List<UndoEntry> entries, int index)
    {
        var entry = entries[index];
        if (index + 1 < entries.Count && (entry.Unfinished || SystemState.Same(key, entries[index + 1].Before, entry.After)))
        {
            entries[index + 1].Before = entry.Before;
        }
        entries.RemoveAt(index);
    }

    private static bool IsFor(UndoEntry entry, TweakDefinition tweak) => entry.Tweak.Equals(tweak.Id, StringComparison.OrdinalIgnoreCase);

    private static UndoEntry Copy(UndoEntry e) =>
        new() { Tweak = e.Tweak, Before = e.Before, After = e.After, Applied = e.Applied, Undoing = e.Undoing };

    private static string Title(string key) => key[(key.IndexOf('|') + 1)..].Replace("|", @"\");

    private void ShowChange(TweakDefinition tweak)
    {
        if (tweak.Apply.Any(a => a.Kind == TweakActionKinds.Accent))
        {
            accents.Refresh();
        }
        else if (tweak.Apply.Any(a => a.Kind == TweakActionKinds.RestartExplorer))
        {
            environment.RestartExplorer();
        }
    }

    /// <summary>Runs actions in order. Returns the error text, or null when all went well.</summary>
    private async Task<string?> RunActionsAsync(
        IReadOnlyList<TweakAction> actions, bool stopAtError, IProgress<string>? log, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        foreach (var action in actions)
        {
            log?.Report("> " + Describe(action));
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result = await ExecuteAsync(action, log, cancellationToken).ConfigureAwait(false);
                if (!result.Ok)
                {
                    errors.Add(result.Error ?? "Unknown error.");
                }
            }
            catch (OperationCanceledException)
            {
                errors.Add("Cancelled.");
                break;
            }
            catch (Exception ex)
            {
                errors.Add(ex.Message);
            }
            if (stopAtError && errors.Count > 0)
            {
                break;
            }
        }
        return errors.Count == 0 ? null : string.Join(" | ", errors.Distinct(StringComparer.OrdinalIgnoreCase));
    }

    public async Task<TweakCheckResult> VerifyAsync(TweakDefinition tweak, CancellationToken cancellationToken = default)
    {
        if (tweak.SupportsNativeVerification)
        {
            foreach (var action in tweak.Apply)
            {
                if (action.Kind == TweakActionKinds.Registry)
                {
                    if (!registry.TryRead(action.Hive!, action.Path!, action.Name!, out var actual) ||
                        !Matches(actual, action))
                    {
                        return TweakCheckResult.Off;
                    }
                }
                else if (action.Kind == TweakActionKinds.RegistryDelete)
                {
                    var exists = string.IsNullOrEmpty(action.Name)
                        ? registry.KeyExists(action.Hive!, action.Path!)
                        : registry.ValueExists(action.Hive!, action.Path!, action.Name);
                    if (exists)
                    {
                        return TweakCheckResult.Off;
                    }
                }
            }
            return TweakCheckResult.On;
        }

        if (TweakTargets.CanVerify(tweak))
        {
            try
            {
                return await VerifyTargetsAsync(tweak, cancellationToken).ConfigureAwait(false) ? TweakCheckResult.On : TweakCheckResult.Off;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return TweakCheckResult.Failed(ex.Message);
            }
        }

        return string.IsNullOrWhiteSpace(tweak.Check)
            ? TweakCheckResult.Failed("This tweak has no verification command.")
            : await RunCheckCommandAsync(tweak.Check, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Compares every setting with what the tweak sets. Settings this PC does not have are skipped.</summary>
    private async Task<bool> VerifyTargetsAsync(TweakDefinition tweak, CancellationToken cancellationToken)
    {
        var found = false;
        foreach (var target in TweakTargets.Of(tweak.Apply).Where(t => t.Known))
        {
            foreach (var key in state.Expand(target.Pattern))
            {
                var now = await state.ReadAsync(key, cancellationToken).ConfigureAwait(false);
                var on = key.StartsWith("svc|", StringComparison.Ordinal)
                    ? now![..now!.IndexOf(',')] == target.Wanted
                    : string.Equals(now, target.Wanted, StringComparison.OrdinalIgnoreCase) ||
                      // A plan made from the hidden template gets its own id but keeps the name.
                      (key == "scheme" && tweak.Apply.Any(a => a.Kind == TweakActionKinds.PowerScheme) && power.ActiveSchemeName() == UltimatePlanName);
                if (!on)
                {
                    return false;
                }
                found = true;
            }
        }
        return found;
    }

    private const string UltimatePlanName = "Ultimate Performance";

    /// <summary>
    /// Registry tweaks are read directly. The PowerShell checks run together in one process
    /// (0.2.7 started one process per check, 4 at a time). Any check without an answer from the
    /// batch is run on its own.
    /// </summary>
    public async Task<IReadOnlyList<TweakCheckResult>> VerifyManyAsync(
        IReadOnlyList<TweakDefinition> tweaks,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var results = new TweakCheckResult?[tweaks.Count];
        var done = 0;

        await Task.Run(async () =>
        {
            for (var i = 0; i < tweaks.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (tweaks[i].SupportsNativeVerification || TweakTargets.CanVerify(tweaks[i]))
                {
                    results[i] = await VerifyAsync(tweaks[i], cancellationToken).ConfigureAwait(false);
                    done++;
                }
            }
        }, cancellationToken).ConfigureAwait(false);
        progress?.Report(done);

        var batch = new List<(int Index, string Body)>();
        for (var i = 0; i < tweaks.Count; i++)
        {
            if (results[i] is null && BatchBody(tweaks[i].Check) is { } body)
            {
                batch.Add((i, body));
            }
        }

        // Windows allows about 32,000 characters on a command line.
        for (var start = 0; start < batch.Count;)
        {
            var count = 0;
            var length = 0;
            while (start + count < batch.Count && (count == 0 || length + batch[start + count].Body.Length < 20000))
            {
                length += batch[start + count].Body.Length + 60;
                count++;
            }
            var part = batch.GetRange(start, count);
            start += count;
            foreach (var (index, on) in await RunBatchChecksAsync(part, cancellationToken).ConfigureAwait(false))
            {
                results[index] = on ? TweakCheckResult.On : TweakCheckResult.Off;
                done++;
            }
            progress?.Report(done);
        }

        var missing = Enumerable.Range(0, tweaks.Count).Where(i => results[i] is null).ToArray();
        await Parallel.ForEachAsync(
            missing,
            new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken },
            async (i, token) =>
            {
                results[i] = await VerifyAsync(tweaks[i], token).ConfigureAwait(false);
                progress?.Report(Interlocked.Increment(ref done));
            }).ConfigureAwait(false);

        return results.Select(r => r!).ToArray();
    }

    private async Task<IReadOnlyList<(int Index, bool On)>> RunBatchChecksAsync(
        IReadOnlyList<(int Index, string Body)> checks, CancellationToken cancellationToken)
    {
        // Each check runs in its own scope and returns a marker. One that fails without its own
        // catch counts as off, like the exit code 1 it had as a separate process.
        var script = string.Concat(checks.Select(c =>
            $"try {{ $r = @(& {{ {c.Body} }})[-1] }} catch {{ $r = 'ATOM:1' }}; '#{c.Index}=' + $r\n"));
        var run = await processes.RunAsync(
            Processes.PowerShell.Command(script, TimeSpan.FromSeconds(30 + checks.Count)), cancellationToken).ConfigureAwait(false);

        var answers = new List<(int, bool)>();
        foreach (Match match in BatchAnswer().Matches(run.StandardOutput))
        {
            answers.Add((int.Parse(match.Groups["index"].Value, CultureInfo.InvariantCulture), match.Groups["code"].Value == "0"));
        }
        return answers;
    }

    /// <summary>
    /// The PowerShell body of a check with "exit 0/1" turned into a returned marker, or null when
    /// the check has another form and must run on its own.
    /// </summary>
    internal static string? BatchBody(string? check)
    {
        var match = PowerShellCheck().Match(check?.Trim() ?? string.Empty);
        if (!match.Success)
        {
            return null;
        }
        var body = match.Groups["body"].Value.Trim();
        if (body.StartsWith('"') && body.EndsWith('"') && body.Length > 1)
        {
            body = body[1..^1];
        }
        var converted = ExitCode().Replace(body, "return 'ATOM:$1'");
        return converted == body || AnyExit().IsMatch(converted) ? null : converted;
    }

    private async Task<OperationResult> ExecuteAsync(
        TweakAction action,
        IProgress<string>? log,
        CancellationToken cancellationToken)
    {
        switch (action.Kind)
        {
            case TweakActionKinds.Registry:
                foreach (var path in action.Path!.Contains('*') ? state.Paths(action.Hive!, action.Path) : [action.Path])
                {
                    registry.Set(action.Hive!, path, action.Name!, action.Type ?? "string", action.Value ?? "");
                }
                return OperationResult.Success;

            case TweakActionKinds.RegistryDelete:
                if (string.IsNullOrEmpty(action.Name))
                {
                    registry.DeleteKeyTree(action.Hive!, action.Path!);
                }
                else
                {
                    foreach (var path in action.Path!.Contains('*') ? state.Paths(action.Hive!, action.Path) : [action.Path])
                    {
                        registry.DeleteValue(action.Hive!, path, action.Name);
                    }
                }
                return OperationResult.Success;

            case TweakActionKinds.Service:
                // Runs on a pool thread (see ApplyAsync): stop/start may wait up to 20 s.
                // A service this Windows edition does not have (LTSC, Server, N editions) is skipped.
                if (!registry.KeyExists("HKLM", @"SYSTEM\CurrentControlSet\Services\" + action.Service))
                {
                    log?.Report($"> Service {action.Service} is not installed on this PC; skipped.");
                    return OperationResult.Success;
                }
                if (!string.IsNullOrWhiteSpace(action.Startup))
                {
                    services.SetStartup(action.Service!, action.Startup);
                }
                else if (string.Equals(action.Control, "stop", StringComparison.OrdinalIgnoreCase))
                {
                    services.Stop(action.Service!);
                }
                else if (string.Equals(action.Control, "start", StringComparison.OrdinalIgnoreCase))
                {
                    services.Start(action.Service!);
                }
                return OperationResult.Success;

            case TweakActionKinds.PowerCfg:
                var powercfg = await processes.RunAsync(new ProcessRequest(
                    "powercfg.exe",
                    action.Arguments ?? Array.Empty<string>(),
                    Timeout: TimeSpan.FromSeconds(45)), cancellationToken).ConfigureAwait(false);
                return powercfg.Ok
                    ? OperationResult.Success
                    : OperationResult.Fail(FirstLine(powercfg) ?? "powercfg rejected the change.");

            case TweakActionKinds.PowerScheme:
                var template = action.Arguments?.FirstOrDefault();
                if (string.IsNullOrWhiteSpace(template))
                {
                    return OperationResult.Fail("The power scheme template is missing.");
                }
                var ensured = await powerPlans.EnsureSchemeAsync(template, UltimatePlanName, cancellationToken).ConfigureAwait(false);
                return ensured.Ok ? OperationResult.Success : OperationResult.Fail(ensured.Error ?? "The power scheme could not be activated.");

            case TweakActionKinds.Process:
                // bcdedit calls it an error to remove a boot option that is not there.
                if (action.Arguments is ["/deletevalue", ..] &&
                    await state.ReadAsync(TweakTargets.Of(action)[0].Pattern, cancellationToken).ConfigureAwait(false) is null)
                {
                    return OperationResult.Success;
                }
                var process = await processes.RunAsync(new ProcessRequest(
                    action.Executable!,
                    action.Arguments ?? Array.Empty<string>(),
                    Timeout: TimeSpan.FromSeconds(90)), cancellationToken).ConfigureAwait(false);
                if (!process.Ok)
                {
                    return OperationResult.Fail(FirstLine(process) ?? $"{action.Executable} failed.");
                }
                LogOutput(log, process);
                return OperationResult.Success;

            case TweakActionKinds.PowerShell:
                var script = await processes.RunAsync(
                    Processes.PowerShell.Command(action.Script!, TimeSpan.FromSeconds(180)), cancellationToken).ConfigureAwait(false);
                if (!script.Ok)
                {
                    return OperationResult.Fail(FirstLine(script) ?? "The PowerShell command failed.");
                }
                LogOutput(log, script);
                return OperationResult.Success;

            case TweakActionKinds.Accent:
                var accent = accents.Apply(action.Color!);
                log?.Report(accent.Ok ? $"> Accent #{action.Color} applied." : $"> Accent failed: {accent.Error}");
                return accent;

            case TweakActionKinds.RestartExplorer:
                environment.RestartExplorer();
                return OperationResult.Success;

            default:
                return OperationResult.Fail($"Unsupported action '{action.Kind}'.");
        }
    }

    internal async Task<TweakCheckResult> RunCheckCommandAsync(string check, CancellationToken cancellationToken = default)
    {
        ProcessRequest request;
        var match = PowerShellCheck().Match(check.Trim());
        if (match.Success)
        {
            var body = match.Groups["body"].Value.Trim();
            if (body.StartsWith('"') && body.EndsWith('"') && body.Length > 1)
            {
                body = body[1..^1];
            }
            request = new ProcessRequest(
                "powershell.exe",
                ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", body],
                Timeout: TimeSpan.FromSeconds(30));
        }
        else
        {
            request = new ProcessRequest(
                "cmd.exe",
                ["/d", "/s", "/c", check],
                Timeout: TimeSpan.FromSeconds(30));
        }

        var result = await processes.RunAsync(request, cancellationToken).ConfigureAwait(false);
        if (result.TimedOut)
        {
            return TweakCheckResult.Failed("The state check timed out.");
        }
        return result.ExitCode == 0 ? TweakCheckResult.On : TweakCheckResult.Off;
    }

    /// <summary>
    /// Compares a live registry value with the catalog value. Windows returns a DWORD as a signed
    /// int and a QWORD as a signed long, while the catalog writes unsigned decimals such as
    /// 4294967295, so numbers are compared as unsigned bit patterns.
    /// </summary>
    internal static bool Matches(RegistryValue actual, TweakAction action)
    {
        var expected = action.Value ?? string.Empty;
        try
        {
            return action.Type?.ToLowerInvariant() switch
            {
                "dword" =>
                    actual.Data is not null &&
                    unchecked((uint)Convert.ToInt64(actual.Data, CultureInfo.InvariantCulture)) ==
                    unchecked((uint)long.Parse(expected, CultureInfo.InvariantCulture)),
                "qword" =>
                    actual.Data is not null &&
                    unchecked((ulong)Convert.ToInt64(actual.Data, CultureInfo.InvariantCulture)) ==
                    (ulong.TryParse(expected, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unsigned)
                        ? unsigned
                        : unchecked((ulong)long.Parse(expected, CultureInfo.InvariantCulture))),
                "binary" =>
                    actual.Data is byte[] bytes &&
                    bytes.AsSpan().SequenceEqual(RegistryStore.ParseBinary(expected)),
                "expand" =>
                    string.Equals(actual.AsText(), Environment.ExpandEnvironmentVariables(expected), StringComparison.Ordinal),
                _ => string.Equals(actual.AsText(), expected, StringComparison.Ordinal)
            };
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool RequiresElevation(TweakAction action) => action.Kind switch
    {
        TweakActionKinds.Registry or TweakActionKinds.RegistryDelete =>
            !string.Equals(action.Hive, "HKCU", StringComparison.OrdinalIgnoreCase),
        TweakActionKinds.Accent => false,
        TweakActionKinds.PowerCfg => action.Arguments?.Any(a =>
            a.Contains("set", StringComparison.OrdinalIgnoreCase) ||
            a.Contains("h", StringComparison.OrdinalIgnoreCase)) ?? false,
        _ => true
    };

    private static string Describe(TweakAction action) => action.Kind switch
    {
        TweakActionKinds.Registry => $"{action.Hive}\\{action.Path}\\{action.Name} = {action.Value}",
        TweakActionKinds.RegistryDelete => $"delete {action.Hive}\\{action.Path}" + (string.IsNullOrEmpty(action.Name) ? "" : $"\\{action.Name}"),
        TweakActionKinds.Service => $"service {action.Service}: {action.Startup ?? action.Control}",
        TweakActionKinds.PowerCfg => "powercfg " + string.Join(' ', action.Arguments ?? Array.Empty<string>()),
        TweakActionKinds.PowerScheme => "activate power scheme " + string.Join(' ', action.Arguments ?? Array.Empty<string>()),
        TweakActionKinds.Process => action.Executable + " " + string.Join(' ', action.Arguments ?? Array.Empty<string>()),
        TweakActionKinds.PowerShell => "powershell " + Truncate(action.Script, 90),
        TweakActionKinds.Accent => "accent #" + action.Color,
        TweakActionKinds.RestartExplorer => "restart Explorer",
        _ => action.Kind
    };

    private static string? FirstLine(ProcessResult result)
    {
        var text = result.StandardError.Length > 0 ? result.StandardError : result.StandardOutput;
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.Length > 0);
        if (line is null && result.TimedOut)
        {
            return "The command timed out.";
        }
        return line is null ? null : Truncate(line, 220);
    }

    private static void LogOutput(IProgress<string>? log, ProcessResult result)
    {
        if (log is null)
        {
            return;
        }

        foreach (var line in result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).Take(12))
        {
            log.Report("  " + line.Trim());
        }
    }

    private static string Truncate(string? value, int length) =>
        string.IsNullOrEmpty(value) ? "" : value.Length <= length ? value : value[..length] + "...";

    [GeneratedRegex(@"^powershell(?:\.exe)?\s+.*?-Command\s+(?<body>.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex PowerShellCheck();

    [GeneratedRegex(@"\bexit\s+([01])\b", RegexOptions.IgnoreCase)]
    private static partial Regex ExitCode();

    [GeneratedRegex(@"\bexit\b", RegexOptions.IgnoreCase)]
    private static partial Regex AnyExit();

    [GeneratedRegex(@"^#(?<index>\d+)=ATOM:(?<code>[01])\s*$", RegexOptions.Multiline)]
    private static partial Regex BatchAnswer();
}
