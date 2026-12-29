using AppShelf.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace AppShelf.Pages;

[ObservableObject]
public sealed partial class SearchPage : Page
{
    CancellationTokenSource? _search;
    List<AppItem> _all = [];

    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Status { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasProblem))] public partial string Problem { get; set; } = "";
    [ObservableProperty] public partial bool IsSearching { get; set; }
    [ObservableProperty] public partial IReadOnlyList<AppItem> Shown { get; set; } = [];
    public bool HasProblem => Problem.Length > 0;

    public SearchPage() => InitializeComponent();

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        var query = (string)e.Parameter;
        var search = _search = new();
        Title = $"Results for “{query}”";
        Status = "Searching";
        IsSearching = true;
        try
        {
            (_all, var problem) = await App.Services.Library.SearchAsync(query, search.Token);
            Problem = problem;
            Status = _all.Count > 0 ? $"{_all.Count} found" : problem.Length > 0 ? "" : "Nothing found. Check the spelling, or try the publisher's name.";
            foreach (var source in _all.Select(a => a.SourceName).Distinct().ToList() is { Count: > 1 } many ? many.Prepend("All") : [])
                Tabs.Items.Add(new SelectorBarItem { Text = source });
            if (Tabs.Items.Count > 0) Tabs.SelectedItem = Tabs.Items[0]; else Shown = _all;
        }
        catch (OperationCanceledException) { /* the user moved on */ }
        finally { IsSearching = false; }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => _search?.Cancel();

    void ChangeSource(SelectorBar sender, SelectorBarSelectionChangedEventArgs e) =>
        Shown = sender.SelectedItem is { Text: not "All" } s ? _all.Where(a => a.SourceName == s.Text).ToList() : _all;

    void Open(object sender, ItemClickEventArgs e) => App.Window.ShowDetails((AppItem)e.ClickedItem);
}
