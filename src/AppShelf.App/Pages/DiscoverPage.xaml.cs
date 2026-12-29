using AppShelf.Core;
using AppShelf.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AppShelf.Pages;

[ObservableObject]
public sealed partial class DiscoverPage : Page
{
    static int _spotlight = DateTime.Now.DayOfYear % Collections.Spotlight.Count, _collection;
    public LibraryViewModel Library { get; } = App.Services.Library;
    [ObservableProperty] public partial AppItem Spotlight { get; set; }
    [ObservableProperty] public partial IReadOnlyList<AppItem> Picks { get; set; } = [];

    public DiscoverPage()
    {
        Spotlight = SpotlightItem();
        InitializeComponent();
        Pager.NumberOfPages = Collections.Spotlight.Count;
        Pager.SelectedPageIndex = _spotlight;
        int selected = _collection;
        foreach (var c in Collections.All) Tabs.Items.Add(new SelectorBarItem { Text = c.Title });
        Tabs.SelectedItem = Tabs.Items[selected];
    }

    /// <summary>A separate copy, because the banner's longer description must not replace the short one on the card.</summary>
    static AppItem SpotlightItem() => App.Services.Library.GetSpotlight(Collections.Spotlight[_spotlight].ToPackage());

    void ChangeSpotlight(PipsPager sender, PipsPagerSelectedIndexChangedEventArgs e)
    {
        if (sender.SelectedPageIndex < 0) return;
        _spotlight = sender.SelectedPageIndex;
        Spotlight = SpotlightItem();
    }

    void ChangeCollection(SelectorBar sender, SelectorBarSelectionChangedEventArgs e)
    {
        _collection = Math.Max(0, sender.Items.IndexOf(sender.SelectedItem));
        Picks = Collections.All[_collection].Picks.Select(p => Library.Get(p.ToPackage())).ToList();
    }

    /// <summary>In a narrow window the update card moves below the banner.</summary>
    void Reflow(object sender, SizeChangedEventArgs e)
    {
        bool narrow = e.NewSize.Width < 820;
        SideColumn.Width = new(narrow ? 0 : 300);
        Top.ColumnSpacing = narrow ? 0 : 16;
        Grid.SetColumn(UpdateCard, narrow ? 0 : 1);
        Grid.SetRow(UpdateCard, narrow ? 1 : 0);
    }

    void OpenAll(object sender, RoutedEventArgs e) => App.Window.GoTo("all");
    void OpenUpdates(object sender, RoutedEventArgs e) => App.Window.GoTo(Library.HasUpdates ? "updates" : "installed");
}
