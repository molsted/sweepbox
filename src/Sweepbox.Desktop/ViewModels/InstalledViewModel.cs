using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sweepbox.Core.Engine;
using Sweepbox.Core.Managers;
using Sweepbox.Core.Running;
using Sweepbox.Desktop.Services;

namespace Sweepbox.Desktop.ViewModels;

/// <summary>One installed package in the Installed tab.</summary>
public partial class PackageItem : ViewModelBase
{
    private readonly Action _checkedChanged;

    public PackageItem(InstalledPackage package, Action checkedChanged)
    {
        Package = package;
        _checkedChanged = checkedChanged;
    }

    public InstalledPackage Package { get; }
    public string Name => Package.Name;
    public string Version => Package.Version ?? "";

    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private bool _isVisible = true;

    /// <summary>The measured size; null means unknown. Meaningful only once <see cref="SizeKnown"/> is true.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    private PackageSize? _size;

    /// <summary>False until this package's manager has reported its sizes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    private bool _sizeKnown;

    /// <summary>Empty until reported; "–" when unknown; "≈ 1.2 GB" for an estimate; otherwise "1.2 GB".</summary>
    public string SizeText => !SizeKnown ? ""
        : Size is not { } size ? "–"
        : size.IsEstimate ? "≈ " + DiskUsage.Format(size.Bytes)
        : DiskUsage.Format(size.Bytes);

    partial void OnIsCheckedChanged(bool value) => _checkedChanged();
}

/// <summary>One package the search found that isn't installed, in the "Available to install" section.</summary>
public partial class AvailableItem : ViewModelBase
{
    private readonly Action _checkedChanged;

    public AvailableItem(AvailablePackage package, Action checkedChanged)
    {
        Package = package;
        _checkedChanged = checkedChanged;
    }

    public AvailablePackage Package { get; }
    public string Name => Package.Name;
    public string Description => Package.Description ?? "";
    public bool HasDescription => !string.IsNullOrWhiteSpace(Package.Description);
    public string SourceText => InstalledViewModel.SourceText(Package);
    public string FlagText => Package.MayNeedPassword ? InstalledViewModel.PasswordFlag : "";
    public bool HasFlag => Package.MayNeedPassword;

    [ObservableProperty] private bool _isChecked;

    partial void OnIsCheckedChanged(bool value) => _checkedChanged();
}

/// <summary>One manager (and, for Homebrew, one kind) in the Installed tab.</summary>
public partial class PackageGroup : ViewModelBase
{
    public PackageGroup(string title, IEnumerable<PackageItem> items, string? error)
    {
        Title = title;
        Items = new ObservableCollection<PackageItem>(items);
        Error = error;
    }

    public string Title { get; }

    /// <summary>Re-sorted in place (by moving items), so the same <see cref="PackageItem"/> instances stay.</summary>
    public ObservableCollection<PackageItem> Items { get; }
    public int Count => Items.Count;
    public string? Error { get; }
    public bool HasError => Error is not null;

    /// <summary>An error group has no packages, so it shows no count.</summary>
    public bool ShowCount => !HasError;

    /// <summary>False when the search hides every item and there is no error to show.</summary>
    [ObservableProperty] private bool _isVisible = true;

    /// <summary>
    /// Empty until every item has been reported, or when no size is known; otherwise the sum of the known sizes,
    /// prefixed with "≈ " if any of them is an estimate.
    /// </summary>
    public string TotalText
    {
        get
        {
            if (Items.Any(i => !i.SizeKnown))
                return "";
            var known = Items.Select(i => i.Size).OfType<PackageSize>().ToList();
            if (known.Count == 0)
                return "";
            var text = DiskUsage.Format(known.Sum(s => s.Bytes));
            return known.Any(s => s.IsEstimate) ? "≈ " + text : text;
        }
    }

    /// <summary>Call after changing items' sizes.</summary>
    public void SizesChanged() => OnPropertyChanged(nameof(TotalText));

    /// <summary>Sorts by size (largest first; unreported and unknown last, then by name) or by name.</summary>
    public void Sort(bool bySize)
    {
        var ordered = bySize
            ? Items.OrderBy(i => i is { SizeKnown: true, Size: not null } ? 0 : 1)
                .ThenByDescending(i => i.SizeKnown ? i.Size?.Bytes ?? 0 : 0)
                .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .ToList()
            : Items.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
        for (var target = 0; target < ordered.Count; target++)
        {
            var current = Items.IndexOf(ordered[target]);
            if (current != target)
                Items.Move(current, target);
        }
    }
}

/// <summary>
/// The Installed tab: lists installed packages and uninstalls the ticked ones; the search also finds packages to
/// install and installs the ticked ones.
/// </summary>
public partial class InstalledViewModel : ViewModelBase, IDisposable
{
    public const string BusyText = "Sweepbox is busy – the list will refresh when it finishes";
    public const string PasswordFlag = "asks for your password";
    public const string LibraryNote = "library – adds no command";
    public const string TrustNote = "Installing runs each package's own install scripts. Only install what you trust.";

    /// <summary>Online search starts once the search text has this many characters…</summary>
    private const int SearchMinLength = 2;

    /// <summary>…and hasn't changed for this long.</summary>
    private static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(600);

    /// <summary>How long the confirmation may wait for npm to say which packages add a command.</summary>
    private static readonly TimeSpan NpmCheckBudget = TimeSpan.FromSeconds(10);

    private static readonly string[] GroupTitles =
        ["Homebrew – apps (casks)", "Homebrew – command-line tools", "Chocolatey", "npm (global)"];

    private readonly AppServices _services;
    private readonly Action _showLog;
    private readonly Action _clearLog;
    private readonly Action? _showInstalled;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _measureCts;
    // Incremented whenever Groups is rebuilt; size results for an older list are dropped.
    private int _generation;
    // The inventories the current Groups were built from, so measuring can restart for the same list.
    private IReadOnlyList<ManagerInventory>? _inventories;
    private Task? _loadTask;
    private bool _loadDeferred;
    private bool _disposed;
    private DispatcherTimer? _searchTimer;
    private CancellationTokenSource? _searchCts;
    // Incremented whenever a search starts or is dropped; results for an older search are ignored.
    private int _searchGeneration;
    // The term of the search shown (or running), so a reload can search it again.
    private string? _searchedTerm;

    /// <param name="showLog">Switches to the live log.</param>
    /// <param name="clearLog">Clears the live log; called from the engine once the uninstall run is accepted.</param>
    /// <param name="showInstalled">Switches back to the Installed tab, for when an uninstall can't start.</param>
    public InstalledViewModel(AppServices services, Action showLog, Action clearLog, Action? showInstalled = null)
    {
        _services = services;
        _showLog = showLog;
        _clearLog = clearLog;
        _showInstalled = showInstalled;

        services.Engine.StatusChanged += OnStatusChanged;
        services.Engine.RunCompleted += OnRunCompleted;
        IsBusy = services.Engine.Status.IsRunning;
    }

    public ObservableCollection<PackageGroup> Groups { get; } = [];

    /// <summary>Asks the user to confirm; null (headless) means "not confirmed".</summary>
    public Func<IReadOnlyList<InstalledPackage>, IReadOnlyList<string>, Task<bool>>? Confirm { get; set; }

    /// <summary>Asks the user to confirm an install, given its lines and notes; null (headless) means "not confirmed".</summary>
    public Func<IReadOnlyList<string>, IReadOnlyList<string>, Task<bool>>? ConfirmInstall { get; set; }

    /// <summary>What the search found that isn't installed, in manager order.</summary>
    public ObservableCollection<AvailableItem> Available { get; } = [];

    /// <summary>One line per manager whose search failed.</summary>
    public ObservableCollection<string> SearchErrors { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAvailable))]
    private bool _isSearching;

    /// <summary>The "Available to install" section shows while searching or when the search found or failed something.</summary>
    public bool ShowAvailable => _searchedTerm is not null && (IsSearching || Available.Count > 0 || SearchErrors.Count > 0);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InstallLabel))]
    [NotifyCanExecuteChangedFor(nameof(InstallSelectedCommand))]
    private int _installCount;

    public string InstallLabel => $"Install selected ({InstallCount})";

    /// <summary>"Homebrew app", "Homebrew tool from user/tap", "npm · published by x", "Chocolatey community package".</summary>
    public static string SourceText(AvailablePackage package)
    {
        var slash = package.Name.LastIndexOf('/');
        var tap = package.ManagerId == "brew" && slash > 0 ? " from " + package.Name[..slash] : "";
        return (package.ManagerId, package.Kind) switch
        {
            ("brew", PackageKind.Cask) => "Homebrew app" + tap,
            ("brew", _) => "Homebrew tool" + tap,
            ("npm", _) => package.Publisher is { Length: > 0 } publisher ? $"npm · published by {publisher}" : "npm",
            ("choco", _) => "Chocolatey community package",
            _ => package.ManagerId,
        };
    }

    /// <summary>"zoom (Homebrew app) – asks for your password", plus the npm library note when it adds no command.</summary>
    public static string InstallLine(AvailablePackage package, bool? addsCommand) =>
        $"{package.Name} ({SourceText(package)})" +
        (package.MayNeedPassword ? " – " + PasswordFlag : "") +
        (addsCommand == false ? " – " + LibraryNote : "");

    [ObservableProperty] private string _searchText = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand), nameof(UninstallSelectedCommand), nameof(InstallSelectedCommand))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand), nameof(UninstallSelectedCommand), nameof(InstallSelectedCommand))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UninstallLabel))]
    [NotifyCanExecuteChangedFor(nameof(UninstallSelectedCommand))]
    private int _selectedCount;

    /// <summary>True while package sizes are being measured. Never blocks Refresh or Uninstall.</summary>
    [ObservableProperty] private bool _isMeasuring;

    /// <summary>Sort each group by size instead of by name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortByName))]
    private bool _sortBySize;

    /// <summary>The inverse of <see cref="SortBySize"/>, for the "Name" toggle.</summary>
    public bool SortByName
    {
        get => !SortBySize;
        set => SortBySize = !value;
    }

    /// <summary>The busy text, a listing error, or null.</summary>
    [ObservableProperty] private string? _statusMessage;

    public string UninstallLabel => $"Uninstall selected ({SelectedCount})";

    /// <summary>The group title a package is listed under, as in the confirmation dialog.</summary>
    public static string GroupTitle(InstalledPackage package) => (package.ManagerId, package.Kind) switch
    {
        ("brew", PackageKind.Cask) => GroupTitles[0],
        ("brew", _) => GroupTitles[1],
        ("choco", _) => GroupTitles[2],
        ("npm", _) => GroupTitles[3],
        _ => package.ManagerId,
    };

    /// <summary>"git (Chocolatey)", plus ", also removes git.install" when the package has companions.</summary>
    public static string ConfirmationLine(InstalledPackage package) =>
        $"{package.Name} ({GroupTitle(package)})" +
        (package.Companions is { Count: > 0 } companions ? ", also removes " + string.Join(", ", companions) : "");

    /// <summary>
    /// Starts the first listing; later calls return the same task. While a run is in progress the first
    /// listing waits: the reload when that run completes performs it.
    /// </summary>
    public Task EnsureLoadedAsync()
    {
        if (_loadTask is not null)
            return _loadTask;
        // Both this and the RunCompleted handler run on the UI thread. If the engine is running (or IsBusy hasn't
        // caught up with a run that just finished), RunCompleted's posted reload hasn't run yet and will see the flag.
        if (IsBusy || _services.Engine.Status.IsRunning)
        {
            _loadDeferred = true;
            return Task.CompletedTask;
        }
        return _loadTask = LoadAsync(keepTicks: false);
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private void Refresh() => _loadTask = LoadAsync(keepTicks: false, searchAgain: true);

    private bool CanAct() => !IsBusy && !IsLoading;

    [RelayCommand(CanExecute = nameof(CanUninstall))]
    private async Task UninstallSelectedAsync()
    {
        var packages = Groups.SelectMany(g => g.Items).Where(i => i.IsChecked).Select(i => i.Package).ToList();
        if (packages.Count == 0)
            return;

        var notes = UninstallNotes.For(_services.Settings.Current, packages, Environment.IsPrivilegedProcess);
        if (Confirm is null || !await Confirm(packages, notes))
            return;

        // A run may have started while the dialog was open; don't clear its log.
        if (_services.Engine.Status.IsRunning)
        {
            StatusMessage = BusyText;
            return;
        }

        // Clear the log only once the engine has accepted this run (onStarted runs before its first log line),
        // so a run that started in the meantime keeps its log.
        // Measuring probes the package managers too; don't compete with the uninstall run.
        CancelMeasuring();
        _showLog();
        try
        {
            if (await _services.UninstallAsync(packages, _clearLog) is null)
            {
                // Another run started in the meantime: keep the ticks and say why nothing happened.
                StatusMessage = BusyText;
                _showInstalled?.Invoke();
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not uninstall: {ex.Message}";
            _showInstalled?.Invoke();
            // No run completed, so no reload will remeasure: measure the list shown again (unless a listing is
            // already under way or a run is busy: both end in a listing that measures).
            if (_inventories is { } inventories && _loadCts is null && !IsBusy)
                StartMeasuring(inventories);
        }
    }

    private bool CanUninstall() => CanAct() && SelectedCount > 0;

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private async Task InstallSelectedAsync()
    {
        var packages = Available.Where(i => i.IsChecked).Select(i => i.Package).ToList();
        if (packages.Count == 0)
            return;

        // Most npm search hits are libraries: say so for those that add no command.
        var addsCommand = new Dictionary<string, bool?>();
        using (var budget = new CancellationTokenSource(NpmCheckBudget))
        {
            foreach (var npm in packages.Where(p => p.ManagerId == "npm"))
            {
                try
                {
                    addsCommand[npm.Name] = await _services.NpmAddsCommandAsync(npm.Name, budget.Token);
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"Couldn't check whether {npm.Name} adds a command: {ex.Message}");
                }
            }
        }

        var lines = packages.Select(p => InstallLine(p, addsCommand.GetValueOrDefault(p.Name))).ToList();
        List<string> notes = [TrustNote, .. UninstallNotes.ForInstall(_services.Settings.Current, packages, Environment.IsPrivilegedProcess)];
        if (ConfirmInstall is null || !await ConfirmInstall(lines, notes))
            return;

        // A run may have started while the dialog was open; don't clear its log.
        if (_services.Engine.Status.IsRunning)
        {
            StatusMessage = BusyText;
            return;
        }

        // Searching and measuring probe the package managers too; don't compete with the install run.
        CancelMeasuring();
        CancelSearch();
        _showLog();
        try
        {
            if (await _services.InstallAsync(packages, _clearLog) is null)
            {
                StatusMessage = BusyText;
                _showInstalled?.Invoke();
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not install: {ex.Message}";
            _showInstalled?.Invoke();
            if (_inventories is { } inventories && _loadCts is null && !IsBusy)
                StartMeasuring(inventories);
        }
    }

    private bool CanInstall() => CanAct() && InstallCount > 0;

    partial void OnSearchTextChanged(string value)
    {
        ApplyFilter();
        ScheduleSearch();
    }

    /// <summary>Restarts the pause-in-typing timer; a term too short to search drops the results at once.</summary>
    private void ScheduleSearch()
    {
        if (_disposed)
            return;
        _searchTimer ??= new DispatcherTimer(SearchDelay, DispatcherPriority.Background, (_, _) =>
        {
            _searchTimer?.Stop();
            StartSearch(keepTicks: true);
        });
        _searchTimer.Stop();
        if (SearchText.Trim().Length < SearchMinLength)
        {
            DropSearch();
            return;
        }
        _searchTimer.Start();
    }

    /// <summary>Return in the search box: search now instead of waiting for the pause in typing.</summary>
    [RelayCommand]
    private void SearchNow()
    {
        _searchTimer?.Stop();
        StartSearch(keepTicks: true);
    }

    /// <summary>Searches the managers for the current text, unless it's too short or a run is busy.</summary>
    private void StartSearch(bool keepTicks)
    {
        var term = SearchText.Trim();
        if (_disposed || term.Length < SearchMinLength)
            return;
        if (IsBusy)
        {
            // Searching probes the package managers; the reload after the run searches again.
            _searchedTerm = term;
            return;
        }
        var ticked = keepTicks ? Available.Where(i => i.IsChecked).Select(i => i.Package.Key).ToHashSet() : [];
        CancelSearch();
        var generation = ++_searchGeneration;
        var cts = _searchCts = new CancellationTokenSource();
        _searchedTerm = term;
        Available.Clear();
        SearchErrors.Clear();
        IsSearching = true;
        UpdateInstallCount();
        _ = SearchAsync(term, generation, ticked, cts);
    }

    private async Task SearchAsync(string term, int generation, HashSet<PackageKey> ticked, CancellationTokenSource cts)
    {
        try
        {
            await Task.Run(() => _services.Inventory.SearchAsync(term,
                (id, found, error) => Dispatcher.UIThread.Post(() => ApplySearchResults(id, found, error, generation, ticked, cts)),
                cts.Token));
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Replaced by a newer search, a run, or the window closed.
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Could not search: {ex.Message}");
        }
        finally
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_searchCts == cts)
                {
                    _searchCts = null;
                    if (!_disposed)
                        IsSearching = false;
                }
                cts.Dispose();
            });
        }
    }

    private void ApplySearchResults(string managerId, IReadOnlyList<AvailablePackage> found, string? error, int generation,
        HashSet<PackageKey> ticked, CancellationTokenSource cts)
    {
        if (_disposed || generation != _searchGeneration || cts.IsCancellationRequested)
            return;
        if (error is not null)
        {
            var name = _services.Engine.Managers.FirstOrDefault(m => m.Id == managerId)?.ShortName ?? managerId;
            SearchErrors.Add($"Couldn't search {name}");
        }
        var installed = _inventories?.SelectMany(i => i.Packages).ToList() ?? [];
        foreach (var package in AvailableFilter.Exclude(found, installed))
            Available.Add(new AvailableItem(package, UpdateInstallCount) { IsChecked = ticked.Contains(package.Key) });
        UpdateInstallCount();
        OnPropertyChanged(nameof(ShowAvailable));
    }

    private void RemoveInstalledFromAvailable()
    {
        if (_inventories is null || Available.Count == 0)
            return;
        var keep = AvailableFilter.Exclude([.. Available.Select(i => i.Package)], [.. _inventories.SelectMany(i => i.Packages)])
            .Select(p => p.Key).ToHashSet();
        foreach (var item in Available.Where(i => !keep.Contains(i.Package.Key)).ToList())
            Available.Remove(item);
        UpdateInstallCount();
        OnPropertyChanged(nameof(ShowAvailable));
    }

    /// <summary>Cancels a search in progress; its results are ignored.</summary>
    private void CancelSearch()
    {
        _searchGeneration++;
        _searchCts?.Cancel();
    }

    /// <summary>Clears the search results (and their ticks), e.g. when the search box is emptied.</summary>
    private void DropSearch()
    {
        CancelSearch();
        _searchedTerm = null;
        Available.Clear();
        SearchErrors.Clear();
        IsSearching = false;
        UpdateInstallCount();
        OnPropertyChanged(nameof(ShowAvailable));
    }

    private void UpdateInstallCount() => InstallCount = Available.Count(i => i.IsChecked);

    partial void OnSortBySizeChanged(bool value)
    {
        foreach (var group in Groups)
            group.Sort(value);
    }

    partial void OnIsBusyChanged(bool value)
    {
        if (value)
        {
            // Measuring and searching probe the package managers too; the reload after the run does both again.
            CancelMeasuring();
            if (_searchCts is not null)
            {
                CancelSearch();
                IsSearching = false;
            }
            StatusMessage = BusyText;
        }
        else if (StatusMessage == BusyText)
            StatusMessage = null;
    }

    /// <param name="keepTicks">Tick the same packages (by manager, name and kind) in the new list.</param>
    /// <param name="searchAgain">Afterwards, search again for the current text (search ticks are kept only with keepTicks).</param>
    private async Task LoadAsync(bool keepTicks, bool searchAgain = false)
    {
        _loadCts?.Cancel();
        CancelMeasuring();
        var cts = _loadCts = new CancellationTokenSource();
        IsLoading = true;
        if (StatusMessage != BusyText)
            StatusMessage = null;
        try
        {
            var inventories = await _services.Inventory.ListAsync(cts.Token);
            if (!cts.IsCancellationRequested)
            {
                BuildGroups(inventories, keepTicks);
                _inventories = inventories;
                // Results that arrived before this list (or for an older one) may name packages that are installed.
                RemoveInstalledFromAvailable();
                StartMeasuring(inventories);
                if (searchAgain && _searchedTerm is not null)
                    StartSearch(keepTicks);
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Replaced by a newer listing, or the window closed.
        }
        catch (Exception ex)
        {
            if (!cts.IsCancellationRequested)
                StatusMessage = $"Could not list packages: {ex.Message}";
        }
        finally
        {
            if (_loadCts == cts)
            {
                _loadCts = null;
                IsLoading = false;
            }
            cts.Dispose();
        }
    }

    private void BuildGroups(IReadOnlyList<ManagerInventory> inventories, bool keepTicks)
    {
        var ticked = keepTicks
            ? Groups.SelectMany(g => g.Items).Where(i => i.IsChecked).Select(i => Key(i.Package)).ToHashSet()
            : [];
        _generation++;
        Groups.Clear();
        foreach (var inventory in inventories.OrderBy(i => ManagerRank(i.ManagerId)))
        {
            var groups = inventory.Packages.GroupBy(GroupTitle)
                .Select(g => (Title: g.Key, Items: g
                    .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(p => new PackageItem(p, UpdateSelectedCount) { IsChecked = ticked.Contains(Key(p)) })
                    .ToList()))
                .ToList();
            var errorTitle = inventory.Error is null ? null : ErrorGroupTitle(inventory);
            if (errorTitle is not null && groups.All(g => g.Title != errorTitle))
                groups.Add((errorTitle, []));
            foreach (var (title, items) in groups.OrderBy(g => Rank(g.Title)))
                Groups.Add(new PackageGroup(title, items, title == errorTitle ? inventory.Error : null));
        }

        if (Groups.Count == 0 && StatusMessage is null)
            StatusMessage = "No supported package managers were found.";
        UpdateSelectedCount();
        ApplyFilter();

        static (string, string, PackageKind) Key(InstalledPackage p) => (p.ManagerId, p.Name, p.Kind);
    }

    private void StartMeasuring(IReadOnlyList<ManagerInventory> inventories)
    {
        CancelMeasuring();
        if (_disposed)
            return;
        var cts = _measureCts = new CancellationTokenSource();
        IsMeasuring = true;
        _ = MeasureAsync(inventories, _generation, cts);
    }

    private async Task MeasureAsync(IReadOnlyList<ManagerInventory> inventories, int generation, CancellationTokenSource cts)
    {
        try
        {
            // Measuring walks the disk; keep it off the UI thread. Results are applied on the UI thread.
            await Task.Run(() => _services.Inventory.MeasureAsync(inventories,
                sizes => Dispatcher.UIThread.Post(() => ApplySizes(sizes, generation, cts)), cts.Token));
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Replaced by a newer listing, an uninstall, or the window closed.
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Could not measure package sizes: {ex.Message}");
        }
        finally
        {
            // Queued after the last ApplySizes post, so IsMeasuring clears once every result is shown.
            Dispatcher.UIThread.Post(() =>
            {
                if (_measureCts == cts)
                {
                    _measureCts = null;
                    if (!_disposed)
                        IsMeasuring = false;
                }
                cts.Dispose();
            });
        }
    }

    private void ApplySizes(IReadOnlyDictionary<PackageKey, PackageSize?> sizes, int generation, CancellationTokenSource cts)
    {
        // A cancelled measurement may have posted results made from cancelled (failed-looking) probes: drop them.
        // Reading IsCancellationRequested is safe even after the CTS is disposed.
        if (_disposed || generation != _generation || cts.IsCancellationRequested)
            return;
        foreach (var group in Groups)
        {
            var changed = false;
            foreach (var item in group.Items)
            {
                if (!sizes.TryGetValue(PackageKey.Of(item.Package), out var size))
                    continue;
                item.Size = size;
                item.SizeKnown = true;
                changed = true;
            }
            if (!changed)
                continue;
            group.SizesChanged();
            if (SortBySize)
                group.Sort(bySize: true);
        }
    }

    // Cancels a measurement in progress. IsMeasuring stays true until its task ends (or a new one replaces it).
    private void CancelMeasuring() => _measureCts?.Cancel();

    /// <summary>
    /// The group a listing error is shown in. A Homebrew error with casks listed means the formulae failed;
    /// otherwise the error is shown under the manager's first group.
    /// </summary>
    private static string ErrorGroupTitle(ManagerInventory inventory) => inventory.ManagerId switch
    {
        "brew" => inventory.Packages.Count > 0 ? GroupTitles[1] : GroupTitles[0],
        "choco" => GroupTitles[2],
        "npm" => GroupTitles[3],
        _ => inventory.DisplayName,
    };

    private static int ManagerRank(string managerId) => managerId switch
    {
        "brew" => 0,
        "choco" => 1,
        "npm" => 2,
        _ => int.MaxValue,
    };

    private static int Rank(string title) => Array.IndexOf(GroupTitles, title) is var i and >= 0 ? i : int.MaxValue;

    private void ApplyFilter()
    {
        var query = SearchText.Trim();
        foreach (var group in Groups)
        {
            foreach (var item in group.Items)
                item.IsVisible = query.Length == 0 || item.Name.Contains(query, StringComparison.OrdinalIgnoreCase);
            group.IsVisible = group.HasError || group.Items.Any(i => i.IsVisible);
        }
    }

    // Counts every ticked item, including those the search hides.
    private void UpdateSelectedCount() => SelectedCount = Groups.Sum(g => g.Items.Count(i => i.IsChecked));

    private void OnStatusChanged(EngineStatus _) => Dispatcher.UIThread.Post(() =>
    {
        if (!_disposed)
            IsBusy = _services.Engine.Status.IsRunning;
    });

    private void OnRunCompleted(RunReport report) => Dispatcher.UIThread.Post(() =>
    {
        // Reload only if the list was shown (or asked for) before. Ticks survive a maintenance run;
        // after an install or uninstall they clear. What was installed leaves the search results.
        if (_disposed || (_loadTask is null && !_loadDeferred))
            return;
        _loadDeferred = false;
        _loadTask = LoadAsync(keepTicks: MaintenanceEngine.IsMaintenance(report.Trigger), searchAgain: true);
    });

    public void Dispose()
    {
        _disposed = true;
        _services.Engine.StatusChanged -= OnStatusChanged;
        _services.Engine.RunCompleted -= OnRunCompleted;
        _loadCts?.Cancel();
        CancelMeasuring();
        _searchTimer?.Stop();
        CancelSearch();
    }
}
