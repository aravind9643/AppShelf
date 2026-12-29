using AppShelf.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Controls;

namespace AppShelf.Pages;

[ObservableObject]
public sealed partial class InstalledPage : Page
{
    const string AllSources = "All sources";
    static string _source = AllSources;
    bool _filling;
    public LibraryViewModel Library { get; } = App.Services.Library;
    [ObservableProperty] public partial IReadOnlyList<AppItem> Shown { get; set; } = [];
    [ObservableProperty] public partial string Status { get; set; } = "";

    public InstalledPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { Library.PropertyChanged += OnLibrary; Fill(); };
        Unloaded += (_, _) => Library.PropertyChanged -= OnLibrary;
    }

    void OnLibrary(object? s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LibraryViewModel.Installed) or nameof(LibraryViewModel.IsLoading)) Fill();
    }

    void Fill()
    {
        _filling = true;
        var sources = Library.Installed.Select(i => i.SourceName).Distinct().Order().Prepend(AllSources).ToList();
        SourceBox.ItemsSource = sources;
        SourceBox.SelectedItem = sources.Contains(_source) ? _source : AllSources;
        _filling = false;
        Filter();
    }

    void Filter()
    {
        var text = FilterBox.Text.Trim();
        var source = SourceBox.SelectedItem as string ?? AllSources;
        Shown = Library.Installed.Where(i => (source == AllSources || i.SourceName == source)
            && (i.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase) || i.Package.Id.Contains(text, StringComparison.OrdinalIgnoreCase))).ToList();
        Status = Library.Installed.Count == 0 && Library.IsLoading ? "Loading" : Shown.Count == Library.Installed.Count ? $"{Shown.Count} apps" : Shown.Count == 0 ? "No apps match" : $"{Shown.Count} of {Library.Installed.Count} apps";
    }

    void FilterChanged(object sender, TextChangedEventArgs e) => Filter();
    void SourceChanged(object sender, SelectionChangedEventArgs e) { if (_filling) return; _source = SourceBox.SelectedItem as string ?? AllSources; Filter(); }
    void Open(object sender, ItemClickEventArgs e) => App.Window.ShowDetails((AppItem)e.ClickedItem);
}
