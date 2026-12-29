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
    string _finished = "";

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
        if (e.NavigationMode == NavigationMode.Back && query == _finished) return; // back from an app: the same results, at the same place
        _finished = "";
        _all = [];
        Shown = [];
        SourceBox.ItemsSource = null;
        SourceBox.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
        Problem = "";
        var search = _search = new();
        Title = $"Results for “{query}”";
        Status = "Searching";
        IsSearching = true;
        try { await App.Services.Library.SearchAsync(query, Show, search.Token); _finished = query; }
        catch (OperationCanceledException) { /* the user moved on */ }
        finally { if (_search == search) IsSearching = false; }
    }

    void Show(List<AppItem> apps, string problem, bool done)
    {
        _all = apps;
        Problem = problem;
        int count = _all.Count(a => !IsRepeat(a));
        IsSearching = !done && count == 0;
        Status = !done ? $"{count} found so far" : count > 0 ? $"{count} found" : problem.Length > 0 ? "" : "Nothing found. Check the spelling, or try the publisher's name.";

        // Keeps the chosen source while more results arrive.
        var chosen = (SourceBox.SelectedItem as SourceChoice)?.Name;
        var choices = _all.GroupBy(a => a.SourceName).Select(g => new SourceChoice(g.Key, $"{g.Key} ({g.Count()})")).Prepend(new(null, "All sources")).ToList();
        SourceBox.ItemsSource = choices;
        SourceBox.SelectedItem = choices.Find(c => c.Name == chosen) ?? choices[0];
        SourceBox.Visibility = Ui.VisibleIf(choices.Count > 2);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => _search?.Cancel();

    sealed record SourceChoice(string? Name, string Label) { public override string ToString() => Label; }

    void ChangeSource(object sender, SelectionChangedEventArgs e) =>
        Shown = SourceBox.SelectedItem is not SourceChoice choice ? Shown : choice.Name is { } name ? _all.Where(a => a.SourceName == name).ToList() : _all.Where(a => !IsRepeat(a)).ToList();

    /// <summary>Some managers share a catalogue. With all sources shown, list each package once, under the first of them.</summary>
    bool IsRepeat(AppItem a) => (a.Package.Provider switch { "bun" => "npm", "uv" => "pip", "powershell" => "pwsh", _ => null }) is { } first
        && _all.Any(o => o.Package.Provider == first && o.Package.Id.Equals(a.Package.Id, StringComparison.OrdinalIgnoreCase));
}
