using System.Collections.ObjectModel;
using AppShelf.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;

namespace AppShelf.ViewModels;

/// <summary>What is installed, what can be updated and what is happening now. Used only on the UI thread.</summary>
public partial class LibraryViewModel : ObservableObject
{
    readonly Services _s;
    readonly DispatcherQueue _ui = DispatcherQueue.GetForCurrentThread();
    readonly Dictionary<string, AppItem> _items = [];
    readonly HashSet<string> _refreshing = [];

    public LibraryViewModel(Services s)
    {
        _s = s;
        s.Queue.Changed += op => _ui.TryEnqueue(() => OnOperation(op));
    }

    [ObservableProperty] public partial IReadOnlyList<AppItem> Installed { get; set; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(UpdateCount), nameof(HasUpdates), nameof(UpdateHeadline), nameof(UpdateDetail), nameof(NothingToUpdate)), NotifyCanExecuteChangedFor(nameof(UpdateAllCommand))]
    public partial IReadOnlyList<AppItem> Updates { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<AppItem> Ignored { get; set; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(UpdateHeadline), nameof(UpdateDetail), nameof(NothingToUpdate)), NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    public partial bool IsLoading { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasProblem), nameof(UpdateHeadline), nameof(NothingToUpdate))] public partial string Problem { get; set; } = "";
    [ObservableProperty] public partial int ActiveCount { get; set; }

    public ObservableCollection<ActivityItem> Activity { get; } = [];
    public bool HasProblem => Problem.Length > 0;
    public int UpdateCount => Updates.Count;
    public bool HasUpdates => UpdateCount > 0;
    public bool NothingToUpdate => !IsLoading && !HasUpdates && !HasProblem;
    public string UpdateHeadline => HasUpdates ? UpdateCount == 1 ? "1 update available" : $"{UpdateCount} updates available"
        : IsLoading ? "Checking for updates" : HasProblem ? "Could not check everything" : "Everything is up to date";
    public string UpdateDetail => HasUpdates ? string.Join(", ", Updates.Take(3).Select(u => u.Name)) + (UpdateCount > 3 ? $" and {UpdateCount - 3} more" : "")
        : IsLoading ? "This can take a few seconds" : $"{Installed.Count} apps on this PC";
    bool Idle => !IsLoading;

    /// <summary>Returns the shared item, and fills in whatever this copy knows that it did not.</summary>
    public AppItem Get(AppPackage p)
    {
        if (!_items.TryGetValue(p.Key, out var item)) return _items[p.Key] = new(_s, p);
        var old = item.Package;
        var merged = old with
        {
            Source = old.Source.Length > 0 ? old.Source : p.Source, Summary = p.Summary.Length > 0 ? p.Summary : old.Summary,
            AvailableVersion = old.InstalledVersion is null ? p.AvailableVersion ?? old.AvailableVersion : old.AvailableVersion
        };
        if (merged != old) item.Package = merged;
        return item;
    }

    /// <summary>The Discover banner has a longer description, so it is the one item that is a copy. It mirrors the shared one.</summary>
    public AppItem GetSpotlight(AppPackage p)
    {
        var shared = Get(p with { Summary = "" });
        var copy = new AppItem(_s, shared.Package with { Summary = p.Summary }) { Operation = shared.Operation };
        var weak = new WeakReference<AppItem>(copy); // the banner comes and goes; the shared item stays
        void Mirror(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (!weak.TryGetTarget(out var c)) { shared.PropertyChanged -= Mirror; return; }
            if (e.PropertyName == nameof(AppItem.Package)) c.Package = shared.Package with { Summary = p.Summary };
            else if (e.PropertyName == nameof(AppItem.Artwork)) c.ArtworkChanged();
            else if (e.PropertyName == nameof(AppItem.StatusText) && shared.Operation is { } op) c.OperationChanged(op);
        }
        shared.PropertyChanged += Mirror;
        return copy;
    }

    Task<IReadOnlyList<AppItem>>? _catalogue;

    /// <summary>Every WinGet app by name, letters before digits and symbols. Loaded once, when first needed.</summary>
    public Task<IReadOnlyList<AppItem>> CatalogueAsync()
    {
        if (_catalogue is null or { IsFaulted: true } or { IsCanceled: true }) _catalogue = Load();
        return _catalogue;

        async Task<IReadOnlyList<AppItem>> Load()
        {
            var winget = _s.Providers.OfType<WinGetProvider>().First();
            var sorted = await Task.Run(async () => (await winget.CatalogueAsync()).DistinctBy(p => p.Key)
                .OrderBy(p => p.Name.Length == 0 || !char.IsLetter(p.Name[0])).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList());
            return sorted.Select(Get).ToList();
        }
    }

    [RelayCommand(CanExecute = nameof(Idle))]
    async Task Refresh()
    {
        IsLoading = true;
        try
        {
            // Each source appears as soon as it is ready: pip can take much longer than winget.
            var results = await Task.WhenAll(_s.Providers.Select(LoadAsync));
            Problem = string.Join(" ", results.Where(r => r.Length > 0));
        }
        finally { IsLoading = false; }
    }

    /// <summary>Loads or clears one source, after it is turned on or off.</summary>
    public async Task ReloadAsync(IPackageProvider provider) { if (await LoadAsync(provider) is { Length: > 0 } problem) Problem = problem; }

    async Task<string> LoadAsync(IPackageProvider provider)
    {
        try
        {
            if (!_s.IsEnabled(provider) || !await provider.IsAvailableAsync())
            {
                Apply(provider.Id, []);
                return provider.Id == "winget" ? "WinGet is not available. Install App Installer from the Microsoft Store, then refresh." : "";
            }
            Apply(provider.Id, await provider.ListInstalledAsync());
            return "";
        }
        catch (PackageException e) { return $"{provider.DisplayName}: {e.Message}"; }
        catch (Exception e) when (e is System.Text.Json.JsonException or System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return $"{provider.DisplayName} did not answer as expected, so its apps may be missing.";
        }
    }

    void Apply(string provider, IReadOnlyList<AppPackage> found)
    {
        var now = found.GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.First());
        foreach (var item in _items.Values.Where(i => i.Package.Provider == provider && i.IsInstalled && !now.ContainsKey(i.Package.Key)).ToList())
            item.Package = item.Package with { InstalledVersion = null, HasUpdate = false };
        foreach (var p in now.Values)
        {
            if (!_items.TryGetValue(p.Key, out var item)) { _items[p.Key] = new(_s, p); continue; }
            item.Package = p with { Summary = item.Package.Summary }; // the installed list has no descriptions
        }
        Rebuild();
    }

    void Rebuild()
    {
        Installed = _items.Values.Where(i => i.IsInstalled).OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        Updates = Installed.Where(i => i.HasUpdate && !i.IsIgnored).ToList();
        Ignored = Installed.Where(i => i.HasUpdate && i.IsIgnored).ToList();
    }

    [RelayCommand(CanExecute = nameof(HasUpdates))]
    void UpdateAll() { foreach (var u in Updates) if (u.CanAct) u.ActCommand.Execute(null); }

    public void SetIgnored(AppItem item, bool ignored)
    {
        if (ignored) _s.Settings.Ignored.Add(item.Package.Key); else _s.Settings.Ignored.Remove(item.Package.Key);
        _s.Save();
        Rebuild();
    }

    async void OnOperation(Operation op)
    {
        var item = Get(op.Package);
        item.OperationChanged(op);
        var line = Activity.FirstOrDefault(a => a.Operation == op);
        if (line is null) Activity.Insert(0, new(_s, op, item)); else line.Refresh();
        ActiveCount = Activity.Count(a => a.IsActive);
        if (op.State != OperationState.Succeeded) return;

        // Ask the provider what is really there now, instead of assuming.
        if (!_refreshing.Add(op.Package.Provider)) return;
        try { if (await LoadAsync(_s.Providers.First(p => p.Id == op.Package.Provider)) is { Length: > 0 } problem) Problem = problem; }
        finally { _refreshing.Remove(op.Package.Provider); }
    }

    public async Task LoadArtworkAsync()
    {
        if (!_s.Settings.WebArtwork) return;
        await _s.Artwork.LoadAsync();
        foreach (var i in _items.Values.ToList()) i.ArtworkChanged();
    }

    public void ArtworkSettingChanged() { foreach (var i in _items.Values.ToList()) i.ArtworkChanged(); _ = LoadArtworkAsync(); }

    /// <summary>
    /// Asks every source at once and reports each time one answers, so a slow catalogue never holds up the others.
    /// Apps stay in the order of Services.Providers, desktop apps first: developer catalogues have a package for almost any word.
    /// </summary>
    public async Task SearchAsync(string query, Action<List<AppItem>, string, bool> report, CancellationToken ct)
    {
        int Rank(AppPackage p) => p.Name.Equals(query, StringComparison.OrdinalIgnoreCase) ? 0 : p.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 1 : p.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ? 2 : 3;
        var providers = _s.Providers.Where(_s.IsEnabled).ToList();
        var found = new List<AppItem>?[providers.Count];
        var problems = new List<string>();
        int waiting = providers.Count;

        await Task.WhenAll(providers.Select(async (p, n) =>
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(25));
            try
            {
                if (await p.IsAvailableAsync(limit.Token)) found[n] = (await p.SearchAsync(query, limit.Token)).OrderBy(Rank).Select(Get).ToList();
            }
            catch (PackageException e) { problems.Add($"{p.DisplayName}: {e.Message}"); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { problems.Add($"{p.DisplayName} took too long to answer."); }
            catch (Exception e) when (e is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or IOException) { problems.Add($"{p.DisplayName} did not answer as expected."); }
            ct.ThrowIfCancellationRequested();
            waiting--;
            if (found[n] is { Count: > 0 } || waiting == 0) report(found.OfType<List<AppItem>>().SelectMany(l => l).ToList(), string.Join(" ", problems), waiting == 0);
        }));
    }
}
