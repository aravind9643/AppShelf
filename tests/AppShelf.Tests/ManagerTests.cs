using System.Text.Json;
using AppShelf.Core;

namespace AppShelf.Tests;

public sealed class ManagerParsingTests
{
    [Theory]
    [InlineData("1.10.0", "1.9.9", true), InlineData("1.0", "1.0.0", false), InlineData("2.0.0", "2.0.0-beta.1", true), InlineData("2.0.0-beta.10", "2.0.0-beta.9", true)]
    [InlineData("1.9.0", "2.0.0-beta", false), InlineData("v1.2", "1.1", true), InlineData("1.0.0+b", "1.0.0+a", false), InlineData(null, "1", false), InlineData("", "1", false)]
    public void Only_really_newer_versions_count(string? candidate, string? current, bool newer) => Assert.Equal(newer, Versions.IsNewer(candidate, current));

    [Fact]
    public void Chocolatey_skips_pinned_packages()
    {
        var list = ChocolateyProvider.Parse("jq|1.7.1\r\nvlc|3.0.1\r\ngit|2.0\r\n", "jq|1.7.1|1.8.2|false\r\nvlc|3.0.1|3.0.2|true\r\n");
        Assert.Equal("1.8.2", Assert.Single(list, p => p.HasUpdate).AvailableVersion);
        Assert.Equal(3, list.Count);
    }

    [Fact]
    public void Cargo_tells_registry_installs_from_others()
    {
        var list = CargoProvider.Parse("ripgrep v14.0.0:\n    rg.exe\nmine v0.1.0 (C:\\src\\mine):\n    mine.exe\n");
        Assert.Equal([("ripgrep", true), ("mine", false)], list.Select(p => (p.Package.Id, p.FromRegistry)));
        Assert.Equal("1.10.0", CargoProvider.NewestInIndex("""{"vers":"1.9.0","yanked":false}""" + "\n" + """{"vers":"1.10.0","yanked":false}""" + "\n" + """{"vers":"1.11.0","yanked":true}""" + "\n" + """{"vers":"2.0.0-rc.1","yanked":false}"""));
    }

    [Fact]
    public void Uv_reads_versions_and_updates()
    {
        var p = Assert.Single(UvProvider.Parse("ruff v0.1.0\n- ruff.exe\n", "ruff v0.1.0 [latest: 0.2.0]\n- ruff.exe\n"));
        Assert.Equal(("ruff", "0.1.0", "0.2.0", true), (p.Id, p.InstalledVersion, p.AvailableVersion, p.HasUpdate));
        Assert.Empty(UvProvider.Parse("No tools installed\n", ""));
    }

    [Fact]
    public void Dotnet_reads_the_table() => Assert.Equal("2.1.4", Assert.Single(DotNetToolProvider.Parse("Package Id      Version      Commands\r\n-------------------------\r\ndotnetsay       2.1.4        dotnetsay\r\n")).InstalledVersion);

    [Fact]
    public void Gallery_keeps_the_newest_of_several_versions()
    {
        var dir = Directory.CreateTempSubdirectory("appshelf").FullName;
        try
        {
            foreach (var (name, version, repository) in new[] { ("Pester", "5.9.0", "PSGallery"), ("Pester", "5.10.0", "PSGallery"), ("Mine", "1.0", "Work") })
            {
                var f = Directory.CreateDirectory(Path.Combine(dir, name, version)).FullName + @"\PSGetModuleInfo.xml";
                File.WriteAllText(f, $"""<Objs><S N="Name">{name}</S><S N="Version">{version}</S><S N="Description">A &amp; B</S><S N="Repository">{repository}</S></Objs>""");
                File.SetAttributes(f, FileAttributes.Hidden); // as PowerShell does
            }
            Directory.CreateDirectory(Path.Combine(dir, "BuiltIn", "1.0"));
            var list = GalleryProvider.Read([dir, dir + "-missing"], "pwsh");
            Assert.Equal(["Mine False 1.0", "Pester True 5.10.0"], list.Select(p => $"{p.Package.Id} {p.FromGallery} {p.Package.InstalledVersion}").Order());
            Assert.Equal("A & B", list[0].Package.Summary);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Vcpkg_reads_libraries_and_updates()
    {
        var list = VcpkgProvider.Parse("""{"zlib:x64-windows":{"package_name":"zlib","triplet":"x64-windows","version":"1.2","port_version":1,"features":[],"desc":["A library"]}}""",
            "The following packages differ from their port versions:\n    zlib:x64-windows                 1.2#1 -> 1.3\n");
        Assert.Equal("1.2#1", list[0].InstalledVersion);
        Assert.Equal(("zlib:x64-windows", "1.3", true), (list[0].Id, list[0].AvailableVersion, list[0].HasUpdate));
    }

    [Theory]
    [InlineData("1.0-2", "1.0", true), InlineData("1.0+2", "1.0+1", true), InlineData("1.0", "1.0-rc1", true), InlineData("1.0-rc1", "1.0", false), InlineData("2026-02-01", "2026-01-31", true), InlineData("1.8", "1.10", false)]
    public void Scoop_revisions_are_newer(string candidate, string current, bool newer) => Assert.Equal(newer, ScoopProvider.IsNewer(candidate, current));

    [Fact]
    public void Scoop_and_Bun_read_their_folders()
    {
        var dir = Directory.CreateTempSubdirectory("appshelf").FullName;
        void Write(string file, string text) { var f = Path.Combine(dir, file); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, text); }
        try
        {
            Write(@"apps\jq\current\manifest.json", """{"version":"1.7","description":"JSON"}""");
            Write(@"apps\jq\current\install.json", """{"bucket":"main"}""");
            Write(@"apps\held\current\manifest.json", """{"version":"1"}""");
            Write(@"apps\held\current\install.json", """{"bucket":"main","hold":true}""");
            Write(@"apps\new\current\scoop-manifest.json", """{"version":"3"}""");
            Write(@"apps\new\current\manifest.json", """{"note":"belongs to the app itself"}""");
            Write(@"apps\new\current\scoop-install.json", """{"bucket":"main"}""");
            Write(@"buckets\main\bucket\new.json", """{"version":"2"}"""); // the catalogue went back a version
            Write(@"apps\nolink\4.0\scoop-manifest.json", """{"version":"4.0"}""");
            Write(@"buckets\main\bucket\jq.json", """{"version":"1.8"}""");
            Write(@"buckets\main\bucket\held.json", """{"version":"2"}""");
            var scoop = new ScoopProvider(new(), dir).Installed();
            var jq = Assert.Single(scoop, p => p.HasUpdate);
            Assert.Equal(("main/jq", "1.7", "1.8"), (jq.Id, jq.InstalledVersion, jq.AvailableVersion));
            Assert.Equal(["held 1", "jq 1.7", "new 3", "nolink 4.0"], scoop.Select(p => $"{p.Name} {p.InstalledVersion}").Order());

            Assert.Equal(Path.Combine(dir, "scoop"), ScoopProvider.FindRoot(dir, null));
            Write(@".config\scoop\config.json", """{"root_path":"E:\\Scoop"}""");
            Assert.Equal(@"E:\Scoop", ScoopProvider.FindRoot(dir, null));
            Assert.Equal(@"F:\S", ScoopProvider.FindRoot(dir, @"F:\S"));

            Write(@"bun\package.json", """{"dependencies":{"@a/b":"^1.0.0"}}""");
            Write(@"bun\node_modules\@a\b\package.json", """{"version":"1.2.0"}""");
            Assert.Equal("1.2.0", Assert.Single(BunProvider.Read(Path.Combine(dir, "bun"))).InstalledVersion);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task A_running_app_is_noticed_and_can_be_closed()
    {
        var dir = Directory.CreateTempSubdirectory("appshelf").FullName;
        try
        {
            var app = Directory.CreateDirectory(Path.Combine(dir, "some.app_Source", "bin")).FullName;
            var exe = Path.Combine(app, "sample.exe");
            File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe);
            Assert.Empty(InUse.Find("some.app", [dir]));
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
            try
            {
                var running = InUse.Find("some.app", [dir]);
                Assert.Equal("sample.exe", InUse.Names(running));
                Assert.Empty(InUse.Find("some", [dir])); // another app whose id only begins the same

                // A reused process number must never close somebody else's program.
                await InUse.CloseAsync([running[0] with { Started = running[0].Started.AddSeconds(-5) }], TimeSpan.FromSeconds(1));
                Assert.False(p.HasExited);

                await InUse.CloseAsync(running, TimeSpan.FromSeconds(1));
                Assert.True(p.WaitForExit(5000));
                await InUse.CloseAsync(running, TimeSpan.FromSeconds(1)); // already closed is fine
            }
            finally { if (!p.HasExited) p.Kill(); p.WaitForExit(); }
            Assert.Empty(InUse.Find("some.app", [dir]));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory, InlineData("""{"UseNpm":false,"UsePip":true}""", "npm"), InlineData("""{"UsePip":false}""", "pip")]
    public void Sources_turned_off_in_version_1_0_stay_off(string old, string off) => Assert.Equal([off], JsonSerializer.Deserialize<AppSettings>(old)!.Disabled);
}

[Trait("Category", "Live")]
public sealed class ManagerLiveTests
{
    static readonly HttpClient Http = Create();
    static HttpClient Create() { var h = new HttpClient(); h.DefaultRequestHeaders.UserAgent.ParseAdd("AppShelf"); return h; }

    static IPackageProvider Provider(string id) => id switch
    {
        "npm" => new NpmProvider(Http), "bun" => new BunProvider(Http), "pip" => new PipProvider(Http), "uv" => new UvProvider(Http), "cargo" => new CargoProvider(Http), "dotnet" => new DotNetToolProvider(Http),
        "choco" => new ChocolateyProvider(Http), "powershell" => new WindowsPowerShellProvider(Http), "pwsh" => new PowerShell7Provider(Http), "vcpkg" => new VcpkgProvider(Http), "scoop" => new ScoopProvider(Http),
        _ => throw new ArgumentException(id)
    };

    [Theory]
    [InlineData("npm", "cowsay"), InlineData("bun", "cowsay"), InlineData("pip", "pycowsay"), InlineData("uv", "pycowsay"), InlineData("cargo", "ripgrep"), InlineData("dotnet", "dotnetsay")]
    [InlineData("choco", "jq"), InlineData("powershell", "Pester"), InlineData("pwsh", "Pester"), InlineData("vcpkg", "zlib")]
    public async Task Catalogue_search_and_details_work(string id, string query)
    {
        var p = Provider(id);
        var hit = (await p.SearchAsync(query)).First(x => x.Name.Equals(query, StringComparison.OrdinalIgnoreCase));
        Assert.False(string.IsNullOrEmpty(hit.AvailableVersion));
        Assert.False(string.IsNullOrEmpty((await p.GetDetailsAsync(hit)).Description));
    }

    /// <summary>Changes nothing: lists whatever each manager on this PC has.</summary>
    [Theory, InlineData("npm"), InlineData("pip"), InlineData("powershell"), InlineData("pwsh"), InlineData("dotnet")]
    public async Task Listing_works_where_the_manager_exists(string id)
    {
        var p = Provider(id);
        if (await p.IsAvailableAsync()) Assert.All(await p.ListInstalledAsync(), x => Assert.False(string.IsNullOrEmpty(x.InstalledVersion)));
    }
}

/// <summary>
/// Installs, updates and uninstalls one small package with the manager named in APPSHELF_MANAGER. APPSHELF_OLD holds a
/// command that installs an old version of it. Changes the PC, so CI runs it, one manager per job.
/// </summary>
[Trait("Category", "Manager")]
public sealed class ManagerRoundTrip
{
    [Fact]
    public async Task Installs_updates_and_uninstalls()
    {
        var manager = Environment.GetEnvironmentVariable("APPSHELF_MANAGER");
        if (string.IsNullOrEmpty(manager)) return;
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("AppShelf");
        IPackageProvider[] all = [new NpmProvider(http), new BunProvider(http), new PipProvider(http), new UvProvider(http), new CargoProvider(http), new DotNetToolProvider(http), new ChocolateyProvider(http), new WindowsPowerShellProvider(http), new PowerShell7Provider(http), new VcpkgProvider(http), new ScoopProvider(http)];
        IPackageProvider p = manager is "winget" or "msstore" ? new WinGetProvider(() => manager == "msstore", () => false) : all.First(x => x.Id == manager);
        if (Environment.GetEnvironmentVariable("APPSHELF_LIMITED") == "1") Assert.False(Environment.IsPrivilegedProcess, "this run must not have administrator rights");
        Assert.True(await p.IsAvailableAsync(), $"{manager} was not found");
        var name = Environment.GetEnvironmentVariable("APPSHELF_PACKAGE")!;
        var queue = new OperationQueue(_ => p);
        async Task<AppPackage?> Find() => (await p.ListInstalledAsync()).FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        async Task Do(OperationKind kind, AppPackage package)
        {
            var op = queue.Add(kind, package);
            for (int i = 0; op.IsActive && i < 3000; i++) await Task.Delay(200);
            Assert.True(op.State == OperationState.Succeeded, $"{kind}: {op.State}. {op.Progress.Text}");
        }

        var hit = (await p.SearchAsync(name)).First(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && (p.Id != "winget" || x.Source == manager));
        await Do(OperationKind.Install, hit);
        var installed = await Find();
        Assert.True(installed is { HasUpdate: false }, $"after install: {installed}");
        Assert.Equal(hit.Key, installed!.Key); // or search would not show it as installed
        await Do(OperationKind.Uninstall, installed);
        var time = System.Diagnostics.Stopwatch.StartNew();
        var left = await Find();
        var first = left;
        while (left is not null && time.Elapsed < TimeSpan.FromSeconds(40)) { await Task.Delay(500); left = await Find(); }
        Assert.True(first is null, $"still listed right after uninstalling: {first}; {(left is null ? $"gone after {time.Elapsed.TotalSeconds:0.0}s" : "and 40 s later")}");

        if (Environment.GetEnvironmentVariable("APPSHELF_OLD") is { Length: > 0 } old)
        {
            var r = await Cli.RunAsync(Cli.Find("pwsh.exe")!, ["-NoProfile", "-Command", old], TimeSpan.FromMinutes(8), default);
            var before = await Find();
            Assert.True(before is { HasUpdate: true }, $"old version not offered an update: {before}\n{r.Output}\n{r.Error}");
            await Do(OperationKind.Update, before!);
            var after = await Find();
            Assert.True(after is { HasUpdate: false } && after.InstalledVersion != before!.InstalledVersion, $"after update: {after}");
            await Do(OperationKind.Uninstall, after!);
            Assert.Null(await Find());
        }
    }
}
