using AppShelf.Core;
using AppShelf.ViewModels;
using Microsoft.UI.Xaml;

namespace AppShelf;

public partial class App : Application
{
    public static MainWindow Window { get; private set; } = null!;
    public static Services Services { get; private set; } = null!;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Services = new();
        Window = new MainWindow();
        Window.Activate();
    }
}

/// <summary>Composition root: one instance of each service and view model for the life of the app.</summary>
public sealed class Services
{
    public SettingsStore Store { get; } = new(SettingsStore.DefaultFolder);
    public AppSettings Settings { get; }
    public HttpClient Http { get; } = new() { Timeout = TimeSpan.FromSeconds(30) };
    public IReadOnlyList<IPackageProvider> Providers { get; }
    public OperationQueue Queue { get; }
    public ArtworkService Artwork { get; }
    public LibraryViewModel Library { get; }
    public UpdateViewModel UpdateVm { get; }

    public Services()
    {
        Settings = Store.Load();
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("AppShelf");
        Providers = [new WinGetProvider(() => Settings.IncludeStore, () => Settings.Interactive), new ScoopProvider(Http), new ChocolateyProvider(Http),
            new NpmProvider(Http), new BunProvider(Http), new PipProvider(Http), new UvProvider(Http), new CargoProvider(Http), new DotNetToolProvider(Http),
            new PowerShell7Provider(Http), new WindowsPowerShellProvider(Http), new VcpkgProvider(Http)];
        Queue = new(id => Providers.First(p => p.Id == id));
        Artwork = new(Http, SettingsStore.DefaultFolder);
        Library = new(this);
        UpdateVm = new(this);
    }

    public void Save() => Store.Save(Settings);
    public bool IsEnabled(IPackageProvider p) => p.Id == "winget" || !Settings.Disabled.Contains(p.Id);
}
