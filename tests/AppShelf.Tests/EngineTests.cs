using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AppShelf.Core;

namespace AppShelf.Tests;

sealed class FakeProvider(Func<AppPackage, CancellationToken, Task<string>> run) : IPackageProvider
{
    public int Peak, Active, Runs;
    public string Id => "fake";
    public string DisplayName => "Fake";
    public Task<bool> IsAvailableAsync(CancellationToken ct = default) => Task.FromResult(true);
    public Task<IReadOnlyList<AppPackage>> SearchAsync(string q, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<IReadOnlyList<AppPackage>> ListInstalledAsync(CancellationToken ct = default) => throw new NotSupportedException();
    public Task<AppDetails> GetDetailsAsync(AppPackage p, CancellationToken ct = default) => throw new NotSupportedException();
    public async Task<string> RunAsync(OperationKind kind, AppPackage p, IProgress<OperationProgress> progress, CancellationToken ct = default)
    {
        Runs++;
        Peak = Math.Max(Peak, Interlocked.Increment(ref Active));
        try { return await run(p, ct); } finally { Interlocked.Decrement(ref Active); }
    }
}

sealed class FakeHttp(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(reply(r));
}

public sealed class QueueTests
{
    static AppPackage App(string id) => new("fake", "fake", id, id);
    static async Task Idle(OperationQueue q) { for (int i = 0; q.IsBusy; i++) { Assert.True(i < 1000, "queue never finished"); await Task.Delay(5); } }

    [Fact]
    public async Task Runs_one_at_a_time_and_carries_on_after_a_failure()
    {
        var fake = new FakeProvider(async (p, _) => { await Task.Delay(10); return p.Id == "b" ? throw new PackageException("nope") : p.Id == "c" ? throw new InvalidOperationException("odd") : ""; });
        var q = new OperationQueue(_ => fake);
        var ops = new[] { "a", "b", "c", "d" }.Select(i => q.Add(OperationKind.Install, App(i))).ToList();
        await Idle(q);
        Assert.Equal(1, fake.Peak);
        Assert.Equal([OperationState.Succeeded, OperationState.Failed, OperationState.Failed, OperationState.Succeeded], ops.Select(o => o.State));
        Assert.Equal("nope", ops[1].Progress.Text);
    }

    [Fact]
    public async Task Same_app_is_queued_once_and_waiting_work_can_be_cancelled()
    {
        var gate = new TaskCompletionSource();
        var fake = new FakeProvider(async (_, ct) => { await gate.Task.WaitAsync(ct); return ""; });
        var q = new OperationQueue(_ => fake);
        var a = q.Add(OperationKind.Install, App("a"));
        var b = q.Add(OperationKind.Install, App("b"));
        Assert.Same(b, q.Add(OperationKind.Install, App("B")));
        q.Cancel(b);
        Assert.Equal(OperationState.Cancelled, b.State);
        gate.SetResult();
        await Idle(q);
        Assert.Equal(OperationState.Succeeded, a.State);
        Assert.Equal(1, fake.Runs);
    }

    [Fact]
    public async Task Running_work_can_be_cancelled_and_retried()
    {
        var fake = new FakeProvider(async (_, ct) => { await Task.Delay(50, ct); return ""; });
        var q = new OperationQueue(_ => fake);
        var a = q.Add(OperationKind.Update, App("a"));
        for (int i = 0; a.State != OperationState.Running && i < 1000; i++) await Task.Delay(1);
        q.Cancel(a);
        await Idle(q);
        Assert.Equal(OperationState.Cancelled, a.State);
        var again = q.Add(OperationKind.Update, App("a"));
        await Idle(q);
        Assert.Equal(OperationState.Succeeded, again.State);
    }
}

public sealed class ParsingTests
{
    [Fact]
    public void Npm_marks_only_outdated_packages()
    {
        var list = NpmProvider.Parse("""{"dependencies":{"npm":{"version":"12.0.0"},"@a/b":{"version":"1.0.0"}}}""", """{"@a/b":{"current":"1.0.0","latest":"2.0.0"}}""");
        Assert.False(list.Single(p => p.Id == "npm").HasUpdate);
        Assert.Equal("2.0.0", list.Single(p => p.HasUpdate).AvailableVersion);
        Assert.Empty(NpmProvider.Parse("", ""));
    }

    [Fact]
    public void Pip_marks_only_outdated_packages()
    {
        var list = PipProvider.Parse("""[{"name":"PyMuPDF","version":"1.0"},{"name":"x","version":"3"}]""", """[{"name":"pymupdf","version":"1.0","latest_version":"2.3"}]""");
        Assert.Equal("2.3", list.Single(p => p.HasUpdate).AvailableVersion);
        Assert.Equal(2, list.Count);
    }

    [Theory]
    [InlineData("typescript", true), InlineData("@angular/cli", true), InlineData("a&calc", false), InlineData("--global", false), InlineData("a b", false), InlineData("a\"b", false), InlineData("%PATH%", false), InlineData("../x", false)]
    public void Only_real_package_names_reach_the_command_line(string name, bool ok)
    {
        if (ok) Assert.Equal(name, Cli.Checked(name)); else Assert.Throws<PackageException>(() => Cli.Checked(name));
    }

    [Fact]
    public async Task Artwork_is_matched_by_id_https_only_and_cached()
    {
        var dir = Directory.CreateTempSubdirectory("appshelf").FullName;
        const string json = """{"icons_and_screenshots":{"vlc":{"icon":"https://x/v.png","images":["https://x/1.png","http://x/2.png"]},"notepad++":{"icon":"http://x/n.png","images":[]},"node-lts":{"icon":"https://x/js.png","images":[]}}}""";
        try
        {
            var online = new ArtworkService(new(new FakeHttp(_ => new(HttpStatusCode.OK) { Content = new StringContent(json) })), dir);
            await online.LoadAsync();
            Assert.Equal("https://x/v.png", online.Find("winget", "VideoLAN.VLC")!.Icon);
            Assert.Single(online.Find("winget", "VideoLAN.VLC")!.Screenshots);
            Assert.Null(online.Find("winget", "Notepad++.Notepad++")!.Icon);
            Assert.NotNull(online.Find("winget", "X.Node.LTS"));
            Assert.Null(online.Find("npm", "a.vlc"));
            var offline = new ArtworkService(new(new FakeHttp(_ => throw new HttpRequestException())), dir);
            await offline.LoadAsync();
            Assert.True(offline.IsLoaded);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("https://upload.wikimedia.org/wikipedia/commons/thumb/0/0c/A.svg/293px-A.svg.png", "https://upload.wikimedia.org/wikipedia/commons/thumb/0/0c/A.svg/250px-A.svg.png")]
    [InlineData("https://upload.wikimedia.org/wikipedia/commons/thumb/9/9a/A_1.svg/langfr-800px-A_1.svg.png", "https://upload.wikimedia.org/wikipedia/commons/thumb/9/9a/A_1.svg/langfr-250px-A_1.svg.png")]
    [InlineData("https://example.com/thumb/a/293px-A.png", "https://example.com/thumb/a/293px-A.png")]
    public void Wikimedia_icons_use_a_size_it_serves(string listed, string used) =>
        Assert.Equal(used, ArtworkService.Parse("""{"icons_and_screenshots":{"a":{"icon":"URL","images":[]}}}""".Replace("URL", listed))["a"].Icon);

    [Fact]
    public void Settings_survive_a_round_trip_and_a_damaged_file()
    {
        var dir = Directory.CreateTempSubdirectory("appshelf").FullName;
        try
        {
            var store = new SettingsStore(dir);
            store.Save(new() { Theme = "Dark", Ignored = ["winget:a.b"] });
            Assert.Equal("Dark", store.Load().Theme);
            Assert.Contains("winget:a.b", store.Load().Ignored);
            File.WriteAllText(Path.Combine(dir, "settings.json"), "{oops");
            Assert.Equal("System", store.Load().Theme);
        }
        finally { Directory.Delete(dir, true); }
    }
}

public sealed class SelfUpdateTests
{
    static readonly byte[] File1 = Encoding.UTF8.GetBytes("installer");
    static string Release(string tag, string? sha = null, string repo = "aravind9643/appshelf-windows") => JsonSerializer.Serialize(new
    {
        tag_name = tag, draft = false, prerelease = false,
        assets = new[] { new { browser_download_url = $"https://github.com/{repo}/releases/download/{tag}/AppShelf-x64.msi", size = File1.Length, digest = "sha256:" + (sha ?? Convert.ToHexString(SHA256.HashData(File1)).ToLowerInvariant()) } }
    });

    [Fact]
    public void Offers_only_newer_versions_from_this_repository()
    {
        Assert.Null(UpdateService.Parse(Release("v1.0.0"), new(1, 0, 0, 0)));
        Assert.Equal(new Version(1, 1, 0), UpdateService.Parse(Release("v1.1.0"), new(1, 0, 0, 0))!.Version);
        Assert.Throws<InvalidDataException>(() => UpdateService.Parse(Release("v1.1.0", repo: "someone/else"), new(1, 0, 0)));
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task Keeps_a_download_only_if_its_hash_matches(bool good)
    {
        var dir = Directory.CreateTempSubdirectory("appshelf").FullName;
        try
        {
            var info = UpdateService.Parse(Release("v2.0.0", good ? null : new string('0', 64)), new(1, 0, 0))!;
            var service = new UpdateService(new FakeHttp(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(File1) }));
            if (good) Assert.True(File.Exists(await service.DownloadAsync(info, dir)));
            else { await Assert.ThrowsAsync<InvalidDataException>(() => service.DownloadAsync(info, dir)); Assert.Empty(Directory.GetFiles(dir)); }
        }
        finally { Directory.Delete(dir, true); }
    }
}

/// <summary>These use the real winget. Run them with: dotnet test --filter Category=Live</summary>
[Trait("Category", "Live")]
public sealed class LiveTests
{
    readonly WinGetProvider _winget = new(() => false, () => false);

    [Fact]
    public async Task Searches_and_reads_details()
    {
        var hit = (await _winget.SearchAsync("vlc")).First(p => p.Id == "VideoLAN.VLC");
        var d = await _winget.GetDetailsAsync(hit);
        Assert.Equal("VideoLAN", d.Publisher);
        Assert.NotEmpty(d.Description);
    }

    /// <summary>Each property of each result is a call to another process, so a careless read here is felt at once.</summary>
    [Theory, InlineData("editor"), InlineData("player")]
    public async Task Search_is_fast(string query)
    {
        await _winget.SearchAsync("vlc"); // starts winget
        var time = System.Diagnostics.Stopwatch.StartNew();
        var found = await _winget.SearchAsync(query);
        Assert.True(time.Elapsed < TimeSpan.FromSeconds(3), $"{found.Count} results took {time.Elapsed.TotalSeconds:0.0}s");
    }

    [Fact]
    public async Task Lists_installed_apps() => Assert.NotEmpty(await _winget.ListInstalledAsync());

    [Fact]
    public async Task Store_apps_can_be_found_and_opened()
    {
        var store = new WinGetProvider(() => true, () => false);
        var hit = (await store.SearchAsync("WhatsApp")).First(p => p is { Source: "msstore", Name: "WhatsApp" });
        Assert.NotEmpty((await store.GetDetailsAsync(hit)).Description);
    }

    [Fact]
    public async Task Lists_the_whole_catalogue()
    {
        var time = System.Diagnostics.Stopwatch.StartNew();
        var all = await _winget.CatalogueAsync();
        Assert.True(all.Count > 5000, $"only {all.Count}");
        Assert.Contains(all, p => p is { Id: "7zip.7zip", Name.Length: > 0 });
        Assert.True(time.Elapsed < TimeSpan.FromSeconds(30), $"{all.Count} apps took {time.Elapsed.TotalSeconds:0.0}s");
    }

    [Fact]
    public async Task Every_hand_picked_app_exists()
    {
        var picks = Collections.All.SelectMany(c => c.Picks).Concat(Collections.Spotlight).Select(p => p.Id).Distinct().ToList();
        Assert.Empty(picks.Except(await _winget.ExistingAsync(picks)));
    }

    /// <summary>The whole path of "Close and update", with a real app that is running. Changes the PC, so CI runs it.</summary>
    [Fact]
    public async Task Updates_a_running_app_only_after_closing_it()
    {
        if (Environment.GetEnvironmentVariable("APPSHELF_ALLOW_INSTALL") != "1") return;
        const string id = "junegunn.fzf";
        var r = await Cli.RunAsync("winget.exe", ["install", "--id", id, "-e", "--version", "0.60.0", "--source", "winget", "--accept-source-agreements", "--accept-package-agreements", "--disable-interactivity"], TimeSpan.FromMinutes(4), default);
        var old = (await _winget.ListInstalledAsync()).FirstOrDefault(p => p.Id == id);
        Assert.True(old is { HasUpdate: true }, $"{old}\n{r.Output}");
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WinGet\Packages");
        var exe = Directory.EnumerateFiles(root, "fzf.exe", SearchOption.AllDirectories).First();
        // Reads its list from here, so it waits until this end closes.
        using var running = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "--filter x") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true })!;
        var q = new OperationQueue(_ => _winget);
        async Task<Operation> Do(OperationKind kind)
        {
            var op = q.Add(kind, old!);
            for (int i = 0; op.IsActive && i < 900; i++) await Task.Delay(200);
            return op;
        }

        var blocked = await Do(OperationKind.Update);
        Assert.True(blocked is { State: OperationState.Failed, IsInUse: true }, blocked.Progress.Text);
        Assert.False(running.HasExited);
        Assert.True(File.Exists(exe));

        await InUse.CloseAsync(InUse.Find(id), TimeSpan.FromSeconds(2));
        var done = await Do(OperationKind.Update);
        Assert.True(done.State == OperationState.Succeeded, done.Progress.Text);
        var now = (await _winget.ListInstalledAsync()).First(p => p.Id == id);
        Assert.True(!now.HasUpdate && now.InstalledVersion != "0.60.0", $"{now}");
        Assert.Equal(OperationState.Succeeded, (await Do(OperationKind.Uninstall)).State);
    }

    /// <summary>Changes the PC, so it runs only where APPSHELF_ALLOW_INSTALL is set, such as in CI.</summary>
    [Fact]
    public async Task Installs_and_uninstalls_a_real_app()
    {
        if (Environment.GetEnvironmentVariable("APPSHELF_ALLOW_INSTALL") != "1") return;
        var q = new OperationQueue(_ => _winget);
        var app = new AppPackage("winget", "winget", "jqlang.jq", "jq");
        foreach (var (kind, present) in new[] { (OperationKind.Install, true), (OperationKind.Uninstall, false) })
        {
            var op = q.Add(kind, app);
            for (int i = 0; op.IsActive && i < 900; i++) await Task.Delay(200);
            Assert.True(op.State == OperationState.Succeeded, $"{kind}: {op.State} {op.Progress.Text}");
            Assert.Equal(present, (await _winget.ListInstalledAsync()).Any(p => p.Id == app.Id));
        }
    }
}
