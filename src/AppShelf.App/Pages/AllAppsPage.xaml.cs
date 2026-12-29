using AppShelf.Core;
using AppShelf.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AppShelf.Pages;

/// <summary>The whole WinGet catalogue. The filter and letter are kept, so Back from an app returns to the same list.</summary>
[ObservableObject]
public sealed partial class AllAppsPage : Page
{
    const string AnyLetter = "All", Other = "0-9";
    static string _filter = "", _letter = AnyLetter;
    readonly DispatcherQueueTimer _typing;
    IReadOnlyList<AppItem> _all = [];

    [ObservableProperty] public partial IReadOnlyList<AppItem> Shown { get; set; } = [];
    [ObservableProperty] public partial string Status { get; set; } = "";
    [ObservableProperty] public partial string Problem { get; set; } = "";
    [ObservableProperty] public partial bool IsLoading { get; set; }

    public AllAppsPage()
    {
        InitializeComponent();
        _typing = DispatcherQueue.CreateTimer();
        _typing.Interval = TimeSpan.FromMilliseconds(200);
        _typing.IsRepeating = false;
        _typing.Tick += (_, _) => Filter();
        var letter = _letter;
        foreach (var l in Enumerable.Range('A', 26).Select(c => ((char)c).ToString()).Prepend(AnyLetter).Append(Other)) Letters.Items.Add(new SelectorBarItem { Text = l });
        Letters.SelectedItem = Letters.Items.First(i => i.Text == letter);
        FilterBox.Text = _filter;
        Load();
    }

    async void Load()
    {
        Problem = "";
        Status = "Loading the catalogue";
        IsLoading = true;
        try { _all = await App.Services.Library.CatalogueAsync(); Filter(); }
        catch (PackageException e) { Problem = e.Message; Status = ""; }
        finally { IsLoading = false; }
    }

    void Filter()
    {
        if (_all.Count == 0) return;
        bool Letter(string name) => _letter == AnyLetter || (_letter == Other ? name.Length == 0 || !char.IsAsciiLetter(name[0]) : name.StartsWith(_letter, StringComparison.OrdinalIgnoreCase));
        var text = _filter.Trim();
        Shown = _all.Where(a => Letter(a.Name) && (text.Length == 0 || a.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase) || a.Package.Id.Contains(text, StringComparison.OrdinalIgnoreCase))).ToList();
        Status = Shown.Count == _all.Count ? $"{_all.Count:N0} apps from WinGet" : Shown.Count == 0 ? "No apps match" : $"{Shown.Count:N0} of {_all.Count:N0} apps";
    }

    void FilterChanged(object sender, TextChangedEventArgs e) { _filter = FilterBox.Text; _typing.Start(); }
    void LetterChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs e) { _letter = sender.SelectedItem?.Text ?? AnyLetter; Filter(); }
    void Retry(object sender, RoutedEventArgs e) => Load();
}
