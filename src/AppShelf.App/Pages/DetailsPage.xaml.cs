using AppShelf.Core;
using AppShelf.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;

namespace AppShelf.Pages;

[ObservableObject]
public sealed partial class DetailsPage : Page
{
    CancellationTokenSource? _load;
    [ObservableProperty] public partial AppItem? Item { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Version), nameof(License), nameof(Tags))] public partial AppDetails? Details { get; set; }
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasProblem))] public partial string Problem { get; set; } = "";
    public bool HasProblem => Problem.Length > 0;
    public string Version => Details?.Version is { Length: > 0 } v ? v : Item?.Package.AvailableVersion ?? "";
    public string License => Details is null ? "" : Details.License.Length > 0 ? Details.License : "Not stated";
    public string Tags => string.Join("  ·  ", Details?.Tags.Take(12) ?? []);

    public DetailsPage() => InitializeComponent();

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        Item = (AppItem)e.Parameter;
        var load = _load = new();
        ShowScreenshots();
        IsLoading = true;
        try { Details = await App.Services.Providers.First(p => p.Id == Item.Package.Provider).GetDetailsAsync(Item.Package, load.Token); }
        catch (PackageException x) { Problem = x.Message; }
        catch (OperationCanceledException) { /* the user moved on */ }
        finally { IsLoading = false; }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => _load?.Cancel();

    void ShowScreenshots()
    {
        foreach (var url in Item!.Artwork?.Screenshots.Take(8) ?? [])
        {
            var image = new Image { Height = 260, Stretch = Stretch.Uniform, Source = new BitmapImage(new(url)) { DecodePixelHeight = 520 } };
            var frame = new Border { Child = image, CornerRadius = new(8) };
            image.ImageFailed += (_, _) => { Shots.Children.Remove(frame); ShotsScroller.Visibility = Ui.VisibleIf(Shots.Children.Count > 0); };
            Shots.Children.Add(frame);
        }
        ShotsScroller.Visibility = Ui.VisibleIf(Shots.Children.Count > 0);
    }

    public Visibility CanRemove(bool installed, bool working) => Ui.VisibleIf(installed && !working);

    /// <summary>In a narrow window the facts move below the description.</summary>
    void Reflow(object sender, SizeChangedEventArgs e)
    {
        bool narrow = e.NewSize.Width < 860;
        SideColumn.Width = new(narrow ? 0 : 300);
        Body.ColumnSpacing = narrow ? 0 : 40;
        Grid.SetColumn(Side, narrow ? 0 : 1);
        Grid.SetRow(Side, narrow ? 1 : 0);
    }

    void OpenWebsite(object sender, RoutedEventArgs e) => Ui.OpenLink(Details?.Homepage ?? "");
    void OpenNotes(object sender, RoutedEventArgs e) => Ui.OpenLink(Details?.ReleaseNotesUrl ?? "");
}
