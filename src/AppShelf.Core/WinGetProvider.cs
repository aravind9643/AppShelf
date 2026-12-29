using System.Runtime.InteropServices;
using Microsoft.Management.Deployment;

namespace AppShelf.Core;

/// <summary>
/// Talks to winget through its COM API, so results do not depend on console text, language or window width.
/// Never read DefaultInstallVersion for a list: winget downloads a manifest for each one, about a second per app.
/// AvailableVersions has a similar cost, so only the installed list reads it.
/// </summary>
public sealed class WinGetProvider(Func<bool> includeStore, Func<bool> interactive) : IPackageProvider
{
    public string Id => "winget";
    public string DisplayName => "WinGet";

    PackageManager? _manager;
    PackageManager Manager => _manager ??= Com.Create<PackageManager>("C53A4F16-787E-42A4-B304-29EFFB4BF597");

    static class Com
    {
        const uint LocalServer = 4, AllowLowerTrust = 0x4000000;
        [DllImport("ole32")] static extern int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);

        public static T Create<T>(string clsid)
        {
            var iid = new Guid("00000000-0000-0000-C000-000000000046");
            int hr = CoCreateInstance(new Guid(clsid), 0, LocalServer, iid, out var p);
            // Needed when AppShelf itself runs as administrator.
            if (hr < 0) hr = CoCreateInstance(new Guid(clsid), 0, LocalServer | AllowLowerTrust, iid, out p);
            Marshal.ThrowExceptionForHR(hr);
            try { return WinRT.MarshalInspectable<T>.FromAbi(p); }
            finally { Marshal.Release(p); }
        }
    }

    string[] Sources => includeStore() ? ["winget", "msstore"] : ["winget"];

    public Task<bool> IsAvailableAsync(CancellationToken ct = default) => Task.Run(() =>
    {
        try { _ = Manager.GetPackageCatalogs().Count; return true; }
        catch (Exception e) when (e is COMException or InvalidCastException or TypeLoadException) { _manager = null; return false; }
    }, ct);

    /// <summary>Runs one query off the UI thread. If winget restarted since the last call, reconnects once.</summary>
    async Task<T> Call<T>(Func<Task<T>> work, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { return await Task.Run(work, ct); }
            catch (COMException e) when (attempt == 0 && (uint)e.HResult is 0x800706BA or 0x800706BE or 0x80010108) { _manager = null; }
            catch (COMException e) when ((uint)e.HResult is 0x80040154) { throw new PackageException("WinGet is not installed. Get App Installer from the Microsoft Store, then try again.", e); }
            catch (COMException e) { throw new PackageException($"WinGet reported an error (0x{e.HResult:X8}).", e); }
        }
    }

    async Task<PackageCatalog> ConnectAsync(CompositeSearchBehavior behavior, IEnumerable<string> sources, CancellationToken ct)
    {
        var options = Com.Create<CreateCompositePackageCatalogOptions>("526534B8-7E46-47C8-8416-B1685C327D37");
        foreach (var name in sources)
        {
            if (Manager.GetPackageCatalogByName(name) is not { } source) continue; // the user removed it from winget
            source.AcceptSourceAgreements = true;
            options.Catalogs.Add(source);
        }
        options.CompositeSearchBehavior = behavior;
        var result = await Manager.CreateCompositePackageCatalog(options).ConnectAsync().AsTask(ct);
        return result.Status == ConnectResultStatus.Ok ? result.PackageCatalog
            : throw new PackageException("Could not reach the WinGet catalogue. Check your internet connection and try again.");
    }

    static FindPackagesOptions Query(PackageMatchField field, PackageFieldMatchOption match, string? value, uint limit = 0)
    {
        var options = Com.Create<FindPackagesOptions>("572DED96-9C60-4526-8F92-EE7D91D38C1A");
        if (value is not null)
        {
            var filter = Com.Create<PackageMatchFilter>("D02C9DAF-99DC-429C-B503-4E504E4AB000");
            filter.Field = field;
            filter.Option = match;
            filter.Value = value;
            options.Selectors.Add(filter);
        }
        if (limit > 0) options.ResultLimit = limit;
        return options;
    }

    static async Task<List<CatalogPackage>> FindAsync(PackageCatalog catalog, FindPackagesOptions options, CancellationToken ct)
    {
        var result = await catalog.FindPackagesAsync(options).AsTask(ct);
        if (result.Status != FindPackagesResultStatus.Ok) throw new PackageException("WinGet could not complete the search. Try again.");
        // By index: enumerating these remote collections is not supported everywhere.
        var list = new List<CatalogPackage>();
        for (int i = 0; i < result.Matches.Count; i++) list.Add(result.Matches[i].CatalogPackage);
        return list;
    }

    AppPackage ToInstalled(CatalogPackage p)
    {
        var newest = p.AvailableVersions.Count > 0 ? p.AvailableVersions[0] : null;
        var source = newest is null ? "" : newest.PackageCatalogId == "StoreEdgeFD" ? "msstore" : "winget";
        return new(Id, source, p.Id, p.Name, "", p.InstalledVersion?.Version, newest?.Version, p.IsUpdateAvailable);
    }

    /// <summary>
    /// Reads only names and ids. Anything about versions makes winget download a file for each result, which can add up
    /// to half a minute. Each source is asked by itself, because that is the other way to know where a result is from.
    /// </summary>
    public async Task<IReadOnlyList<AppPackage>> SearchAsync(string query, CancellationToken ct = default)
    {
        var parts = await Task.WhenAll(Sources.Select(source => Call(async () =>
        {
            var catalog = await ConnectAsync(CompositeSearchBehavior.RemotePackagesFromRemoteCatalogs, [source], ct);
            var found = await FindAsync(catalog, Query(PackageMatchField.CatalogDefault, PackageFieldMatchOption.ContainsCaseInsensitive, query, 60), ct);
            return found.Select(p => new AppPackage(Id, source, p.Id, p.Name)).ToList();
        }, ct)));
        return parts.SelectMany(p => p).ToList();
    }

    /// <summary>Every app in the WinGet catalogue, names and ids only. The Microsoft Store has no such list.</summary>
    public Task<List<AppPackage>> CatalogueAsync(CancellationToken ct = default) => Call(async () =>
    {
        var catalog = await ConnectAsync(CompositeSearchBehavior.RemotePackagesFromRemoteCatalogs, ["winget"], ct);
        var result = await catalog.FindPackagesAsync(Query(default, default, null)).AsTask(ct);
        if (result.Status != FindPackagesResultStatus.Ok) throw new PackageException("WinGet could not list its catalogue. Try again.");
        // Reading each app is a call to another process, so a few read at once.
        var matches = result.Matches;
        var all = new AppPackage[matches.Count];
        Parallel.For(0, all.Length, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, i =>
        {
            var p = matches[i].CatalogPackage;
            all[i] = new(Id, "winget", p.Id, p.Name);
        });
        return all.ToList();
    }, ct);

    /// <summary>Which of these ids are in the catalogue, found with one query.</summary>
    internal Task<HashSet<string>> ExistingAsync(IEnumerable<string> ids, CancellationToken ct = default) => Call(async () =>
    {
        var catalog = await ConnectAsync(CompositeSearchBehavior.RemotePackagesFromRemoteCatalogs, Sources, ct);
        var query = Query(default, default, null);
        foreach (var id in ids) query.Selectors.Add(Query(PackageMatchField.Id, PackageFieldMatchOption.EqualsCaseInsensitive, id).Selectors[0]);
        return (await FindAsync(catalog, query, ct)).Select(p => p.Id).ToHashSet();
    }, ct);

    /// <summary>
    /// Store-style packages removed here, with their Windows family names. WinGet's background service can go on
    /// listing them after they are gone, so for these Windows itself is asked.
    /// </summary>
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, string[]> _removed = new(StringComparer.OrdinalIgnoreCase);

    bool IsGone(string id)
    {
        if (!_removed.TryGetValue(id, out var families)) return false;
        var windows = new Windows.Management.Deployment.PackageManager();
        if (!families.Any(f => windows.FindPackagesForUser("", f).Any())) return true;
        _removed.TryRemove(id, out _); // installed again
        return false;
    }

    public Task<IReadOnlyList<AppPackage>> ListInstalledAsync(CancellationToken ct = default) => Call<IReadOnlyList<AppPackage>>(async () =>
    {
        var catalog = await ConnectAsync(CompositeSearchBehavior.LocalCatalogs, Sources, ct);
        var list = new List<AppPackage>();
        foreach (var p in await FindAsync(catalog, Query(default, default, null), ct))
        {
            ct.ThrowIfCancellationRequested();
            if (!IsGone(p.Id)) list.Add(ToInstalled(p));
        }
        return list;
    }, ct);

    async Task<CatalogPackage> GetAsync(AppPackage package, bool installed, CancellationToken ct)
    {
        var sources = package.Source.Length > 0 ? [package.Source] : Sources;
        var catalog = await ConnectAsync(installed ? CompositeSearchBehavior.LocalCatalogs : CompositeSearchBehavior.RemotePackagesFromRemoteCatalogs, sources, ct);
        // The Store finds nothing unless the match is exact.
        var match = package.Source == "msstore" ? PackageFieldMatchOption.Equals : PackageFieldMatchOption.EqualsCaseInsensitive;
        var found = await FindAsync(catalog, Query(PackageMatchField.Id, match, package.Id), ct);
        return found.FirstOrDefault(p => p.Id.Equals(package.Id, StringComparison.OrdinalIgnoreCase))
            ?? throw new PackageException(installed ? $"{package.Name} is no longer installed." : $"{package.Name} is no longer in the catalogue.");
    }

    public Task<AppDetails> GetDetailsAsync(AppPackage package, CancellationToken ct = default) => Call(async () =>
    {
        if (package.Source.Length == 0) // on this PC, but in no catalogue
            return new AppDetails("This app was not installed from a catalogue, so there are no details to show. You can still uninstall it here.", "", package.InstalledVersion ?? "", "", "", "", "", []);
        var p = await GetAsync(package, false, ct);
        var version = p.DefaultInstallVersion ?? (p.AvailableVersions.Count > 0 ? p.GetPackageVersionInfo(p.AvailableVersions[0]) : null)
            ?? throw new PackageException($"{package.Name} has no version that runs on this PC.");
        var m = version.GetCatalogPackageMetadata();
        var tags = new List<string>();
        for (int i = 0; i < m.Tags.Count; i++) tags.Add(m.Tags[i]);
        string? icon = null;
        for (int i = 0; i < m.Icons.Count; i++) icon ??= m.Icons[i].Url;
        return new AppDetails(First(m.Description, m.ShortDescription), First(m.Publisher, m.Author), version.Version, m.License ?? "",
            First(m.PackageUrl, m.PublisherUrl), m.ReleaseNotes ?? "", m.ReleaseNotesUrl ?? "", tags, icon);
    }, ct);

    static string First(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";

    public Task<string> RunAsync(OperationKind kind, AppPackage package, IProgress<OperationProgress> progress, CancellationToken ct = default) => Call(async () =>
    {
        progress.Report(new("Preparing"));
        if (kind != OperationKind.Install) InUse.Check(package.Id);
        var target = await GetAsync(package, kind != OperationKind.Install, ct);
        if (kind == OperationKind.Uninstall)
        {
            var options = Com.Create<UninstallOptions>("E1D9A11E-9F85-4D87-9C17-2B93143ADB8D");
            options.PackageUninstallMode = interactive() ? PackageUninstallMode.Interactive : PackageUninstallMode.Silent;
            progress.Report(new("Uninstalling"));
            var families = new List<string>();
            if (target.InstalledVersion?.PackageFamilyNames is { } names) for (int i = 0; i < names.Count; i++) families.Add(names[i]);
            var r = await Manager.UninstallPackageAsync(target, options).AsTask(ct);
            if (r.Status != UninstallResultStatus.Ok) throw Failure(r.Status.ToString(), r.ExtendedErrorCode, r.UninstallerErrorCode);
            if (families.Count > 0) _removed[target.Id] = [.. families];
            return r.RebootRequired ? "Restart Windows to finish." : "";
        }

        var install = Com.Create<InstallOptions>("1095F097-EB96-453B-B4E6-1613637F3B14");
        install.AcceptPackageAgreements = true; // the app says so beside its install buttons
        install.PackageInstallMode = interactive() ? PackageInstallMode.Interactive : PackageInstallMode.Silent;
        var report = new Relay<InstallProgress>(p => progress.Report(Describe(p)));
        var result = kind == OperationKind.Install
            ? await Manager.InstallPackageAsync(target, install).AsTask(ct, report)
            : await Manager.UpgradePackageAsync(target, install).AsTask(ct, report);
        if (result.Status != InstallResultStatus.Ok) throw Failure(result.Status.ToString(), result.ExtendedErrorCode, result.InstallerErrorCode);
        return result.RebootRequired ? "Restart Windows to finish." : "";
    }, ct);

    sealed class Relay<T>(Action<T> action) : IProgress<T> { public void Report(T value) => action(value); }

    static OperationProgress Describe(InstallProgress p) => p.State switch
    {
        PackageInstallProgressState.Downloading => new(p.BytesRequired > 0
            ? $"Downloading {p.BytesDownloaded / 1048576.0:0.0} of {p.BytesRequired / 1048576.0:0.0} MB" : "Downloading",
            p.BytesRequired > 0 ? 100.0 * p.BytesDownloaded / p.BytesRequired : null),
        PackageInstallProgressState.Installing or PackageInstallProgressState.PostInstall => new("Installing"),
        _ => new("Preparing")
    };

    internal static PackageException Failure(string status, Exception? error, uint installerCode)
    {
        uint hr = (uint)(error?.HResult ?? 0);
        string why = (hr, installerCode, status) switch
        {
            (_, 1602, _) or (0x800704C7, _, _) => "It was cancelled in the installer or the Windows permission prompt.",
            (_, 1618, _) => "Another installation is already running. Wait for it to finish, then retry.",
            (_, 3010, _) => "Restart Windows to finish.",
            (0x8A150052, _, _) => "WinGet could not replace the app's files. Close the app and anything that uses it, then retry.",
            (0x8A150011, _, _) => "The download did not match its published hash, so WinGet refused to run it.",
            (_, _, "BlockedByPolicy") => "Your organisation's policy blocks it.",
            (_, _, "NoApplicableInstallers") => "There is no installer for this PC.",
            (_, _, "NoApplicableUpgrade") => "No update applies to this PC. The app may update itself.",
            (_, _, "DownloadError") => "The download failed. Check your internet connection, then retry.",
            _ => "The installer reported a problem."
        };
        var codes = new List<string>();
        if (installerCode != 0) codes.Add($"installer code {installerCode}");
        if (hr != 0) codes.Add($"0x{hr:X8}");
        return new(codes.Count > 0 ? $"{why} ({string.Join(", ", codes)})" : why, error);
    }
}
