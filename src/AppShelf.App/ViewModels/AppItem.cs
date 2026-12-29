using AppShelf.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AppShelf.ViewModels;

/// <summary>One app as shown on screen. Every page shares the same instance, so progress shows everywhere at once.</summary>
public partial class AppItem : ObservableObject
{
    readonly Services _s;
    public AppItem(Services s, AppPackage package) { _s = s; Package = package; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Name), nameof(Subtitle), nameof(QuietSubtitle), nameof(Summary), nameof(SourceName), nameof(VersionText), nameof(VersionFrom), nameof(VersionTo), nameof(SourceAndVersion), nameof(ShowInstall), nameof(ShowUpdate), nameof(ShowInstalled), nameof(ActionLabel), nameof(CanAct), nameof(IsInstalled), nameof(HasUpdate), nameof(ActionName), nameof(UninstallName)),
     NotifyCanExecuteChangedFor(nameof(ActCommand), nameof(UninstallCommand))]
    public partial AppPackage Package { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsWorking), nameof(ShowInstall), nameof(ShowUpdate), nameof(ShowInstalled), nameof(Problem), nameof(IsInUse), nameof(CloseLabel), nameof(CloseName), nameof(QuietSubtitle), nameof(StatusText), nameof(Percent), nameof(IsIndeterminate)), NotifyCanExecuteChangedFor(nameof(ActCommand), nameof(UninstallCommand))]
    public partial Operation? Operation { get; set; }

    public string Name => Package.Name;
    /// <summary>What a screen reader says for a row in a list.</summary>
    public override string ToString() => Name;
    public string Summary => Package.Summary;
    /// <summary>Ids of apps from no catalogue are registry keys, which mean nothing to people.</summary>
    public string Subtitle => Package.Summary.Length > 0 ? Package.Summary : Package.Source.Length == 0 || Package.Id == Package.Name ? "" : Package.Id;
    public string SourceName => Package.Source switch { "winget" => "WinGet", "msstore" => "Microsoft Store", "" => "Other", _ => _s.Providers.First(p => p.Id == Package.Provider).DisplayName };
    public bool IsInstalled => Package.InstalledVersion is not null;
    public bool HasUpdate => Package.HasUpdate;
    public bool IsIgnored => _s.Settings.Ignored.Contains(Package.Key);
    public string VersionText => HasUpdate ? $"{Package.InstalledVersion}  →  {Package.AvailableVersion}" : Package.InstalledVersion ?? Package.AvailableVersion ?? "";

    public string VersionFrom => HasUpdate ? $"{Package.InstalledVersion}  →  " : "";
    public string VersionTo => HasUpdate ? Package.AvailableVersion ?? "" : Package.InstalledVersion ?? Package.AvailableVersion ?? "";
    public string SourceAndVersion => VersionTo.Length > 0 ? $"{SourceName}  ·  {VersionTo}" : SourceName;

    // Exactly one of these three, or progress, fills the action slot.
    public bool ShowInstall => !IsWorking && !IsInstalled;
    public bool ShowUpdate => !IsWorking && HasUpdate;
    public bool ShowInstalled => !IsWorking && IsInstalled && !HasUpdate;

    public bool IsWorking => Operation?.IsActive == true;
    /// <summary>Why the last task failed. Goes away when the next one starts.</summary>
    public string Problem => _closeProblem.Length > 0 ? _closeProblem : Operation is { State: OperationState.Failed } o ? $"{o.Kind} failed. {o.Progress.Text}" : "";
    string _closeProblem = "";
    public bool IsInUse => Operation is { State: OperationState.Failed, IsInUse: true };
    public string CloseLabel => Operation?.Kind == OperationKind.Uninstall ? "Close and uninstall" : "Close and update";
    public string CloseName => $"{CloseLabel} {Name}";
    public string QuietSubtitle => Problem.Length > 0 ? "" : Subtitle;
    public string StatusText => Operation?.Progress.Text ?? "";
    public double Percent => Operation?.Progress.Percent ?? 0;
    public bool IsIndeterminate => Operation is { State: OperationState.Running, Progress.Percent: null };

    public string ActionLabel => HasUpdate ? "Update" : IsInstalled ? "Installed" : "Install";
    public string ActionName => $"{ActionLabel} {Name}";
    public string UninstallName => $"Uninstall {Name}";
    public bool CanAct => !IsWorking && (HasUpdate || !IsInstalled);
    /// <summary>App Installer contains WinGet, so AppShelf would stop working without it.</summary>
    public bool CanUninstall => !IsWorking && IsInstalled && !Package.Id.Equals("Microsoft.AppInstaller", StringComparison.OrdinalIgnoreCase);

    [RelayCommand(CanExecute = nameof(CanAct))]
    void Act() => _s.Queue.Add(HasUpdate ? OperationKind.Update : OperationKind.Install, Package);

    [RelayCommand(CanExecute = nameof(CanUninstall))]
    async Task Uninstall()
    {
        if (await Ui.ConfirmAsync($"Uninstall {Name}?", "The app is removed from this PC. Some apps also delete their settings and data.", "Uninstall"))
            _s.Queue.Add(OperationKind.Uninstall, Package);
    }

    /// <summary>Closes the app's running programs, after asking, and repeats the task that they blocked.</summary>
    [RelayCommand]
    async Task CloseAndRetry()
    {
        if (Operation is not { IsInUse: true, IsActive: false } blocked) return;
        var running = await Task.Run(() => InUse.Find(Package.Id));
        if (running.Count > 0)
        {
            var names = InUse.Names(running);
            if (!await Ui.ConfirmAsync($"Close {names}?", $"Anything started from {names} also stops, such as a development server in a terminal. Unsaved work there may be lost.", CloseLabel)) return;
            _closeProblem = "";
            try { await InUse.CloseAsync(running, TimeSpan.FromSeconds(10)); }
            catch (PackageException e) { _closeProblem = e.Message; }
            OnPropertyChanged(nameof(Problem));
            OnPropertyChanged(nameof(QuietSubtitle));
            if (_closeProblem.Length > 0) return;
        }
        _s.Queue.Add(blocked.Kind, Package);
    }

    [RelayCommand] void Cancel() { if (Operation is { } o) _s.Queue.Cancel(o); }
    [RelayCommand] void Open() => App.Window.ShowDetails(this);

    public Artwork? Artwork => _s.Settings.WebArtwork ? _s.Artwork.Find(Package.Provider, Package.Id) : null;
    public void ArtworkChanged() => OnPropertyChanged(nameof(Artwork));

    /// <summary>Progress lives inside the operation, so every step has to be announced from here.</summary>
    public void OperationChanged(Operation op)
    {
        _closeProblem = "";
        if (Operation != op) { Operation = op; return; }
        OnPropertyChanged(nameof(IsWorking));
        OnPropertyChanged(nameof(ShowInstall));
        OnPropertyChanged(nameof(ShowUpdate));
        OnPropertyChanged(nameof(ShowInstalled));
        OnPropertyChanged(nameof(Problem));
        OnPropertyChanged(nameof(IsInUse));
        OnPropertyChanged(nameof(CloseLabel));
        OnPropertyChanged(nameof(CloseName));
        OnPropertyChanged(nameof(QuietSubtitle));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(Percent));
        OnPropertyChanged(nameof(IsIndeterminate));
        ActCommand.NotifyCanExecuteChanged();
        UninstallCommand.NotifyCanExecuteChanged();
    }
}

/// <summary>One line on the Activity page.</summary>
public partial class ActivityItem(Services s, Operation op, AppItem app) : ObservableObject
{
    public Operation Operation => op;
    public AppItem App => app;
    public override string ToString() => Title;
    public string Title => (op.Kind, op.State) switch
    {
        (OperationKind.Install, OperationState.Succeeded) => $"Installed {app.Name}",
        (OperationKind.Update, OperationState.Succeeded) => $"Updated {app.Name}",
        (OperationKind.Uninstall, OperationState.Succeeded) => $"Uninstalled {app.Name}",
        _ => $"{op.Kind} {app.Name}"
    };
    public string Text => op.State switch
    {
        OperationState.Failed => $"Failed. {op.Progress.Text}",
        OperationState.Succeeded => op.Progress.Text.StartsWith("Restart", StringComparison.Ordinal) ? op.Progress.Text : $"{op.Time:t}",
        _ => op.Progress.Text
    };
    public string Glyph => op.State switch { OperationState.Succeeded => "\uE73E", OperationState.Failed => "\uE783", OperationState.Cancelled => "\uE711", OperationState.Running => "\uE896", _ => "\uE823" };
    public Microsoft.UI.Xaml.Media.Brush GlyphBrush => (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources[op.State switch
    {
        OperationState.Succeeded => "SystemFillColorSuccessBrush", OperationState.Failed => "SystemFillColorCriticalBrush", OperationState.Running => "AccentFillColorDefaultBrush", _ => "TextFillColorSecondaryBrush"
    }];
    public bool IsRunning => op.State == OperationState.Running;
    public bool IsActive => op.IsActive;
    public bool IsIndeterminate => op.Progress.Percent is null;
    public double Percent => op.Progress.Percent ?? 0;
    public bool CanRetry => op.State is OperationState.Failed or OperationState.Cancelled;
    public string CancelName => $"Cancel {app.Name}";
    public string RetryName => $"Retry {app.Name}";
    public void Refresh() => OnPropertyChanged(string.Empty);
    [RelayCommand] void Cancel() => s.Queue.Cancel(op);
    [RelayCommand] void Retry() => s.Queue.Add(op.Kind, app.Package);
}
