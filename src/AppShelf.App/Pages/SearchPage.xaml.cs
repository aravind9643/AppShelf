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
            Status = _all.Count > 0 ? $"{_all.Count(a => !IsRepeat(a))} found" : problem.Length > 0 ? "" : "Nothing found. Check the spelling, or try the publisher's name.";
            var sources = _all.GroupBy(a => a.SourceName).Select(g => new SourceChoice(g.Key, $"{g.Key} ({g.Count()})")).ToList();
            SourceBox.ItemsSource = sources.Prepend(new(null, "All sources")).ToList();
            SourceBox.SelectedIndex = 0;
            SourceBox.Visibility = Ui.VisibleIf(sources.Count > 1);
        }
        catch (OperationCanceledException) { /* the user moved on */ }
        finally { IsSearching = false; }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => _search?.Cancel();

    sealed record SourceChoice(string? Name, string Label) { public override string ToString() => Label; }

    void ChangeSource(object sender, SelectionChangedEventArgs e) =>
        Shown = SourceBox.SelectedItem is SourceChoice { Name: { } name } ? _all.Where(a => a.SourceName == name).ToList() : _all.Where(a => !IsRepeat(a)).ToList();

    /// <summary>Some managers share a catalogue. With all sources shown, list each package once, under the first of them.</summary>
    bool IsRepeat(AppItem a) => (a.Package.Provider switch { "bun" => "npm", "uv" => "pip", "powershell" => "pwsh", _ => null }) is { } first
        && _all.Any(o => o.Package.Provider == first && o.Package.Id.Equals(a.Package.Id, StringComparison.OrdinalIgnoreCase));

    void Open(object sender, ItemClickEventArgs e) => App.Window.ShowDetails((AppItem)e.ClickedItem);
}
