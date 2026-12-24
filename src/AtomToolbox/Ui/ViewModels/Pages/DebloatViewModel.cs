using System.Collections.ObjectModel;
using System.Windows.Input;
using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Desktop.Ui;
using Atom.Toolbox.Desktop.ViewModels.Items;
using Atom.Toolbox.Domain.Maintenance;

namespace Atom.Toolbox.Desktop.ViewModels.Pages;

public sealed class DebloatRowViewModel : ObservableObject
{
    private readonly Action<DebloatRowViewModel> _selectionChanged;
    private bool _isSelected;

    public DebloatRowViewModel(DebloatApp app, bool selected, Action<DebloatRowViewModel> selectionChanged)
    {
        App = app;
        _isSelected = selected;
        _selectionChanged = selectionChanged;
    }

    public DebloatApp App { get; }
    public string Id => App.Id;
    public string Name => App.Name;
    public string Description => App.Description;
    public string Packages => string.Join(" | ", App.PackageNames);
    public bool CanRemove => App.CanRemove;
    public bool IsAbsent => App.Absent;
    public string Meta => BuildMeta();
    public bool IsAdvanced => App.Advanced;
    public string Badge => !App.CanRemove && App.Installed
        ? "PROTECTED"
        : App.Advanced
            ? "ADVANCED"
            : App.Caution
                ? "CAUTION"
                : App.Provisioned && !App.Installed ? "PROVISIONED ONLY" : "";
    public bool HasBadge => Badge.Length > 0;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value && CanRemove))
            {
                _selectionChanged(this);
            }
        }
    }

    private string BuildMeta()
    {
        var bits = new List<string>();
        if (App.InstalledCount > 0) bits.Add($"INSTALLED {App.InstalledCount}");
        if (App.ProvisionedCount > 0) bits.Add($"PROVISIONED {App.ProvisionedCount}");
        if (App.Absent) bits.Add("NOT INSTALLED");
        if (App.ProtectedCount > 0) bits.Add($"{App.ProtectedCount} PROTECTED");
        return string.Join(" | ", bits);
    }
}

public sealed class DebloatGroupViewModel
{
    public required string Category { get; init; }
    public required int RemovableCount { get; init; }
    public required IReadOnlyList<DebloatRowViewModel> Rows { get; init; }
}

public sealed class DebloatViewModel : PageViewModel
{
    private readonly IDebloatService _debloat;
    private readonly IEnvironmentService _environment;
    private readonly Action<string, string?> _toast;
    private readonly Debouncer _filterDelay;
    private readonly HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<DebloatApp> _apps = [];
    private bool _showAbsent;
    private bool _removing;
    private string _statusText = "READY.";
    private StatusTone _statusTone = StatusTone.Neutral;
    private string _filterText = "";
    private int _selectedCount;
    private int _removableTotal;

    public DebloatViewModel(IDebloatService debloat, IEnvironmentService environment, Action<string, string?> toast)
    {
        _debloat = debloat;
        _environment = environment;
        _toast = toast;
        Title = "WINDOWS APP DEBLOAT";
        CountText = "SCANNING...";
        ShowAdminWarning = !environment.IsElevated;
        Intro = "SELECT ANY INSTALLED WINDOWS APP AND REMOVE IT FOR ALL USERS. PROVISIONED COPIES ARE ALSO REMOVED AND MARKED SO WINDOWS DOES NOT REINSTALL THEM. " +
                "ADVANCED = A WINDOWS COMPONENT THAT WINDOWS MARKS AS NOT REMOVABLE (REMOVED WITH THE END-OF-LIFE MARKER; SELECT IT YOURSELF, SELECT ALL SKIPS IT). " +
                "CAUTION = OTHER FEATURES DEPEND ON IT. SHELL, START, SETTINGS, SIGN-IN AND FRAMEWORK PACKAGES ARE NEVER LISTED. " +
                "REMOVAL CANNOT BE UNDONE FROM THIS APP - CREATE A RESTORE POINT FIRST.";
        HasConsole = false;

        _filterDelay = new Debouncer(RebuildGroups);
        SelectAllCommand = new RelayCommand(SelectAllVisible);
        ClearCommand = new RelayCommand(ClearSelection);
        ToggleAbsentCommand = new RelayCommand(ToggleAbsent);
        RefreshCommand = new AsyncRelayCommand(() => LoadAsync(force: true));
        RemoveCommand = new AsyncRelayCommand(RemoveAsync);

        Toolbar.Add(new ActionButtonViewModel("SELECT ALL VISIBLE", SelectAllCommand));
        Toolbar.Add(new ActionButtonViewModel("CLEAR", ClearCommand));
        Toolbar.Add(new ActionButtonViewModel("SHOW NOT INSTALLED", ToggleAbsentCommand));
        Toolbar.Add(new ActionButtonViewModel("REFRESH", RefreshCommand));
        Toolbar.Add(new ActionButtonViewModel("REMOVE SELECTED", RemoveCommand));
    }

    public ObservableCollection<DebloatGroupViewModel> Groups { get; } = new();
    public ICommand SelectAllCommand { get; }
    public ICommand ClearCommand { get; }
    public ICommand ToggleAbsentCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand RemoveCommand { get; }

    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public StatusTone StatusTone { get => _statusTone; private set => Set(ref _statusTone, value); }
    public int SelectedCount { get => _selectedCount; private set { if (Set(ref _selectedCount, value)) Raise(nameof(RemoveLabel)); } }
    public string RemoveLabel => $"REMOVE SELECTED ({SelectedCount})";
    public string EmptyMessage => "NO REMOVABLE WINDOWS APPS MATCH THE CURRENT VIEW.";
    public bool CanRemoveSelected => SelectedCount > 0 && !_removing && _environment.IsElevated;

    public string FilterText
    {
        get => _filterText;
        set
        {
            if (Set(ref _filterText, value))
            {
                _filterDelay.Trigger();
            }
        }
    }

    /// <summary>Ticks and a filter from an earlier visit are easy to forget, so every visit starts without them.</summary>
    public override void Activate()
    {
        if (_removing)
        {
            return;
        }
        FilterText = "";
        if (_selected.Count > 0)
        {
            ClearSelection();
        }
    }

    public override Task LoadAsync() => _removing ? Task.CompletedTask : LoadAsync(force: false);

    private async Task LoadAsync(bool force, bool afterRemoval = false)
    {
        // Later visits show the list they have while a new one is read.
        IsBusy = force || afterRemoval || _apps.Count == 0;
        BusyText = "SCANNING INSTALLED WINDOWS APPS...";
        try
        {
            var result = await _debloat.ScanAsync(force);
            if (_removing && !afterRemoval)
            {
                return; // Read before the removal that runs now; that one reads the list again itself.
            }
            var changed = _apps.Count == 0 || !_apps.Select(Shown).SequenceEqual(result.Apps.Select(Shown));
            _apps = result.Apps;
            _selected.IntersectWith(_apps.Where(a => a.CanRemove).Select(a => a.Id));
            _removableTotal = _apps.Count(a => a.CanRemove);
            CountText = $"{_removableTotal} REMOVABLE / {_apps.Count} LISTED";
            if (changed)
            {
                RebuildGroups();
            }

            var scopeNote = result.Partial ? " [SCAN LIMITED]" : "";
            if (!_environment.IsElevated)
            {
                StatusTone = StatusTone.Failed;
                StatusText = "ADMINISTRATOR TOKEN NOT DETECTED - RESTART THE APP AS ADMINISTRATOR BEFORE REMOVING APPS.";
            }
            else
            {
                StatusTone = StatusTone.On;
                StatusText = $"SCAN COMPLETE - {_removableTotal} app group(s) can be removed on this PC. Removal applies to all users.{scopeNote}";
            }
        }
        catch (Exception ex) when (!_removing || afterRemoval)
        {
            StatusTone = StatusTone.Failed;
            StatusText = "SCAN FAILED - " + ex.Message;
            _toast("DEBLOAT SCAN FAILED", ex.Message);
        }
        finally
        {
            if (!_removing || afterRemoval)
            {
                IsBusy = false;
                BusyText = "";
            }
        }
    }

    /// <summary>What a row shows of an app; equal texts need no new row.</summary>
    private static string Shown(DebloatApp app) =>
        $"{app.Id}|{app.Name}|{app.Description}|{app.InstalledCount}|{app.ProvisionedCount}|{app.ProtectedCount}|{app.CanRemove}|{app.Advanced}|{app.Caution}";

    private void RebuildGroups()
    {
        Groups.Clear();
        var filter = FilterText.Trim();
        var visible = _apps
            .Where(app => _showAbsent || !app.Absent)
            .Where(app => filter.Length == 0 ||
                          app.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                          app.Category.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                          app.Description.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                          app.PackageNames.Any(p => p.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        foreach (var category in visible.Select(a => a.Category).Distinct())
        {
            var apps = visible.Where(a => a.Category == category).ToList();
            Groups.Add(new DebloatGroupViewModel
            {
                Category = category,
                RemovableCount = apps.Count(a => a.CanRemove),
                Rows = apps.Select(a => new DebloatRowViewModel(a, _selected.Contains(a.Id), OnRowChanged)).ToArray()
            });
        }

        UpdateSelection();
    }

    private void OnRowChanged(DebloatRowViewModel row)
    {
        if (row.IsSelected)
        {
            _selected.Add(row.Id);
        }
        else
        {
            _selected.Remove(row.Id);
        }
        UpdateSelection();
    }

    /// <summary>Ticked apps stay ticked while a filter hides them.</summary>
    private void UpdateSelection()
    {
        SelectedCount = _selected.Count;
        Raise(nameof(CanRemoveSelected));
        Raise(nameof(RemoveLabel));
    }

    private void SelectAllVisible()
    {
        foreach (var row in Groups.SelectMany(g => g.Rows).Where(r => r.CanRemove && !r.IsAdvanced && !r.App.Caution))
        {
            row.IsSelected = true;
        }
    }

    private void ClearSelection()
    {
        foreach (var row in Groups.SelectMany(g => g.Rows))
        {
            row.IsSelected = false;
        }
        _selected.Clear();
        UpdateSelection();
    }

    private void ToggleAbsent()
    {
        _showAbsent = !_showAbsent;
        Toolbar[2] = new ActionButtonViewModel(
            _showAbsent ? "HIDE NOT INSTALLED" : "SHOW NOT INSTALLED",
            ToggleAbsentCommand);
        RebuildGroups();
    }

    private async Task RemoveAsync()
    {
        if (_removing || SelectedCount == 0)
        {
            return;
        }

        var chosen = _apps.Where(a => _selected.Contains(a.Id)).ToArray();
        var ids = chosen.Select(a => a.Id).ToArray();
        var risky = chosen.Where(a => a.Advanced || a.Caution).Select(a => a.Name).ToArray();
        var riskNote = risky.Length == 0
            ? ""
            : "\n\nThese are Windows components or apps other features use:\n  " +
              string.Join("\n  ", risky.Take(12)) + (risky.Length > 12 ? $"\n  ...and {risky.Length - 12} more" : "") +
              "\nRemoving them can disable related Windows features. Create a restore point first.";
        if (System.Windows.MessageBox.Show(
                $"Remove {ids.Length} selected app(s) for ALL users?\n\n{string.Join(", ", chosen.Select(a => a.Name))}\n\nProvisioned copies are also removed and Windows is told not to reinstall them. This cannot be undone from AtomToolBox.{riskNote}",
                "Atom ToolBox",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Warning) != System.Windows.MessageBoxResult.Yes)
        {
            return;
        }

        _removing = true;
        IsBusy = true;
        BusyText = "REMOVING SELECTED APPS... THIS CAN TAKE SEVERAL MINUTES.";
        StatusTone = StatusTone.Working;
        StatusText = "REMOVING SELECTED APPS... THIS CAN TAKE SEVERAL MINUTES. DO NOT CLOSE THE APP.";
        Raise(nameof(CanRemoveSelected));
        try
        {
            var result = await RunningChanges.Run("REMOVE WINDOWS APPS", () => _debloat.RemoveAsync(ids, new Progress<string>(line => BusyText = line)));
            var bad = result.Results.Count(r => !r.Ok);
            var good = result.Results.Count - bad;
            if (result.Results.Count == 0)
            {
                throw new InvalidOperationException(result.Error ?? "Nothing was removed.");
            }

            // RemoveAsync has just rescanned; use that result, then show what happened.
            await LoadAsync(force: false, afterRemoval: true);
            StatusTone = bad == 0 ? StatusTone.On : StatusTone.Failed;
            StatusText = bad == 0
                ? $"REMOVAL COMPLETE - {good} app group(s) removed for all users."
                : $"FINISHED WITH ISSUES - {good} removed, not removed: {string.Join(", ", result.Results.Where(r => !r.Ok).Select(r => r.Name))}.";
            _toast(bad == 0 ? "DEBLOAT COMPLETE" : "DEBLOAT FINISHED WITH ISSUES", $"{good} clean / {bad} issues");
        }
        catch (Exception ex)
        {
            StatusTone = StatusTone.Failed;
            StatusText = "REMOVAL FAILED - " + ex.Message;
            _toast("REMOVAL FAILED", ex.Message);
        }
        finally
        {
            _removing = false;
            IsBusy = false;
            BusyText = "";
            Raise(nameof(CanRemoveSelected));
        }
    }
}
