using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Domain.Common;
using Atom.Toolbox.Domain.Maintenance;
using Atom.Toolbox.Domain.Tweaks;

namespace Atom.Toolbox.Application.Tweaks;

/// <summary>
/// Orchestrates a tweak change: execute the typed actions, persist the new state and append
/// an audit entry. It deliberately owns no Windows API knowledge.
/// </summary>
public sealed class TweakService(
    ITweakExecutor executor,
    ITweakStateStore state,
    IHistoryService history,
    ILicenseService license,
    ITweakCatalog catalog) : ITweakService
{
    public bool IsOn(TweakPage page, TweakDefinition tweak) => state.IsOn(page.Id, tweak.Id);

    public async Task<string?> QuestionAsync(TweakDefinition tweak, bool enable)
    {
        if (enable)
        {
            return Warning(tweak);
        }
        // Reads a small file: keep it off the UI thread.
        return tweak.Revert.Count > 0 && await Task.Run(() => executor.GetRecord(tweak)).ConfigureAwait(false) == TweakRecord.None
            ? NoSavedState(tweak)
            : null;
    }

    internal static string? Warning(TweakDefinition tweak) =>
        tweak.Warning is null ? null : $"{tweak.Name}\n\n{tweak.Warning}\n\nDo you want to continue?";

    internal static string NoSavedState(TweakDefinition tweak) =>
        $"{tweak.Name}\n\nAtomToolBox has no saved copy of your earlier setting. The tweak was applied by an older version, " +
        "or Windows or another tool set it.\n\nSwitching it off writes the usual Windows setting, which may differ from what you had. Continue?";

    public IReadOnlyList<string> RecoverUnfinished()
    {
        if (!executor.AnyUnfinished())
        {
            return [];
        }
        var found = catalog.Pages.SelectMany(p => p.Tweaks).DistinctBy(t => t.Id, StringComparer.OrdinalIgnoreCase)
            .Where(t => executor.GetRecord(t) == TweakRecord.Unfinished).ToArray();
        foreach (var tweak in found)
        {
            Record(tweak, true, addHistory: !history.Entries.Any(e => e.Applied && e.Id == tweak.Id && e.PageId is not null));
        }
        return found.Select(t => t.Name).ToArray();
    }

    /// <summary>The same tweak can be on two pages; both switches show the same state.</summary>
    private void Record(TweakDefinition tweak, bool on, bool addHistory = true)
    {
        var pages = catalog.Pages.Where(p => p.Tweaks.Any(t => t.Id.Equals(tweak.Id, StringComparison.OrdinalIgnoreCase))).ToArray();
        foreach (var page in pages)
        {
            state.Set(page.Id, tweak.Id, on);
        }
        if (addHistory && pages.Length > 0)
        {
            history.Add(new HistoryEntry
            {
                Id = tweak.Id,
                Name = tweak.Name,
                Category = pages[0].Id,
                Applied = on,
                Timestamp = DateTimeOffset.Now,
                PageId = pages[0].Id
            });
        }
    }

    public async Task<TweakToggleResult> ToggleAsync(
        TweakPage page,
        TweakDefinition tweak,
        bool enable,
        IProgress<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        if (!page.IsFree && !license.IsPro)
        {
            return new TweakToggleResult(false, !enable, "This module is part of Atom Optimizer.");
        }

        try
        {
            log?.Report($"{(enable ? "Applying" : "Reverting")}: {tweak.Name}");
            var result = await executor.ApplyAsync(tweak, enable, log, cancellationToken).ConfigureAwait(false);
            if (!result.Ok)
            {
                if (enable && executor.GetRecord(tweak) == TweakRecord.Unfinished)
                {
                    // Part of the change is still there: show it as ON so it can be switched off.
                    Record(tweak, true);
                    return new TweakToggleResult(false, true, result.Error);
                }
                return new TweakToggleResult(false, !enable, result.Error ?? "The change could not be applied.");
            }

            Record(tweak, enable);

            log?.Report($"{tweak.Name}: {(enable ? "APPLIED" : "REVERTED")}");
            return new TweakToggleResult(true, enable);
        }
        catch (OperationCanceledException)
        {
            return new TweakToggleResult(false, !enable, "Cancelled.");
        }
        catch (Exception ex)
        {
            log?.Report($"{tweak.Name}: ERROR — {ex.Message}");
            return new TweakToggleResult(false, !enable, ex.Message);
        }
    }

    public async Task<TweakCheckResult> VerifyAsync(TweakDefinition tweak, CancellationToken cancellationToken = default) =>
        await executor.VerifyAsync(tweak, cancellationToken).ConfigureAwait(false);

    public async Task<int> VerifyPageAsync(TweakPage page, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        var results = await executor.VerifyManyAsync(page.Tweaks, progress, cancellationToken).ConfigureAwait(false);
        var active = 0;
        for (var i = 0; i < results.Count; i++)
        {
            if (results[i].Error is not null)
            {
                continue;
            }
            state.Set(page.Id, page.Tweaks[i].Id, results[i].Enabled);
            if (results[i].Enabled)
            {
                active++;
            }
        }
        return active;
    }
}
