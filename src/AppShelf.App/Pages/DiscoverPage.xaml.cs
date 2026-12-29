using System.Numerics;
using AppShelf.Controls;
using AppShelf.Core;
using AppShelf.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace AppShelf.Pages;

[ObservableObject]
public sealed partial class DiscoverPage : Page
{
    const float IconSize = 104, Resting = 0.6f;
    static int _spotlight = DateTime.Now.DayOfYear % Collections.Spotlight.Count;
    public LibraryViewModel Library { get; } = App.Services.Library;
    public IReadOnlyList<AppCollection> Shelves { get; } = Collections.All;
    /// <summary>Separate copies, because the banner's longer descriptions must not replace the short ones on the shelves.</summary>
    readonly List<AppItem> _featured = Collections.Spotlight.Select(p => App.Services.Library.GetSpotlight(p.ToPackage())).ToList();
    [ObservableProperty] public partial AppItem Spotlight { get; set; }

    public DiscoverPage()
    {
        Spotlight = _featured[_spotlight];
        InitializeComponent();
        bool animate = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
        foreach (var (item, i) in _featured.Select((f, i) => (f, i)))
        {
            var button = new Button
            {
                Content = new AppIcon { Item = item, Standing = true, Width = IconSize, Height = IconSize }, Style = (Style)Application.Current.Resources["Bare"],
                Padding = new(0), BorderThickness = new(0), Margin = new(i == 0 ? 0 : -12, 0, 0, 0), CenterPoint = new(IconSize / 2, IconSize, 0)
            };
            if (animate) button.ScaleTransition = new() { Duration = TimeSpan.FromMilliseconds(200) };
            button.Click += (_, _) => Select(i);
            Featured.Children.Add(button);
        }
        Select(_spotlight);
    }

    /// <summary>The chosen app stands taller than the others.</summary>
    void Select(int index)
    {
        _spotlight = index;
        Spotlight = _featured[index];
        for (int i = 0; i < _featured.Count; i++)
        {
            var button = (Button)Featured.Children[i];
            button.Scale = i == index ? Vector3.One : new(Resting, Resting, 1);
            AutomationProperties.SetName(button, i == index ? $"{_featured[i].Name}, shown" : $"Show {_featured[i].Name}");
        }
    }

    /// <summary>In a narrow window the featured apps move below the text.</summary>
    void Reflow(object sender, SizeChangedEventArgs e)
    {
        bool narrow = e.NewSize.Width < 880;
        Hero.RowSpacing = narrow ? 28 : 0;
        Hero.ColumnSpacing = narrow ? 0 : 40;
        Grid.SetColumn(Showcase, narrow ? 0 : 1);
        Grid.SetRow(Showcase, narrow ? 1 : 0);
    }

    public string ListLabel(bool updates) => updates ? "View updates" : "View installed";
    void OpenAll(object sender, RoutedEventArgs e) => App.Window.GoTo("all");
    void OpenUpdates(object sender, RoutedEventArgs e) => App.Window.GoTo(Library.HasUpdates ? "updates" : "installed");
}
