using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Domain.Common;
using Atom.Toolbox.Domain.Maintenance;

namespace Atom.Toolbox.Application.Tweaks;

/// <summary>
/// Undo history with a 200 entry ceiling, newest first. Tweaks are toggled from pool threads,
/// so every access to the list is locked and readers get a copy.
/// </summary>
public sealed class HistoryService(
    IHistoryStore store,
    ITweakCatalog catalog,
    ITweakExecutor executor,
    ITweakStateStore state,
    IStartupService startup,
    IContextMenuService contextMenu) : IHistoryService
{
    private const int MaxEntries = 200;
    private readonly object _gate = new();
    private readonly List<HistoryEntry> _entries = new(store.Load());

    public IReadOnlyList<HistoryEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return _entries.ToArray();
            }
        }
    }

    public void Add(HistoryEntry entry)
    {
        lock (_gate)
        {
            _entries.Insert(0, entry);
            if (_entries.Count > MaxEntries)
            {
                _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);
            }
            store.Save(_entries.ToArray());
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            store.Save([]);
        }
    }

    public async Task<OperationResult> RevertAsync(
        HistoryEntry entry,
        IProgress<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        var result = await RevertCoreAsync(entry, log, cancellationToken).ConfigureAwait(false);
        if (result.Ok)
        {
            Remove(entry);
        }
        return result;
    }

    private async Task<OperationResult> RevertCoreAsync(
        HistoryEntry entry,
        IProgress<string>? log,
        CancellationToken cancellationToken)
    {
        if (entry.Category == "startup")
        {
            var scan = await startup.ScanAsync(cancellationToken).ConfigureAwait(false);
            var item = scan.Entries.FirstOrDefault(e => string.Equals(e.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
            if (item is null)
            {
                return OperationResult.Fail("The startup entry no longer exists.");
            }

            // Applied = true means the item was disabled, so undo enables it.
            var enable = entry.Applied;
            var result = await startup.SetEnabledAsync(item, enable, cancellationToken).ConfigureAwait(false);
            if (result is not { Ok: true, Verified: true })
            {
                return OperationResult.Fail(result.Error ?? "The startup change could not be verified.");
            }
            log?.Report($"{entry.Name}: {(enable ? "ENABLED" : "DISABLED")} again");
            return OperationResult.Success;
        }

        if (entry.Category == "contextmenu")
        {
            var definition = contextMenu.Entries.FirstOrDefault(d => string.Equals(d.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
            if (definition is null)
            {
                return OperationResult.Fail("This context-menu entry no longer exists.");
            }

            var result = await contextMenu.SetAsync(definition, !entry.Applied, cancellationToken).ConfigureAwait(false);
            if (!result.Ok)
            {
                return result;
            }
            log?.Report($"{entry.Name}: {(entry.Applied ? "REVERTED" : "RE-APPLIED")}");
            return OperationResult.Success;
        }

        if (entry.PageId is not null)
        {
            var tweak = catalog.FindTweak(entry.PageId, entry.Id);
            if (tweak is null)
            {
                return OperationResult.Fail("This tweak is not part of the current catalog.");
            }

            if (state.IsOn(entry.PageId, entry.Id) != entry.Applied && executor.GetRecord(tweak) == TweakRecord.None)
            {
                // Without this, undoing an old entry would write the usual Windows value over what the user has now.
                log?.Report($"{entry.Name}: already {(entry.Applied ? "OFF" : "ON")}, nothing to change");
                return OperationResult.Success;
            }

            var result = await executor.ApplyAsync(tweak, !entry.Applied, log, cancellationToken).ConfigureAwait(false);
            if (!result.Ok)
            {
                return result;
            }

            foreach (var page in catalog.Pages.Where(p => p.Tweaks.Any(t => t.Id.Equals(entry.Id, StringComparison.OrdinalIgnoreCase))))
            {
                state.Set(page.Id, entry.Id, !entry.Applied);
            }
            log?.Report($"{entry.Name}: {(entry.Applied ? "REVERTED" : "RE-APPLIED")}");
            return OperationResult.Success;
        }

        // 0.2.6 could run a "cmd:" command stored in history.json. That file is user-writable and
        // the app runs elevated, so stored commands are never executed.
        return OperationResult.Fail("This entry has no revert data.");
    }

    public string? Question(HistoryEntry entry)
    {
        var tweak = entry.PageId is null ? null : catalog.FindTweak(entry.PageId, entry.Id);
        if (tweak is null)
        {
            return null;
        }
        return !entry.Applied
            ? TweakService.Warning(tweak)
            : tweak.Revert.Count > 0 && state.IsOn(entry.PageId!, entry.Id) && executor.GetRecord(tweak) == TweakRecord.None
                ? TweakService.NoSavedState(tweak)
                : null;
    }

    private void Remove(HistoryEntry entry)
    {
        lock (_gate)
        {
            if (_entries.Remove(entry))
            {
                store.Save(_entries.ToArray());
            }
        }
    }
}
