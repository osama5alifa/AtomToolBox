using System.Collections.ObjectModel;
using System.Windows.Input;
using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Domain.Maintenance;
using Atom.Toolbox.Domain.Tweaks;

namespace Atom.Toolbox.Desktop.ViewModels;

public sealed class NavItemViewModel : ObservableObject
{
    private bool _isActive;

    public required string Id { get; init; }
    public required string Label { get; init; }
    public bool IsLocked { get; init; }
    public bool IsCallToAction { get; init; }

    public bool IsActive
    {
        get => _isActive;
        set => Set(ref _isActive, value);
    }
}

public sealed class NavGroupViewModel
{
    public required string Title { get; init; }
    public required IReadOnlyList<NavItemViewModel> Items { get; init; }
    public bool HasTitle => Title.Length > 0;
}

public sealed class SearchResultViewModel
{
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public required string Tag { get; init; }
    public required string PageId { get; init; }
    public string? FocusName { get; init; }
}

public sealed class ShellViewModel : ObservableObject
{
    private readonly ITweakCatalog _catalog;
    private readonly ISystemProbe _probe;
    private readonly ISettingsStore _settings;
    private readonly IIntegrityService _integrity;
    private readonly PageFactory _pages;
    private readonly IEnvironmentService _environment;
    private readonly Func<AppTheme, Task> _themeApplier;

    private PageViewModel? _currentPage;
    private string _currentTitle = "";
    private string _searchText = "";
    private bool _isSearchOpen;
    private string _cpuText = "CPU: --";
    private string _gpuText = "GPU: --";
    private string _osText = "OS: --";
    private string _integrityText = "SYSTEM_SECURE";
    private string _profileText = "Windows_NT";
    private string _sessionText = "00:00:00";
    private string _toastMessage = "";
    private string _toastSub = "";
    private bool _isToastVisible;
    private CancellationTokenSource? _toastSource;
    private bool _initialized;
    private readonly Lazy<SearchIndex> _searchIndex;
    private ObservableCollection<SearchResultViewModel> _searchResults = new();
    private string? _pendingFocus;
    private readonly Dictionary<string, PageViewModel> _kept = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<PageViewModel, Task> _loading = new();
    private Task? _headerRefresh;

    public ShellViewModel(
        ITweakCatalog catalog,
        ISystemProbe probe,
        ISettingsStore settings,
        IIntegrityService integrity,
        IEnvironmentService environment,
        PageFactory pages,
        Func<AppTheme, Task> themeApplier)
    {
        _catalog = catalog;
        _probe = probe;
        _settings = settings;
        _integrity = integrity;
        _pages = pages;
        _environment = environment;
        _themeApplier = themeApplier;

        NavigateCommand = new RelayCommand(parameter => Navigate((parameter as NavItemViewModel)?.Id));
        OpenSearchResultCommand = new RelayCommand(parameter => OpenSearchResult(parameter as SearchResultViewModel));
        MinimizeCommand = new RelayCommand(() => WindowStateCommand?.Invoke("minimize"));
        MaximizeCommand = new RelayCommand(() => WindowStateCommand?.Invoke("maximize"));
        CloseCommand = new RelayCommand(() => WindowStateCommand?.Invoke("close"));
        DismissToastCommand = new RelayCommand(() => IsToastVisible = false);

        NavGroups = BuildNavigation();
        _searchIndex = new Lazy<SearchIndex>(BuildSearchIndex);
    }

    public IReadOnlyList<NavGroupViewModel> NavGroups { get; }
    /// <summary>Replaced as a whole on each query, so the list re-renders once instead of per item.</summary>
    public ObservableCollection<SearchResultViewModel> SearchResults
    {
        get => _searchResults;
        private set => Set(ref _searchResults, value);
    }
    public ICommand NavigateCommand { get; }
    public ICommand OpenSearchResultCommand { get; }
    public ICommand MinimizeCommand { get; }
    public ICommand MaximizeCommand { get; }
    public ICommand CloseCommand { get; }
    public ICommand DismissToastCommand { get; }

    /// <summary>Raised for minimize/maximize/close and handled by the window chrome.</summary>
    public static event Action<string>? WindowStateCommand;

    public PageViewModel? CurrentPage
    {
        get => _currentPage;
        private set => Set(ref _currentPage, value);
    }

    public string CurrentTitle
    {
        get => _currentTitle;
        private set => Set(ref _currentTitle, value);
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!Set(ref _searchText, value))
            {
                return;
            }
            RebuildSearch(value);
        }
    }

    public bool IsSearchOpen
    {
        get => _isSearchOpen;
        set => Set(ref _isSearchOpen, value);
    }

    public bool HasSearchResults => SearchResults.Count > 0;

    public string CpuText { get => _cpuText; private set => Set(ref _cpuText, value); }
    public string GpuText { get => _gpuText; private set => Set(ref _gpuText, value); }
    public string OsText { get => _osText; private set => Set(ref _osText, value); }
    public string IntegrityText { get => _integrityText; private set => Set(ref _integrityText, value); }
    public string ProfileText { get => _profileText; private set => Set(ref _profileText, value); }
    public string SessionText { get => _sessionText; private set => Set(ref _sessionText, value); }

    public string ToastMessage { get => _toastMessage; private set => Set(ref _toastMessage, value); }
    public string ToastSub { get => _toastSub; private set => Set(ref _toastSub, value); }
    public bool IsToastVisible { get => _isToastVisible; private set => Set(ref _isToastVisible, value); }
    public bool ShowToastSub => ToastSub.Length > 0;

    public string VersionText => "Atom ToolBox v" + Atom.Toolbox.Infrastructure.SystemInfo.AppVersion.Text;
    /// <summary>Shown 42 px high; the files are 126 px, which is sharp up to 300% display scaling.</summary>
    public System.Windows.Media.ImageSource Logo => LoadLogo(_settings.Current.Theme == AppTheme.Light
        ? "pack://application:,,,/Assets/Logos/small/logo-light.png"
        : "pack://application:,,,/Assets/Logos/small/logo-dark.png");

    internal static System.Windows.Media.Imaging.BitmapImage LoadLogo(string uri)
    {
        var image = new System.Windows.Media.Imaging.BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri(uri, UriKind.Absolute);
        image.DecodePixelHeight = 126;
        image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        return image;
    }

    public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }
        _initialized = true;

        var startPage = Atom.Toolbox.Infrastructure.SystemInfo.TestMode.Variable("ATOM_START_PAGE");
        Navigate(string.IsNullOrWhiteSpace(startPage) ? "dashboard" : startPage);
        ModestUpdate();
        await RefreshHeaderAsync().ConfigureAwait(true);

        var integrity = await _integrity.VerifyAsync().ConfigureAwait(true);
        IntegrityText = integrity.Ok ? "SYSTEM_SECURE" : "INTEGRITY_WARN";

        // Build the search index when the window is idle, so the first keystroke has no delay.
        _ = System.Windows.Application.Current?.Dispatcher.BeginInvoke(
            new Action(() => _ = _searchIndex.Value),
            System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Quick page changes share one reading instead of queueing up.</summary>
    public Task RefreshHeaderAsync() =>
        _headerRefresh is { IsCompleted: false } running ? running : _headerRefresh = ReadHeaderAsync();

    private async Task ReadHeaderAsync()
    {
        try
        {
            var snapshot = await _probe.CaptureAsync().ConfigureAwait(true);
            ModestUpdate(snapshot);
        }
        catch (Exception ex)
        {
            AppLog.Error("header", ex);
        }
    }

    private void ModestUpdate(Domain.System.SystemSnapshot? snapshot = null)
    {
        if (snapshot is not null)
        {
            CpuText = $"CPU: {snapshot.CpuPercent}%";
            GpuText = $"GPU: {snapshot.GpuName}";
            OsText = $"OS: {snapshot.OsBuild}";
            SessionText = FormatUptime(snapshot.Uptime);
        }

        ProfileText = _settings.ActiveProfile;
    }

    public void Navigate(string? pageId)
    {
        if (string.IsNullOrWhiteSpace(pageId))
        {
            return;
        }

        if (string.Equals(pageId, "optimizer", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                const string optimizerUrl = "https://www.atom-os.com/optimizer";
                _environment.OpenUrl(optimizerUrl);
                ShowToast("OPENING ATOM OPTIMIZER", optimizerUrl);
            }
            catch (Exception ex)
            {
                ShowToast("COULD NOT OPEN BROWSER", ex.Message);
            }

            return;
        }

        _pages.SetShell(this);
        CurrentPage?.Deactivate();
        var page = PageFor(pageId);
        if (page is null)
        {
            return;
        }

        page.Activate();
        if (ReferenceEquals(page, CurrentPage))
        {
            CurrentPage = null; // Opening the page that is open starts it at the top again.
        }
        CurrentPage = page;
        CurrentTitle = page.Title;
        PageShown?.Invoke();
        _ = LoadPageAsync(page);
        UpdateActiveNav(pageId);
    }

    /// <summary>A visited page is kept: its rows, its log and a change that still runs are there on return.</summary>
    private PageViewModel? PageFor(string pageId)
    {
        if (!_kept.TryGetValue(pageId, out var page) && _pages.Create(pageId) is { } created)
        {
            _kept[pageId] = page = created;
        }
        return page;
    }

    private async Task LoadPageAsync(PageViewModel page)
    {
        try
        {
            // Coming back while the page still reads its data: wait for that reading, start no second one.
            if (!_loading.TryGetValue(page, out var load) || load.IsCompleted)
            {
                _loading[page] = load = page.LoadAsync();
            }
            await load.ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ShowToast("PAGE FAILED TO LOAD", ex.Message);
            AppLog.Error("page-load", ex);
            return;
        }

        if (ReferenceEquals(CurrentPage, page))
        {
            PageReady?.Invoke();
            _ = RefreshHeaderAsync();
        }
    }

    private void UpdateActiveNav(string pageId)
    {
        foreach (var group in NavGroups)
        {
            foreach (var item in group.Items)
            {
                item.IsActive = item.Id == pageId;
            }
        }
    }

    /// <summary>The new page is on screen; its data may still be loading.</summary>
    public event Action? PageShown;

    /// <summary>The page's data is loaded.</summary>
    public event Action? PageReady;

    private void RebuildSearch(string text)
    {
        var query = text.Trim();
        IReadOnlyList<SearchEntry> found = query.Length == 0 ? [] : _searchIndex.Value.Search(query, 40);

        // Same results as before (typing one more letter often changes nothing): keep the list.
        if (found.Count == SearchResults.Count &&
            found.Select(e => (e.PageId, e.Title)).SequenceEqual(SearchResults.Select(r => (r.PageId, r.Title))))
        {
            IsSearchOpen = found.Count > 0;
            return;
        }

        SearchResults = new ObservableCollection<SearchResultViewModel>(found.Select(e => new SearchResultViewModel
        {
            Title = e.Title,
            Subtitle = e.Subtitle,
            Tag = e.Tag,
            PageId = e.PageId,
            FocusName = e.FocusName
        }));
        IsSearchOpen = SearchResults.Count > 0;
        Raise(nameof(HasSearchResults));
    }

    /// <summary>Opens the result's page; the window then scrolls to and highlights the row.</summary>
    public void OpenSearchResult(SearchResultViewModel? result)
    {
        if (result is null)
        {
            return;
        }
        SearchText = "";
        IsSearchOpen = false;
        _pendingFocus = result.FocusName;
        Navigate(result.PageId);
    }

    /// <summary>The row to highlight on the page that just loaded, once.</summary>
    public string? TakePendingFocus()
    {
        var focus = _pendingFocus;
        _pendingFocus = null;
        return focus;
    }

    private static readonly Dictionary<string, string> PageKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["dashboard"] = "home overview system info cpu gpu ram",
        ["monitor"] = "background processes cpu ram memory usage block kill",
        ["shortcuts"] = "windows tools control panel msconfig regedit device manager services",
        ["windows"] = "tweaks optimize explorer system performance",
        ["gaming"] = "fps latency game mode input lag optimize",
        ["gpu"] = "graphics nvidia amd intel driver",
        ["power"] = "cpu performance battery throttling",
        ["network"] = "internet ping latency tcp dns wifi",
        ["privacy"] = "telemetry tracking ads diagnostics data collection",
        ["fixes"] = "repair fix broken troubleshoot reset problem",
        ["contextmenu"] = "right click explorer menu copy path take ownership powershell here",
        ["brave"] = "browser brave debloat",
        ["debloat"] = "remove uninstall bloatware preinstalled apps xbox cortana store appx",
        ["cleaner"] = "clean temp junk cache disk space free",
        ["powerplans"] = "power plan scheme ultimate performance battery",
        ["startup"] = "startup boot autorun programs login",
        ["personalize"] = "theme dark mode taskbar start menu appearance accent",
        ["backup"] = "restore point registry backup",
        ["apps"] = "install download apps installer software",
        ["applist"] = "uninstall installed programs software remove",
        ["history"] = "undo revert history log changes",
        ["settings"] = "theme dark light smooth scrolling license preferences",
        ["winupdate"] = "windows update pause drivers",
        ["dns"] = "dns server resolver latency",
        ["drivers"] = "drivers update hardware",
        ["advpower"] = "advanced power settings hidden"
    };

    /// <summary>
    /// Pages, every catalog tweak, and the rows of pages whose rows are fixed (repairs, apps,
    /// shortcuts, cleaner tasks, ready-made power plans). Those pages are only constructed here;
    /// nothing is loaded or run.
    /// </summary>
    private SearchIndex BuildSearchIndex()
    {
        var entries = new List<SearchEntry>();
        foreach (var item in NavGroups.SelectMany(g => g.Items).Where(i => i.Id != "optimizer"))
        {
            entries.Add(new SearchEntry(item.Label, "Open the " + item.Label.ToLowerInvariant() + " page", "PAGE", item.Id,
                Keywords: PageKeywords.GetValueOrDefault(item.Id, ""), Boost: 6));
        }

        foreach (var page in _catalog.Pages)
        {
            foreach (var tweak in page.Tweaks)
            {
                entries.Add(new SearchEntry(tweak.Name, tweak.Description, page.Tag, page.Id, tweak.Name, tweak.Id.Replace('_', ' ')));
            }
        }

        var rowPages = new (string Id, string Tag)[]
        {
            ("fixes", "FIX"), ("apps", "APP"), ("shortcuts", "SHORTCUT"), ("cleaner", "CLEANER")
        };
        _pages.SetShell(this);
        foreach (var (id, tag) in rowPages)
        {
            try
            {
                var page = PageFor(id);
                if (page is null)
                {
                    continue;
                }
                foreach (var row in page.Sections.SelectMany(s => s.Items))
                {
                    var name = row.GetType().GetProperty("Name")?.GetValue(row) as string;
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }
                    var description = row.GetType().GetProperty("Description")?.GetValue(row) as string ?? page.Title;
                    entries.Add(new SearchEntry(name, description, tag, id, name));
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("search-index:" + id, ex);
            }
        }

        try
        {
            if (PageFor("powerplans") is Pages.PowerPlansViewModel plans)
            {
                foreach (var plan in plans.BundledPlans)
                {
                    entries.Add(new SearchEntry(plan.Name, plan.Description, "POWER PLAN", "powerplans", plan.Name, "power plan scheme"));
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("search-index:powerplans", ex);
        }

        return new SearchIndex(entries);
    }

    public void ShowToast(string message, string? sub = null)
    {
        ToastMessage = message;
        ToastSub = sub ?? "";
        Raise(nameof(ShowToastSub));
        IsToastVisible = true;
        _toastSource?.Cancel();
        _toastSource?.Dispose();
        _toastSource = new CancellationTokenSource();
        var token = _toastSource.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(2800, token).ConfigureAwait(false);
                await System.Windows.Application.Current.Dispatcher.InvokeAsync(() => IsToastVisible = false);
            }
            catch (OperationCanceledException)
            {
                // Replaced by a newer toast.
            }
        });
    }

    public async Task ApplyThemeAsync(AppTheme theme)
    {
        await _themeApplier(theme).ConfigureAwait(true);
    }

    public void RefreshThemeDependentState() => Raise(nameof(Logo));

    private IReadOnlyList<NavGroupViewModel> BuildNavigation()
    {
        return
        [
            Group("SYSTEM", "DASHBOARD", "BACKGROUND MONITOR", "SHORTCUTS"),
            Group("OPTIMIZATIONS", "WINDOWS", "GAMING", "GPU", "POWER", "NETWORK", "PRIVACY SETTINGS"),
            Group("TOOLS & UTILITIES", "FIXES & REPAIRS", "CONTEXT MENU", "BRAVE DEBLOATER", "WINDOWS DEBLOAT", "CLEANER", "POWER PLANS", "STARTUP MANAGER", "PERSONALIZE"),
            Advanced(),
            Group("MANAGEMENT & SAFETY", "BACKUP & RESTORE", "APP INSTALLER", "INSTALLED APPS", "HISTORY", "SETTINGS")
        ];
    }

    private static NavGroupViewModel Group(string title, params string[] labels) => new()
    {
        Title = title,
        Items = labels.Select(label => new NavItemViewModel { Id = IdFor(label), Label = label }).ToArray()
    };

    private static NavGroupViewModel Advanced() => new()
    {
        Title = "ADVANCED",
        Items =
        [
            new NavItemViewModel { Id = "advpower", Label = "ADVANCED POWER", IsLocked = true },
            new NavItemViewModel { Id = "winupdate", Label = "WINDOWS UPDATE", IsLocked = true },
            new NavItemViewModel { Id = "dns", Label = "DNS OPTIMIZER", IsLocked = true },
            new NavItemViewModel { Id = "drivers", Label = "DRIVER HUB", IsLocked = true },
            new NavItemViewModel { Id = "optimizer", Label = "GET ATOM OPTIMIZER →", IsCallToAction = true, IsLocked = true },
        ]
    };

    public static string IdFor(string label) => label switch
    {
        "DASHBOARD" => "dashboard",
        "BACKGROUND MONITOR" => "monitor",
        "SHORTCUTS" => "shortcuts",
        "WINDOWS" => "windows",
        "GAMING" => "gaming",
        "GPU" => "gpu",
        "POWER" => "power",
        "NETWORK" => "network",
        "PRIVACY SETTINGS" => "privacy",
        "FIXES & REPAIRS" => "fixes",
        "CONTEXT MENU" => "contextmenu",
        "BRAVE DEBLOATER" => "brave",
        "WINDOWS DEBLOAT" => "debloat",
        "CLEANER" => "cleaner",
        "POWER PLANS" => "powerplans",
        "STARTUP MANAGER" => "startup",
        "PERSONALIZE" => "personalize",
        "BACKUP & RESTORE" => "backup",
        "APP INSTALLER" => "apps",
        "INSTALLED APPS" => "applist",
        "HISTORY" => "history",
        "SETTINGS" => "settings",
        _ => label.ToLowerInvariant()
    };

    private static string FormatUptime(TimeSpan uptime) =>
        $"{(int)uptime.TotalHours:00}:{uptime.Minutes:00}:{uptime.Seconds:00}";
}
