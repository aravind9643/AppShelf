using AppShelf.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace AppShelf.Controls;

/// <summary>One category on Discover: a row of apps with arrows, and a link to all of them.</summary>
public sealed partial class Shelf : UserControl
{
    public static readonly DependencyProperty CollectionProperty = DependencyProperty.Register(nameof(Collection), typeof(AppCollection), typeof(Shelf),
        new(null, (d, _) => ((Shelf)d).Fill()));
    public AppCollection? Collection { get => (AppCollection?)GetValue(CollectionProperty); set => SetValue(CollectionProperty, value); }

    public Shelf() => InitializeComponent();

    void Fill()
    {
        if (Collection is not { } c) return;
        Heading.Text = c.Title;
        More.Content = $"See all {c.Picks.Count}";
        AutomationProperties.SetName(More, $"See all {c.Picks.Count} in {c.Title}");
        AutomationProperties.SetName(Back, $"Earlier apps in {c.Title}");
        AutomationProperties.SetName(Forward, $"More apps in {c.Title}");
        Tiles.ItemsSource = c.Picks.Select(p => App.Services.Library.Get(p.ToPackage())).ToList();
        Scroller.ScrollTo(0, 0);
    }

    void OnMore(object sender, RoutedEventArgs e) => App.Window.Browse(Collection!.Title);
    void GoBack(object sender, RoutedEventArgs e) => Move(-1);
    void GoForward(object sender, RoutedEventArgs e) => Move(1);
    /// <summary>One screenful of whole tiles.</summary>
    void Move(int way) => Scroller.ScrollBy(way * Math.Max(172, Math.Floor(Scroller.ViewportWidth / 172) * 172), 0);

    void OnView(ScrollView sender, object args) => Arrows();
    void OnSize(object sender, SizeChangedEventArgs e) => Arrows();
    void Arrows()
    {
        Back.IsEnabled = Scroller.HorizontalOffset > 1;
        Forward.IsEnabled = Scroller.HorizontalOffset < Scroller.ScrollableWidth - 1;
    }
}
