using System.Net;
using System.Text.Json;

namespace AppShelf.Core;

/// <summary>Shared behaviour of the command-line package managers.</summary>
public abstract class CliProvider(HttpClient http, params string[] executables) : IPackageProvider
{
    protected static readonly TimeSpan Quick = TimeSpan.FromMinutes(1);
    /// <summary>How long one install may take. Managers that compile from source need more.</summary>
    protected virtual TimeSpan Long => TimeSpan.FromMinutes(15);
    protected HttpClient Http => http;
    protected virtual string? Exe => Cli.Find(executables);
    protected virtual string Checked(string id) => Cli.Checked(id);

    public abstract string Id { get; }
    public abstract string DisplayName { get; }
    public abstract Task<IReadOnlyList<AppPackage>> SearchAsync(string query, CancellationToken ct = default);
    public abstract Task<IReadOnlyList<AppPackage>> ListInstalledAsync(CancellationToken ct = default);
    public abstract Task<AppDetails> GetDetailsAsync(AppPackage package, CancellationToken ct = default);
    protected abstract string[] Arguments(OperationKind kind, string name);

    public Task<bool> IsAvailableAsync(CancellationToken ct = default) => Task.Run(() => Exe is not null, ct);

    protected Task<CliResult> Run(TimeSpan timeout, CancellationToken ct, params string[] args) =>
        Task.Run(() => Cli.RunAsync(Exe ?? throw new PackageException($"{DisplayName} is not installed."), args, timeout, ct), ct);

    public virtual async Task<string> RunAsync(OperationKind kind, AppPackage package, IProgress<OperationProgress> progress, CancellationToken ct = default)
    {
        progress.Report(new(kind switch { OperationKind.Install => "Installing", OperationKind.Update => "Updating", _ => "Uninstalling" }));
        var r = await Run(Long, ct, Arguments(kind, Checked(package.Id)));
        return r.ExitCode == 0 ? "" : throw Failure(r);
    }

    /// <summary>Picks the line that explains the failure. Some managers write errors to normal output.</summary>
    protected PackageException Failure(CliResult r)
    {
        var lines = $"{r.Output}\n{r.Error}".Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var line = lines.FirstOrDefault(l => l.Contains("error", StringComparison.OrdinalIgnoreCase)) ?? lines.LastOrDefault() ?? $"{DisplayName} failed with code {r.ExitCode}.";
        return new(line.Length > 300 ? line[..300] : line);
    }

    /// <summary>Looks up the newest version of each package, a few at a time. One that cannot be checked keeps its version.</summary>
    protected async Task<IReadOnlyList<AppPackage>> WithLatestAsync(IEnumerable<AppPackage> installed, Func<string, CancellationToken, Task<string?>> latest, CancellationToken ct)
    {
        using var slots = new SemaphoreSlim(6);
        return await Task.WhenAll(installed.Select(async p =>
        {
            await slots.WaitAsync(ct);
            try { return await latest(p.Id, ct) is { } v && Versions.IsNewer(v, p.InstalledVersion) ? p with { AvailableVersion = v, HasUpdate = true } : p; }
            catch (PackageException) { return p; }
            finally { slots.Release(); }
        }));
    }

    protected async Task<JsonDocument?> GetJson(string url, CancellationToken ct)
    {
        try
        {
            return await GetText(url, ct) is { } text ? JsonDocument.Parse(text) : null;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new PackageException($"Could not reach {DisplayName}. Check your internet connection and try again.", e);
        }
    }

    /// <summary>Null means the address does not exist, which here means there is no such package.</summary>
    protected async Task<string?> GetText(string url, CancellationToken ct)
    {
        try
        {
            using var r = await http.GetAsync(url, ct);
            if (r.StatusCode == HttpStatusCode.NotFound) return null;
            r.EnsureSuccessStatusCode();
            return await r.Content.ReadAsStringAsync(ct);
        }
        catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new PackageException($"Could not reach {DisplayName}. Check your internet connection and try again.", e);
        }
    }

    protected static string Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
}

/// <summary>The npm registry, which npm and Bun share.</summary>
public abstract class NpmRegistryProvider(HttpClient http, params string[] executables) : CliProvider(http, executables)
{
    public override async Task<IReadOnlyList<AppPackage>> SearchAsync(string query, CancellationToken ct = default)
    {
        using var doc = await GetJson($"https://registry.npmjs.org/-/v1/search?size=20&text={Uri.EscapeDataString(query)}", ct);
        return doc is null ? [] : ParseSearch(doc.RootElement, Id);
    }

    internal static List<AppPackage> ParseSearch(JsonElement root, string provider) => root.GetProperty("objects").EnumerateArray().Select(o => o.GetProperty("package"))
        .Select(p => new AppPackage(provider, provider, Text(p, "name"), Text(p, "name"), Text(p, "description"), null, Text(p, "version"))).ToList();

    public override async Task<AppDetails> GetDetailsAsync(AppPackage package, CancellationToken ct = default)
    {
        using var doc = await GetJson($"https://registry.npmjs.org/{Cli.Checked(package.Id).Replace("/", "%2F")}/latest", ct)
            ?? throw new PackageException($"{package.Name} is not in the npm registry.");
        var r = doc.RootElement;
        var tags = r.TryGetProperty("keywords", out var k) && k.ValueKind == JsonValueKind.Array
            ? k.EnumerateArray().Where(t => t.ValueKind == JsonValueKind.String).Select(t => t.GetString()!).ToList() : [];
        var author = r.TryGetProperty("author", out var a) ? Text(a, "name") : "";
        return new(Text(r, "description"), author, Text(r, "version"), Text(r, "license"), Text(r, "homepage"), "", "", tags);
    }
}

public sealed class NpmProvider(HttpClient http) : NpmRegistryProvider(http, "npm.exe", "npm.cmd")
{
    public override string Id => "npm";
    public override string DisplayName => "npm";

    protected override string[] Arguments(OperationKind kind, string name) => kind == OperationKind.Uninstall
        ? ["uninstall", "-g", name] : ["install", "-g", $"{name}@latest", "--no-fund", "--no-audit"];

    public override async Task<IReadOnlyList<AppPackage>> ListInstalledAsync(CancellationToken ct = default)
    {
        // Both report through JSON even when they exit with 1.
        var list = Run(Quick, ct, "ls", "-g", "--depth=0", "--json");
        var outdated = Run(Quick, ct, "outdated", "-g", "--json");
        return Parse((await list).Output, (await outdated).Output);
    }

    internal static List<AppPackage> Parse(string list, string outdated)
    {
        using var newer = JsonDocument.Parse(string.IsNullOrWhiteSpace(outdated) ? "{}" : outdated);
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(list) ? "{}" : list);
        if (!doc.RootElement.TryGetProperty("dependencies", out var all)) return [];
        return all.EnumerateObject().Select(p =>
        {
            var current = Text(p.Value, "version");
            var latest = newer.RootElement.TryGetProperty(p.Name, out var n) ? Text(n, "latest") : "";
            bool update = latest.Length > 0 && latest != current;
            return new AppPackage("npm", "npm", p.Name, p.Name, "", current, update ? latest : current, update);
        }).ToList();
    }
}

/// <summary>PyPI, which pip and uv share.</summary>
public abstract class PyPiProvider(HttpClient http, params string[] executables) : CliProvider(http, executables)
{
    /// <summary>PyPI has no search service, so this finds a package by its exact name.</summary>
    public override async Task<IReadOnlyList<AppPackage>> SearchAsync(string query, CancellationToken ct = default)
    {
        string name;
        try { name = Cli.Checked(query.Trim()); } catch (PackageException) { return []; }
        if (name.StartsWith('@')) return [];
        using var doc = await GetJson($"https://pypi.org/pypi/{name}/json", ct);
        if (doc is null) return [];
        var info = doc.RootElement.GetProperty("info");
        return [new(Id, Id, Text(info, "name"), Text(info, "name"), Text(info, "summary"), null, Text(info, "version"))];
    }

    public override async Task<AppDetails> GetDetailsAsync(AppPackage package, CancellationToken ct = default)
    {
        using var doc = await GetJson($"https://pypi.org/pypi/{Cli.Checked(package.Id)}/json", ct) ?? throw new PackageException($"{package.Name} is not on PyPI.");
        var i = doc.RootElement.GetProperty("info");
        var tags = Text(i, "keywords").Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var license = Text(i, "license_expression") is { Length: > 0 } x ? x : Text(i, "license").Split('\n')[0];
        var about = Text(i, "summary") is { Length: > 0 } summary ? summary : Text(i, "description") is { Length: > 600 } d ? d[..600] + "…" : Text(i, "description");
        return new(about, Text(i, "author"), Text(i, "version"), license, Text(i, "package_url"), "", "", tags);
    }
}

public sealed class PipProvider(HttpClient http) : PyPiProvider(http, "pip.exe", "pip3.exe")
{
    public override string Id => "pip";
    public override string DisplayName => "pip";

    protected override string[] Arguments(OperationKind kind, string name) => kind == OperationKind.Uninstall
        ? ["uninstall", "-y", name] : ["install", "--upgrade", "--disable-pip-version-check", name];

    public override async Task<IReadOnlyList<AppPackage>> ListInstalledAsync(CancellationToken ct = default)
    {
        var list = Run(Quick, ct, "list", "--format", "json", "--disable-pip-version-check");
        // Slow: pip asks PyPI about every package.
        var outdated = Run(TimeSpan.FromMinutes(3), ct, "list", "--outdated", "--format", "json", "--disable-pip-version-check");
        return Parse((await list).Output, (await outdated).Output);
    }

    internal static List<AppPackage> Parse(string list, string outdated)
    {
        using var newer = JsonDocument.Parse(string.IsNullOrWhiteSpace(outdated) ? "[]" : outdated);
        using var all = JsonDocument.Parse(string.IsNullOrWhiteSpace(list) ? "[]" : list);
        var latest = newer.RootElement.EnumerateArray().ToDictionary(p => Text(p, "name"), p => Text(p, "latest_version"), StringComparer.OrdinalIgnoreCase);
        return all.RootElement.EnumerateArray().Select(p =>
        {
            string name = Text(p, "name"), current = Text(p, "version");
            bool update = latest.TryGetValue(name, out var v);
            return new AppPackage("pip", "pip", name, name, "", current, update ? v : current, update);
        }).ToList();
    }
}
