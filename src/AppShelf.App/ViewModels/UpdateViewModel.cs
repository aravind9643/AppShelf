using System.Diagnostics;
using AppShelf.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AppShelf.ViewModels;

/// <summary>Looks for new versions, and installs one only when asked to.</summary>
public partial class UpdateViewModel(Services s) : ObservableObject
{
    readonly UpdateService _service = new();
    UpdateInfo? _update;

    public static Version Current { get; } = typeof(App).Assembly.GetName().Version!;
    public string VersionText { get; } = $"AppShelf {Current.ToString(3)}";

    /// <summary>Only the installed copy can be replaced by the installer. Any other copy is sent to the download page.</summary>
    static bool IsInstalled { get; } = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory).Equals(
        Path.TrimEndingDirectorySeparator(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\AppShelf")), StringComparison.OrdinalIgnoreCase);

    [ObservableProperty] public partial string Status { get; set; } = "Checks this project's GitHub page. Nothing about you or your PC is sent.";
    [ObservableProperty] public partial string AvailableText { get; set; } = "";
    [ObservableProperty] public partial bool NoticeOpen { get; set; }
    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial bool IsDownloading { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanCheck))] public partial bool HasUpdate { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanCheck)), NotifyCanExecuteChangedFor(nameof(CheckCommand), nameof(InstallCommand))] public partial bool IsBusy { get; set; }
    public bool CanCheck => !HasUpdate;
    public string InstallLabel { get; } = IsInstalled ? "Update" : "Download";
    bool Idle => !IsBusy;

    public bool Automatic
    {
        get => s.Settings.CheckForUpdates;
        set { if (value != s.Settings.CheckForUpdates) { s.Settings.CheckForUpdates = value; s.Save(); } }
    }

    /// <summary>The quiet check at startup: at most once a day, and silent when offline.</summary>
    public async Task StartAsync()
    {
        if (!Automatic || DateTime.UtcNow - s.Settings.LastUpdateCheck is { TotalHours: >= 0 and < 24 }) return;
        try { if (Directory.Exists(UpdateService.DownloadFolder)) Directory.Delete(UpdateService.DownloadFolder, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* still in use: next time */ }
        await FindAsync();
        NoticeOpen = HasUpdate;
    }

    [RelayCommand(CanExecute = nameof(Idle))]
    async Task Check()
    {
        Status = "Checking";
        if (await FindAsync() is { } problem) Status = problem;
        else if (!HasUpdate) Status = "You have the latest version.";
    }

    async Task<string?> FindAsync()
    {
        IsBusy = true;
        try
        {
            _update = await _service.CheckAsync(Current);
            HasUpdate = _update is not null;
            if (_update is not null) Status = AvailableText = $"Version {_update.Version} is available. You have {Current.ToString(3)}.";
            s.Settings.LastUpdateCheck = DateTime.UtcNow;
            s.Save();
            return null;
        }
        catch (InvalidDataException e) { return e.Message; }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return "Could not check for updates. Check your internet connection and try again.";
        }
        finally { IsBusy = false; }
    }

    [RelayCommand(CanExecute = nameof(Idle))]
    async Task Install()
    {
        if (_update is null) return;
        if (!IsInstalled) { Ui.OpenLink(_update.Page); return; }
        if (s.Queue.IsBusy) { Status = AvailableText = "Wait for the current task to finish, then update."; return; }

        IsBusy = IsDownloading = true;
        Progress = 0;
        Status = AvailableText = $"Downloading version {_update.Version}";
        try
        {
            var file = await _service.DownloadAsync(_update, UpdateService.DownloadFolder, new Progress<double>(p => Progress = p));
            if (s.Queue.IsBusy) { Status = AvailableText = "The update is ready. Wait for the current task to finish, then update."; return; }
            // The installer replaces this version and opens the new one.
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), $"/i \"{file}\" /passive"))?.Dispose();
            Microsoft.UI.Xaml.Application.Current.Exit();
        }
        catch (InvalidDataException e) { Status = AvailableText = e.Message; }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Status = AvailableText = $"The update did not download. {e.Message}";
        }
        finally { IsBusy = IsDownloading = false; }
    }

    public void OpenNotes() => Ui.OpenLink(_update?.Page ?? UpdateService.ReleasesPage);
}
