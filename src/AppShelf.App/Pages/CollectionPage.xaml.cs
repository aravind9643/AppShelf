using AppShelf.Core;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace AppShelf.Pages;

/// <summary>Every app in one Discover category.</summary>
public sealed partial class CollectionPage : Page
{
    static string _last = "";

    public CollectionPage()
    {
        InitializeComponent();
        Picker.ItemsSource = Collections.All.Select(c => c.Title).ToList();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e) => Picker.SelectedItem = e.NavigationMode == NavigationMode.Back ? _last : (string)e.Parameter;

    void Change(object sender, SelectionChangedEventArgs e)
    {
        if (Collections.All.FirstOrDefault(c => c.Title == Picker.SelectedItem as string) is not { } collection) return;
        _last = Heading.Text = collection.Title;
        Count.Text = $"{collection.Picks.Count} hand-picked apps";
        Apps.ItemsSource = collection.Picks.Select(p => App.Services.Library.Get(p.ToPackage())).ToList();
    }
}
