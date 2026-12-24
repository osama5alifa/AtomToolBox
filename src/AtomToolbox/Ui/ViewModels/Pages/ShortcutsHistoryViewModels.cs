using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Desktop.Ui;
using Atom.Toolbox.Desktop.ViewModels.Items;
using Atom.Toolbox.Domain.Maintenance;

namespace Atom.Toolbox.Desktop.ViewModels.Pages;

public sealed class ShortcutsViewModel : PageViewModel
{
    private readonly IEnvironmentService _environment;
    private readonly Action<string, string?> _toast;

    public ShortcutsViewModel(IShortcutCatalog catalog, IEnvironmentService environment, Action<string, string?> toast)
    {
        _environment = environment;
        _toast = toast;
        Title = "WINDOWS SHORTCUTS";
        CountText = $"({catalog.Categories.Sum(c => c.Items.Count)} SHORTCUTS)";
        Intro = "CLICK ANY BUTTON TO OPEN THE CORRESPONDING WINDOWS SETTING OR TOOL INSTANTLY.";
        HasConsole = false;

        foreach (var category in catalog.Categories)
        {
            Sections.Add(new PageSectionViewModel
            {
                Title = category.Name,
                IsGrid = true,
                Items = category.Items.Select(item => (object)new ButtonGridItemViewModel
                {
                    Label = item.Name,
                    Command = new RelayCommand(() => Open(item))
                }).ToArray()
            });
        }
    }

    private void Open(ShortcutItem item)
    {
        try
        {
            _environment.OpenShortcut(item.Command);
            _toast("OPENED", item.Name);
        }
        catch (Exception ex)
        {
            _toast("COULD NOT OPEN", ex.Message);
        }
    }
}

public sealed class HistoryViewModel : PageViewModel
{
    private readonly IHistoryService _history;
    private readonly Action<string, string?> _toast;
    private IReadOnlyList<HistoryEntry>? _shown;

    public HistoryViewModel(IHistoryService history, Action<string, string?> toast)
    {
        _history = history;
        _toast = toast;
        Title = "UNDO HISTORY";
        Intro = "CLICK REVERT TO UNDO A SPECIFIC TWEAK. REVERT ALL PROCESSES EVERY ENTRY FROM MOST RECENT TO OLDEST.";
        Toolbar.Add(new ActionButtonViewModel("REVERT ALL", new AsyncRelayCommand(RevertAllAsync)));
        Toolbar.Add(new ActionButtonViewModel("CLEAR HISTORY", new RelayCommand(Clear)));
    }

    public override Task LoadAsync()
    {
        if (_shown is null || !_shown.SequenceEqual(_history.Entries))
        {
            Rebuild();
        }
        return Task.CompletedTask;
    }

    private void Rebuild()
    {
        Sections.Clear();
        var entries = _history.Entries;
        _shown = entries;
        CountText = $"({entries.Count} ENTRIES)";

        if (entries.Count == 0)
        {
            Sections.Add(new PageSectionViewModel
            {
                Items = [new MessageViewModel
                {
                    Text = "NO TWEAKS HAVE BEEN APPLIED YET IN THIS SESSION. TOGGLE ANY TWEAK TO SEE IT HERE."
                }]
            });
            return;
        }

        var rows = new List<object>(entries.Count);
        foreach (var entry in entries)
        {
            rows.Add(new ActionRowViewModel(
                entry.Name,
                $"{entry.Category.ToUpperInvariant()} | {entry.Timestamp.LocalDateTime:g} | {entry.ActionLabel}",
                "REVERT",
                () => RevertAsync(entry)));
        }
        Sections.Add(new PageSectionViewModel { Items = rows, Margin = new System.Windows.Thickness(0) });
    }

    private async Task<ActionOutcome> RevertAsync(HistoryEntry entry)
    {
        if (_history.Question(entry) is { } question && !Confirm.Ask(question))
        {
            return new ActionOutcome(false, "CANCELLED");
        }
        var result = await RunningChanges.Run(entry.Name, () => _history.RevertAsync(entry, new Progress<string>(Console.Write)));
        if (!result.Ok)
        {
            _toast("REVERT FAILED", result.Error);
            return new ActionOutcome(false, "FAILED");
        }

        Rebuild();
        _toast("REVERTED", entry.Name);
        return new ActionOutcome(true, "REVERTED");
    }

    private async Task RevertAllAsync()
    {
        var entries = _history.Entries.ToArray();
        if (entries.Length == 0)
        {
            return;
        }

        if (System.Windows.MessageBox.Show(
                $"Revert all {entries.Length} history entries?\n\nThe app asks again for entries that turn off protection or have no saved earlier setting.",
                "Atom ToolBox",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes)
        {
            return;
        }

        IsBusy = true;
        BusyText = "REVERTING HISTORY...";
        try
        {
            // Newest first. A successful revert removes its entry; failed entries stay listed.
            var failed = 0;
            foreach (var entry in entries)
            {
                if (_history.Question(entry) is { } question && !Confirm.Ask(question))
                {
                    Console.Write($"{entry.Name}: skipped.");
                    failed++;
                    continue;
                }
                var result = await RunningChanges.Run(entry.Name, () => _history.RevertAsync(entry, new Progress<string>(Console.Write)));
                Console.Write(result.Ok ? $"{entry.Name}: reverted." : $"{entry.Name}: {result.Error}");
                if (!result.Ok)
                {
                    failed++;
                }
            }

            Rebuild();
            _toast(failed == 0 ? "HISTORY REVERTED" : "REVERT FINISHED WITH ISSUES",
                $"{entries.Length - failed} REVERTED / {failed} KEPT IN HISTORY");
        }
        finally
        {
            IsBusy = false;
            BusyText = "";
        }
    }

    private void Clear()
    {
        _history.Clear();
        Rebuild();
        _toast("HISTORY CLEARED", null);
    }
}
