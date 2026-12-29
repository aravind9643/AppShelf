using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace AppShelf.Core;

public sealed class BunProvider(HttpClient http) : NpmRegistryProvider(http, "bun.exe", "bun.cmd")
{
    static string Root => Environment.GetEnvironmentVariable("BUN_INSTALL") is { Length: > 0 } r ? r : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".bun");
    protected override string? Exe => base.Exe ?? Cli.FirstIn(Path.Combine(Root, "bin"), "bun.exe");
    public override string Id => "bun";
    public override string DisplayName => "Bun";
    protected override string[] Arguments(OperationKind kind, string name) => kind == OperationKind.Uninstall ? ["remove", "--global", name] : ["add", "--global", $"{name}@latest"];

    public override async Task<IReadOnlyList<AppPackage>> ListInstalledAsync(CancellationToken ct = default) =>
        await WithLatestAsync(await Task.Run(() => Read(Path.Combine(Root, "install", "global")), ct), async (id, c) =>
        {
            using var doc = await GetJson($"https://registry.npmjs.org/{Cli.Checked(id).Replace("/", "%2F")}/latest", c);
            return doc is null ? null : Text(doc.RootElement, "version");
        }, ct);

    /// <summary>Bun's own listing is a drawing of a tree, so this reads the files behind it.</summary>
    internal static List<AppPackage> Read(string folder)
    {
        var list = new List<AppPackage>();
        var file = Path.Combine(folder, "package.json");
        if (!File.Exists(file)) return list;
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        if (!doc.RootElement.TryGetProperty("dependencies", out var all)) return list;
        foreach (var d in all.EnumerateObject())
        {
            var manifest = Path.Combine(folder, "node_modules", d.Name.Replace('/', '\\'), "package.json");
            if (!File.Exists(manifest)) continue;
            using var m = JsonDocument.Parse(File.ReadAllText(manifest));
            list.Add(new("bun", "bun", d.Name, d.Name, Text(m.RootElement, "description"), Text(m.RootElement, "version"), Text(m.RootElement, "version")));
        }
        return list;
    }
}

/// <summary>Command-line tools installed with "uv tool".</summary>
public sealed partial class UvProvider(HttpClient http) : PyPiProvider(http, "uv.exe")
{
    protected override string? Exe => base.Exe ?? Cli.FirstIn(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"), "uv.exe");
    public override string Id => "uv";
    public override string DisplayName => "uv";
    // "uv tool upgrade" stays within the version a tool was first installed with, and then changes nothing.
    protected override string[] Arguments(OperationKind kind, string name) => kind switch
    {
        OperationKind.Install => ["tool", "install", name], OperationKind.Update => ["tool", "install", $"{name}@latest"], _ => ["tool", "uninstall", name]
    };

    [GeneratedRegex(@"^(?<name>[A-Za-z0-9][\w.-]*) v(?<version>\S+)(?: \[latest: (?<latest>[^\]]+)\])?")] private static partial Regex Line();

    public override async Task<IReadOnlyList<AppPackage>> ListInstalledAsync(CancellationToken ct = default)
    {
        var list = Run(Quick, ct, "tool", "list");
        var outdated = Run(Quick, ct, "tool", "list", "--outdated"); // older versions of uv do not know this one, and then no updates show
        return Parse((await list).Output, (await outdated).Output);
    }

    internal static List<AppPackage> Parse(string list, string outdated)
    {
        var latest = outdated.Split('\n').Select(l => Line().Match(l)).Where(m => m.Groups["latest"].Success).ToDictionary(m => m.Groups["name"].Value, m => m.Groups["latest"].Value);
        return list.Split('\n').Select(l => Line().Match(l)).Where(m => m.Success).Select(m =>
        {
            string name = m.Groups["name"].Value, current = m.Groups["version"].Value;
            bool update = latest.TryGetValue(name, out var v);
            return new AppPackage("uv", "uv", name, name, "", current, update ? v : current, update);
        }).ToList();
    }
}

public sealed partial class CargoProvider(HttpClient http) : CliProvider(http, "cargo.exe")
{
    static string Home => Environment.GetEnvironmentVariable("CARGO_HOME") is { Length: > 0 } h ? h : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cargo");
    protected override string? Exe => base.Exe ?? Cli.FirstIn(Path.Combine(Home, "bin"), "cargo.exe");
    protected override TimeSpan Long => TimeSpan.FromHours(1); // it compiles every package
    public override string Id => "cargo";
    public override string DisplayName => "Cargo";
    protected override string[] Arguments(OperationKind kind, string name) => kind == OperationKind.Uninstall ? ["uninstall", name] : ["install", "--locked", name];

    // Packages installed from git or a folder show that place in brackets. crates.io cannot update them.
    [GeneratedRegex(@"^(?<name>[A-Za-z0-9][\w-]*) v(?<version>[^\s:]+)(?<other> \(.+\))?:", RegexOptions.Multiline)] private static partial Regex Line();

    internal static List<(AppPackage Package, bool FromRegistry)> Parse(string list) => Line().Matches(list).Select(m =>
        (new AppPackage("cargo", "cargo", m.Groups["name"].Value, m.Groups["name"].Value, "", m.Groups["version"].Value, m.Groups["version"].Value), !m.Groups["other"].Success)).ToList();

    public override async Task<IReadOnlyList<AppPackage>> ListInstalledAsync(CancellationToken ct = default)
    {
        var all = Parse((await Run(Quick, ct, "install", "--list")).Output);
        var checkedNow = await WithLatestAsync(all.Where(p => p.FromRegistry).Select(p => p.Package), LatestAsync, ct);
        return [.. checkedNow, .. all.Where(p => !p.FromRegistry).Select(p => p.Package)];
    }

    /// <summary>The index is made for tools to read; the crates.io website asks for no more than one request a second.</summary>
    async Task<string?> LatestAsync(string id, CancellationToken ct)
    {
        var n = Cli.Checked(id).ToLowerInvariant();
        var folder = n.Length switch { 1 => "1", 2 => "2", 3 => $"3/{n[0]}", _ => $"{n[..2]}/{n[2..4]}" };
        return await GetText($"https://index.crates.io/{folder}/{n}", ct) is { } lines ? NewestInIndex(lines) : null;
    }

    internal static string? NewestInIndex(string lines)
    {
        string? newest = null;
        foreach (var line in lines.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            using var doc = JsonDocument.Parse(line);
            var v = Text(doc.RootElement, "vers");
            if (doc.RootElement.GetProperty("yanked").GetBoolean() || v.Split('+')[0].Contains('-')) continue;
            if (newest is null || Versions.IsNewer(v, newest)) newest = v;
        }
        return newest;
    }

    public override async Task<IReadOnlyList<AppPackage>> SearchAsync(string query, CancellationToken ct = default)
    {
        using var doc = await GetJson($"https://crates.io/api/v1/crates?per_page=20&q={Uri.EscapeDataString(query)}", ct);
        return doc is null ? [] : doc.RootElement.GetProperty("crates").EnumerateArray()
            .Select(c => new AppPackage("cargo", "cargo", Text(c, "id"), Text(c, "name"), Text(c, "description").ReplaceLineEndings(" ").Trim(), null, Text(c, "default_version") is { Length: > 0 } v ? v : Text(c, "max_version"))).ToList();
    }

    public override async Task<AppDetails> GetDetailsAsync(AppPackage package, CancellationToken ct = default)
    {
        using var doc = await GetJson($"https://crates.io/api/v1/crates/{Cli.Checked(package.Id)}", ct) ?? throw new PackageException($"{package.Name} is not on crates.io.");
        var c = doc.RootElement.GetProperty("crate");
        var version = Text(c, "max_stable_version") is { Length: > 0 } s ? s : Text(c, "max_version");
        var v = doc.RootElement.GetProperty("versions").EnumerateArray().FirstOrDefault(x => Text(x, "num") == version);
        var tags = c.TryGetProperty("keywords", out var k) && k.ValueKind == JsonValueKind.Array ? k.EnumerateArray().Select(t => t.GetString() ?? "").ToList() : [];
        var note = "\n\nCargo builds this on your PC, which can take several minutes and needs the C++ build tools. Libraries cannot be installed this way.";
        return new(Text(c, "description").Trim() + note, "", version, Text(v, "license"), Text(c, "homepage") is { Length: > 0 } h ? h : Text(c, "repository"), "", "", tags);
    }
}

/// <summary>Global .NET tools.</summary>
public sealed partial class DotNetToolProvider(HttpClient http) : CliProvider(http)
{
    /// <summary>The dotnet on PATH often has only the runtime, which cannot manage tools. Take the first with an SDK.</summary>
    protected override string? Exe => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet"))
        .Where(d => Directory.Exists(Path.Combine(d, "sdk"))).Select(d => Cli.FirstIn(d, "dotnet.exe")).FirstOrDefault(f => f is not null);
    public override string Id => "dotnet";
    public override string DisplayName => ".NET Tool";
    protected override string[] Arguments(OperationKind kind, string name) => ["tool", kind switch { OperationKind.Install => "install", OperationKind.Update => "update", _ => "uninstall" }, "--global", name];

    internal static List<AppPackage> Parse(string output) => output.Split('\n').SkipWhile(l => !l.StartsWith("---", StringComparison.Ordinal)).Skip(1)
        .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Where(c => c.Length >= 2)
        .Select(c => new AppPackage("dotnet", "dotnet", c[0], c[0], "", c[1], c[1])).ToList();

    public override async Task<IReadOnlyList<AppPackage>> ListInstalledAsync(CancellationToken ct = default) =>
        await WithLatestAsync(Parse((await Run(Quick, ct, "tool", "list", "--global")).Output), async (id, c) => (await FindAsync($"packageid:{id}", 1, c)).FirstOrDefault().Package?.AvailableVersion, ct);

    async Task<List<(AppPackage Package, JsonElement Data)>> FindAsync(string query, int take, CancellationToken ct)
    {
        using var doc = await GetJson($"https://azuresearch-usnc.nuget.org/query?packageType=dotnettool&semVerLevel=2.0.0&take={take}&q={Uri.EscapeDataString(query)}", ct);
        return doc is null ? [] : doc.RootElement.GetProperty("data").EnumerateArray().Select(p => p.Clone())
            .Select(p => (new AppPackage("dotnet", "dotnet", Text(p, "id").ToLowerInvariant(), Text(p, "id"), Text(p, "description").ReplaceLineEndings(" ").Trim(), null, Text(p, "version")), p)).ToList();
    }

    public override async Task<IReadOnlyList<AppPackage>> SearchAsync(string query, CancellationToken ct = default) => (await FindAsync(query, 20, ct)).Select(p => p.Package).ToList();

    public override async Task<AppDetails> GetDetailsAsync(AppPackage package, CancellationToken ct = default)
    {
        var found = await FindAsync($"packageid:{Cli.Checked(package.Id)}", 1, ct);
        if (found.Count == 0) throw new PackageException($"{package.Name} is not on nuget.org.");
        var d = found[0].Data;
        static string[] Strings(JsonElement e, string name) => e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().Select(t => t.GetString() ?? "").ToArray() : [];
        return new(Text(d, "description"), string.Join(", ", Strings(d, "authors")), Text(d, "version"), Text(d, "licenseUrl") is { Length: > 0 } ? "See website" : "",
            Text(d, "projectUrl") is { Length: > 0 } u ? u : $"https://www.nuget.org/packages/{package.Id}", "", "", Strings(d, "tags"));
    }
}

/// <summary>The older NuGet service that Chocolatey and the PowerShell Gallery still run on.</summary>
public abstract class FeedProvider(HttpClient http, string feed, params string[] executables) : CliProvider(http, executables)
{
    static readonly XNamespace Atom = "http://www.w3.org/2005/Atom", M = "http://schemas.microsoft.com/ado/2007/08/dataservices/metadata", D = "http://schemas.microsoft.com/ado/2007/08/dataservices";
    internal sealed record Entry(string Id, string Version, string Title, string Summary, string Description, string Author, string Tags, string License, string Website, string Notes, string Icon);

    internal static List<Entry> Parse(string xml) => XDocument.Parse(xml).Descendants(Atom + "entry").Select(e =>
    {
        var p = e.Element(M + "properties") ?? e.Element(Atom + "content")?.Element(M + "properties");
        string Get(string name) => ((string?)p?.Element(D + name) ?? "").Trim();
        // Chocolatey puts the id only in the title.
        return new Entry(Get("Id") is { Length: > 0 } id ? id : (string?)e.Element(Atom + "title") ?? "", Get("Version"), Get("Title"), (string?)e.Element(Atom + "summary") ?? "", Get("Description"),
            (string?)e.Element(Atom + "author")?.Element(Atom + "name") ?? "", Get("Tags"), Get("LicenseUrl"), Get("ProjectUrl"), Get("ReleaseNotes"), Get("IconUrl"));
    }).ToList();

    async Task<List<Entry>> QueryAsync(string query, CancellationToken ct)
    {
        try { return await GetText(feed + query, ct) is { } xml ? Parse(xml) : []; }
        catch (XmlException e) { throw new PackageException($"{DisplayName} sent an answer that could not be read. Try again later.", e); }
    }

    /// <summary>The PowerShell Gallery wants this form. Chocolatey answers it with an empty list.</summary>
    protected virtual string LatestQuery(string id) => $"FindPackagesById()?id='{id}'&$filter=IsLatestVersion&$top=1";
    Task<List<Entry>> LatestEntryAsync(string id, CancellationToken ct) => QueryAsync(LatestQuery(Checked(id)), ct);
    protected async Task<string?> LatestAsync(string id, CancellationToken ct) => (await LatestEntryAsync(id, ct)).FirstOrDefault()?.Version;
    internal virtual bool Include(Entry e) => true;

    public override async Task<IReadOnlyList<AppPackage>> SearchAsync(string query, CancellationToken ct = default) =>
        (await QueryAsync($"Search()?searchTerm='{Uri.EscapeDataString(query.Replace("'", "''"))}'&targetFramework=''&includePrerelease=false&$filter=IsLatestVersion&$top=20", ct)).Where(Include)
        .Select(e => new AppPackage(Id, Id, e.Id, e.Title.Length > 0 ? e.Title : e.Id, OneLine(e.Summary.Length > 0 ? e.Summary : e.Description), null, e.Version)).ToList();

    static string OneLine(string s) => s.ReplaceLineEndings(" ") is { Length: > 200 } t ? t[..200] : s.ReplaceLineEndings(" ");

    public override async Task<AppDetails> GetDetailsAsync(AppPackage package, CancellationToken ct = default)
    {
        var e = (await LatestEntryAsync(package.Id, ct)).FirstOrDefault() ?? throw new PackageException($"{package.Name} is not in the {DisplayName} catalogue.");
        return new(e.Description, e.Author, e.Version, e.License.Length > 0 ? "See website" : "", e.Website, e.Notes, "",
            e.Tags.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(t => !t.StartsWith("PS", StringComparison.Ordinal)).ToArray(), e.Icon.StartsWith("https://", StringComparison.Ordinal) ? e.Icon : null);
    }
}

public sealed class ChocolateyProvider(HttpClient http) : FeedProvider(http, "https://community.chocolatey.org/api/v2/", "choco.exe")
{
    protected override string? Exe => Cli.FirstIn(Path.Combine(Environment.GetEnvironmentVariable("ChocolateyInstall") ?? @"C:\ProgramData\chocolatey", "bin"), "choco.exe") ?? base.Exe;
    public override string Id => "choco";
    public override string DisplayName => "Chocolatey";
    protected override string LatestQuery(string id) => $"Packages()?$filter=(tolower(Id)%20eq%20'{id.ToLowerInvariant()}')%20and%20IsLatestVersion";
    protected override string[] Arguments(OperationKind kind, string name) => [kind switch { OperationKind.Install => "install", OperationKind.Update => "upgrade", _ => "uninstall" }, name, "-y", "--no-progress", "--limit-output"];

    public override async Task<IReadOnlyList<AppPackage>> ListInstalledAsync(CancellationToken ct = default)
    {
        bool old = (await Run(Quick, ct, "--version")).Output.TrimStart().StartsWith("1.", StringComparison.Ordinal); // version 1 lists the whole catalogue unless told not to
        var list = Run(Quick, ct, old ? ["list", "--local-only", "--limit-output"] : ["list", "--limit-output"]);
        var outdated = Run(TimeSpan.FromMinutes(3), ct, "outdated", "--limit-output", "--ignore-unfound");
        return Parse((await list).Output, (await outdated).Output);
    }

    internal static List<AppPackage> Parse(string list, string outdated)
    {
        static IEnumerable<string[]> Rows(string s, int columns) => s.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => l.Split('|')).Where(c => c.Length >= columns);
        var latest = Rows(outdated, 4).Where(c => c[1] != c[2] && c[3] != "true").ToDictionary(c => c[0], c => c[2], StringComparer.OrdinalIgnoreCase); // pinned ones stay as they are
        return Rows(list, 2).Select(c =>
        {
            bool update = latest.TryGetValue(c[0], out var v);
            return new AppPackage("choco", "choco", c[0], c[0], "", c[1], update ? v : c[1], update);
        }).ToList();
    }

    public override async Task<string> RunAsync(OperationKind kind, AppPackage package, IProgress<OperationProgress> progress, CancellationToken ct = default)
    {
        var args = Arguments(kind, Checked(package.Id));
        int code;
        if (new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
        {
            progress.Report(new("Working"));
            var r = await Run(Long, ct, args);
            code = r.ExitCode;
            if (code is not (0 or 1641 or 3010)) throw Failure(r);
        }
        else
        {
            progress.Report(new("Waiting for permission. Once it starts, it cannot be cancelled"));
            code = await Cli.RunElevatedAsync(Exe ?? throw new PackageException("Chocolatey is not installed."), args);
            if (code is not (0 or 1641 or 3010)) throw new PackageException($"Chocolatey failed with code {code}. Its log is in ProgramData\\chocolatey\\logs.");
        }
        return code == 0 ? "" : "Restart Windows to finish.";
    }
}

/// <summary>Modules from the PowerShell Gallery. Windows PowerShell and PowerShell 7 keep separate sets.</summary>
public abstract partial class GalleryProvider(HttpClient http, string edition, params string[] executables) : FeedProvider(http, "https://www.powershellgallery.com/api/v2/", executables)
{
    protected abstract string Script(OperationKind kind, string name);
    protected override string[] Arguments(OperationKind kind, string name) => Wrap(Script(kind, name));
    internal override bool Include(Entry e) => e.Tags.Contains("PSModule", StringComparison.Ordinal);

    // The explicit exit 0 matters: an empty list alone would make PowerShell exit with 1.
    static string[] Wrap(string script) => ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command",
        "$ProgressPreference='SilentlyContinue';$ErrorActionPreference='Stop';[Console]::OutputEncoding=[Text.Encoding]::UTF8;[Net.ServicePointManager]::SecurityProtocol='Tls12';" +
        "try{" + script + ";exit 0}catch{[Console]::Error.WriteLine('Error: '+$_.Exception.Message);exit 1}"];

    [GeneratedRegex("""<S N="(?<name>Version|Repository|Description)">(?<value>[^<]*)</S>""")] private static partial Regex Info();

    public override async Task<IReadOnlyList<AppPackage>> ListInstalledAsync(CancellationToken ct = default)
    {
        string[] roots = [Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)];
        var all = await Task.Run(() => Read(roots.Where(r => r.Length > 0).Select(r => Path.Combine(r, edition, "Modules")), Id), ct);
        var latest = await WithLatestAsync(all.Where(p => p.FromGallery).Select(p => p.Package), LatestAsync, ct);
        return [.. latest, .. all.Where(p => !p.FromGallery).Select(p => p.Package)];
    }

    /// <summary>
    /// Reads the note that PowerShell leaves beside every module it installs. Asking PowerShell itself can take minutes.
    /// Several versions can be installed side by side; only the newest matters here.
    /// </summary>
    internal static List<(AppPackage Package, bool FromGallery)> Read(IEnumerable<string> folders, string provider)
    {
        var found = new Dictionary<string, (AppPackage Package, bool FromGallery)>(StringComparer.OrdinalIgnoreCase);
        var hidden = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true };
        foreach (var module in folders.Where(Directory.Exists).SelectMany(f => Directory.EnumerateDirectories(f)))
            foreach (var version in Directory.EnumerateDirectories(module))
                foreach (var file in Directory.EnumerateFiles(version, "PSGetModuleInfo.xml", hidden))
                {
                    string text;
                    try { text = File.ReadAllText(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                    var info = Info().Matches(text).GroupBy(m => m.Groups["name"].Value).ToDictionary(g => g.Key, g => g.First().Groups["value"].Value);
                    var name = Path.GetFileName(module);
                    var number = info.GetValueOrDefault("Version") is { Length: > 0 } v ? v : Path.GetFileName(version);
                    if (found.TryGetValue(name, out var other) && !Versions.IsNewer(number, other.Package.InstalledVersion)) continue;
                    var about = System.Net.WebUtility.HtmlDecode(info.GetValueOrDefault("Description") ?? "").Replace("_x000D__x000A_", " ").Replace("_x000A_", " ");
                    found[name] = (new(provider, provider, name, name, about.Length > 200 ? about[..200] : about, number, number), info.GetValueOrDefault("Repository") == "PSGallery");
                }
        return [.. found.Values];
    }
}

public sealed class WindowsPowerShellProvider(HttpClient http) : GalleryProvider(http, "WindowsPowerShell")
{
    protected override string? Exe => Cli.FirstIn(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0"), "powershell.exe");
    public override string Id => "powershell";
    public override string DisplayName => "Windows PowerShell";
    protected override string Script(OperationKind kind, string name) => kind switch
    {
        OperationKind.Install => $"$null=Install-PackageProvider NuGet -MinimumVersion 2.8.5.201 -Scope CurrentUser -Force;Install-Module -Name '{name}' -Scope CurrentUser -Repository PSGallery -Force",
        OperationKind.Update => $"Update-Module -Name '{name}' -Force",
        _ => $"Uninstall-Module -Name '{name}' -AllVersions -Force"
    };
}

public sealed class PowerShell7Provider(HttpClient http) : GalleryProvider(http, "PowerShell", "pwsh.exe")
{
    public override string Id => "pwsh";
    public override string DisplayName => "PowerShell 7";
    protected override string Script(OperationKind kind, string name) => kind switch
    {
        OperationKind.Install => $"Install-PSResource -Name '{name}' -Scope CurrentUser -Repository PSGallery -TrustRepository -AcceptLicense",
        OperationKind.Update => $"Update-PSResource -Name '{name}' -TrustRepository -AcceptLicense",
        _ => $"Uninstall-PSResource -Name '{name}' -Version '*'"
    };
}

/// <summary>Reads Scoop's folders directly. They are its documented layout, and its console output is only meant for people.</summary>
public sealed partial class ScoopProvider(HttpClient http, string? root = null) : CliProvider(http, "scoop.cmd")
{
    readonly string _root = root ?? FindRoot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetEnvironmentVariable("SCOOP"));
    DateTime _refreshed;
    protected override string? Exe => Cli.FirstIn(Path.Combine(_root, "shims"), "scoop.cmd") ?? base.Exe;
    public override string Id => "scoop";
    public override string DisplayName => "Scoop";

    [GeneratedRegex(@"^([a-z0-9][a-z0-9._-]*/)?[a-z0-9][a-z0-9._+-]*$", RegexOptions.IgnoreCase)] private static partial Regex SafeName();
    protected override string Checked(string id) => SafeName().IsMatch(id) ? id : throw new PackageException($"\"{id}\" is not a valid Scoop app name.");
    static string NameOf(string id) => id[(id.IndexOf('/') + 1)..];
    protected override string[] Arguments(OperationKind kind, string id) => kind switch { OperationKind.Install => ["install", id], OperationKind.Update => ["update", NameOf(id)], _ => ["uninstall", NameOf(id)] };

    /// <summary>Same order as Scoop: its environment variable, then its settings file, then the usual folder.</summary>
    internal static string FindRoot(string profile, string? variable)
    {
        if (!string.IsNullOrEmpty(variable)) return variable;
        using var config = ReadJson(Path.Combine(profile, ".config", "scoop", "config.json"));
        return config is not null && Text(config.RootElement, "root_path") is { Length: > 0 } custom ? custom : Path.Combine(profile, "scoop");
    }

    /// <summary>The folder of the version in use. People can turn off the "current" link; then it is the newest folder.</summary>
    static string? Current(string app)
    {
        var current = Path.Combine(app, "current");
        if (Directory.Exists(current) || !Directory.Exists(app)) return current;
        return new DirectoryInfo(app).EnumerateDirectories().Where(d => !d.Name.StartsWith('_')).MaxBy(d => d.LastWriteTimeUtc)?.FullName;
    }

    /// <summary>Scoop used to call these files manifest.json and install.json. Apps installed back then still have those.</summary>
    static JsonDocument? ReadInstalled(string? folder, string file) => folder is null ? null : ReadJson(Path.Combine(folder, "scoop-" + file)) ?? ReadJson(Path.Combine(folder, file));

    string BucketFolder(string bucket)
    {
        var folder = Path.Combine(_root, "buckets", bucket, "bucket");
        return Directory.Exists(folder) ? folder : Path.Combine(_root, "buckets", bucket);
    }

    static JsonDocument? ReadJson(string file)
    {
        try { return JsonDocument.Parse(File.ReadAllText(file), new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public override async Task<IReadOnlyList<AppPackage>> ListInstalledAsync(CancellationToken ct = default)
    {
        // Fetches Scoop's catalogues. If that fails, for example offline, the last ones still work.
        if (DateTime.UtcNow - _refreshed > TimeSpan.FromMinutes(30))
        {
            try { await Run(TimeSpan.FromMinutes(2), ct, "update"); } catch (PackageException) { }
            _refreshed = DateTime.UtcNow;
        }
        return await Task.Run(Installed, ct);
    }

    /// <summary>In Scoop, 1.0-2 and 1.0+2 are later revisions of 1.0, not previews of it.</summary>
    internal static bool IsNewer(string candidate, string current) => Versions.IsNewer(Revision().Replace(candidate, "."), Revision().Replace(current, "."));
    [GeneratedRegex(@"\+|-(?=\d)")] private static partial Regex Revision();

    internal List<AppPackage> Installed()
    {
        var list = new List<AppPackage>();
        var apps = Path.Combine(_root, "apps");
        if (!Directory.Exists(apps)) return list;
        foreach (var dir in Directory.EnumerateDirectories(apps))
        {
            var name = Path.GetFileName(dir);
            if (name == "scoop") continue;
            using var manifest = ReadInstalled(Current(dir), "manifest.json");
            if (manifest is null) continue; // an install that did not finish
            using var install = ReadInstalled(Current(dir), "install.json");
            string version = Text(manifest.RootElement, "version"), bucket = install is null ? "" : Text(install.RootElement, "bucket");
            bool held = install is not null && install.RootElement.TryGetProperty("hold", out var h) && h.ValueKind == JsonValueKind.True;
            using var newest = bucket.Length > 0 ? ReadJson(Path.Combine(BucketFolder(bucket), name + ".json")) : null;
            var latest = newest is null ? version : Text(newest.RootElement, "version");
            // Like Scoop, which refuses to go back to a lower version.
            bool update = !held && version != "nightly" && IsNewer(latest, version);
            list.Add(new("scoop", "scoop", bucket.Length > 0 ? $"{bucket}/{name}" : name, name, Description(manifest.RootElement), version, update ? latest : version, update));
        }
        return list;
    }

    static string Description(JsonElement m) => m.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.Array ? string.Join(" ", d.EnumerateArray().Select(x => x.GetString())) : Text(m, "description");

    public override Task<IReadOnlyList<AppPackage>> SearchAsync(string query, CancellationToken ct = default) => Task.Run<IReadOnlyList<AppPackage>>(() =>
    {
        var buckets = Path.Combine(_root, "buckets");
        if (!Directory.Exists(buckets)) return [];
        return Directory.EnumerateDirectories(buckets).Select(b => Path.GetFileName(b)!).SelectMany(b => Directory.EnumerateFiles(BucketFolder(b), "*.json").Select(f => (Bucket: b, File: f, Name: Path.GetFileNameWithoutExtension(f))))
            .Where(f => f.Name.Contains(query.Trim().Replace(' ', '-'), StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.Name.Length).Take(30).Select(f =>
            {
                ct.ThrowIfCancellationRequested();
                using var m = ReadJson(f.File);
                return m is null ? null : new AppPackage("scoop", "scoop", $"{f.Bucket}/{f.Name}", f.Name, Description(m.RootElement), null, Text(m.RootElement, "version"));
            }).OfType<AppPackage>().ToList();
    }, ct);

    public override Task<AppDetails> GetDetailsAsync(AppPackage package, CancellationToken ct = default) => Task.Run(() =>
    {
        var id = Checked(package.Id);
        var name = NameOf(id);
        using var m = (id.Contains('/') ? ReadJson(Path.Combine(BucketFolder(id[..id.IndexOf('/')]), name + ".json")) : null) ?? ReadInstalled(Current(Path.Combine(_root, "apps", name)), "manifest.json")
            ?? throw new PackageException($"{package.Name} is no longer in its Scoop bucket.");
        var r = m.RootElement;
        var license = r.TryGetProperty("license", out var l) && l.ValueKind == JsonValueKind.Object ? Text(l, "identifier") : Text(r, "license");
        return new AppDetails(Description(r), "", Text(r, "version"), license, Text(r, "homepage"), "", "", []);
    }, ct);

    public override async Task<string> RunAsync(OperationKind kind, AppPackage package, IProgress<OperationProgress> progress, CancellationToken ct = default)
    {
        progress.Report(new(kind switch { OperationKind.Install => "Installing", OperationKind.Update => "Updating", _ => "Uninstalling" }));
        var id = Checked(package.Id);
        var r = await Run(Long, ct, Arguments(kind, id));
        // Scoop exits with 0 even after an error, so look at what is really there.
        var now = Installed().Find(p => p.Name.Equals(NameOf(id), StringComparison.OrdinalIgnoreCase));
        bool done = kind switch { OperationKind.Install => now is not null, OperationKind.Update => now is not null && !now.HasUpdate, _ => now is null };
        return done ? "" : throw Failure(r);
    }
}

public sealed partial class VcpkgProvider(HttpClient http) : CliProvider(http, "vcpkg.exe")
{
    List<JsonElement>? _catalogue;
    static string? Root => new[] { "VCPKG_ROOT", "VCPKG_INSTALLATION_ROOT" }.Select(Environment.GetEnvironmentVariable).FirstOrDefault(r => !string.IsNullOrEmpty(r));
    static string Triplet => Environment.GetEnvironmentVariable("VCPKG_DEFAULT_TRIPLET") is { Length: > 0 } t ? t
        : System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64-windows" : "x64-windows";
    protected override string? Exe => Cli.FirstIn(Root, "vcpkg.exe") ?? base.Exe;
    protected override TimeSpan Long => TimeSpan.FromHours(3); // it compiles libraries and everything they need
    public override string Id => "vcpkg";
    public override string DisplayName => "vcpkg";

    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]*:[a-z0-9][a-z0-9-]*$")] private static partial Regex SafeName();
    protected override string Checked(string id) => SafeName().IsMatch(id) ? id : throw new PackageException($"\"{id}\" is not a valid vcpkg library name.");
    // Classic mode, so that a project file in some folder is never changed. Without --recurse, removing a library others need fails and says so.
    protected override string[] Arguments(OperationKind kind, string id) => kind switch
    {
        OperationKind.Install => ["install", id, "--classic"], OperationKind.Update => ["upgrade", id, "--no-dry-run", "--classic"], _ => ["remove", id, "--classic"]
    };

    [GeneratedRegex(@"^\s+(?<id>[a-z0-9-]+:[a-z0-9-]+)\s+\S+ -> (?<latest>\S+)", RegexOptions.Multiline)] private static partial Regex Outdated();

    public override async Task<IReadOnlyList<AppPackage>> ListInstalledAsync(CancellationToken ct = default)
    {
        // One after the other: vcpkg locks its folder.
        var list = await Run(Quick, ct, "list", "--x-json", "--classic");
        var outdated = await Run(Quick, ct, "update", "--classic");
        return Parse(list.Output, outdated.Output);
    }

    internal static List<AppPackage> Parse(string list, string outdated)
    {
        int start = list.IndexOf('{');
        if (start < 0) return [];
        var latest = Outdated().Matches(outdated).ToDictionary(m => m.Groups["id"].Value, m => m.Groups["latest"].Value);
        using var doc = JsonDocument.Parse(list[start..]);
        return doc.RootElement.EnumerateObject().Select(p =>
        {
            string id = $"{Text(p.Value, "package_name")}:{Text(p.Value, "triplet")}", version = Text(p.Value, "version");
            if (p.Value.TryGetProperty("port_version", out var port) && port.TryGetInt32(out int n) && n > 0) version += $"#{n}"; // as vcpkg writes it
            bool update = latest.TryGetValue(id, out var v);
            var about = p.Value.TryGetProperty("desc", out var d) && d.ValueKind == JsonValueKind.Array ? string.Join(" ", d.EnumerateArray().Select(x => x.GetString())) : "";
            return new AppPackage("vcpkg", "vcpkg", id, id.Split(':')[0], about, version, update ? v : version, update);
        }).ToList();
    }

    async Task<List<JsonElement>> CatalogueAsync(CancellationToken ct)
    {
        if (_catalogue is not null) return _catalogue;
        using var doc = await GetJson("https://vcpkg.io/output.json", ct) ?? throw new PackageException("Could not load the vcpkg catalogue.");
        return _catalogue = doc.RootElement.Clone().GetProperty("Source").EnumerateArray().ToList();
    }

    static string About(JsonElement p) => p.TryGetProperty("Description", out var d) && d.ValueKind == JsonValueKind.Array ? string.Join(" ", d.EnumerateArray().Select(x => x.GetString())) : Text(p, "Description");

    public override async Task<IReadOnlyList<AppPackage>> SearchAsync(string query, CancellationToken ct = default) =>
        (await CatalogueAsync(ct)).Where(p => Text(p, "Name").Contains(query.Trim().Replace(' ', '-'), StringComparison.OrdinalIgnoreCase)).OrderBy(p => Text(p, "Name").Length).Take(20)
        .Select(p => new AppPackage("vcpkg", "vcpkg", $"{Text(p, "Name")}:{Triplet}", Text(p, "Name"), About(p), null, Text(p, "Version"))).ToList();

    public override async Task<AppDetails> GetDetailsAsync(AppPackage package, CancellationToken ct = default)
    {
        var name = Checked(package.Id).Split(':')[0];
        var p = (await CatalogueAsync(ct)).Find(x => Text(x, "Name") == name);
        if (p.ValueKind == JsonValueKind.Undefined) throw new PackageException($"{name} is not in the vcpkg catalogue.");
        return new(About(p) + "\n\nA C++ library. vcpkg builds it and everything it needs on your PC, which can take a long time and needs the C++ build tools.", "", Text(p, "Version"), Text(p, "License"), Text(p, "Homepage"), "", "", []);
    }
}
