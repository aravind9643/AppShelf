using AppShelf.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace AppShelf.Controls;

/// <summary>An app standing on a shelf. The tiles touch, so together their boards make one shelf.</summary>
public sealed partial class ShelfTile : UserControl
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(nameof(Item), typeof(AppItem), typeof(ShelfTile),
        new(null, (d, _) => ((ShelfTile)d).Bindings.Update()));
    public AppItem? Item { get => (AppItem?)GetValue(ItemProperty); set => SetValue(ItemProperty, value); }
    static readonly Windows.UI.ViewManagement.UISettings System = new();

    public ShelfTile()
    {
        InitializeComponent();
        Icon.TranslationTransition = new() { Duration = TimeSpan.FromMilliseconds(150) };
        Unloaded += (_, _) => Bindings.StopTracking();
        Loaded += (_, _) => Bindings.Update();
    }

    void Lift(object sender, PointerRoutedEventArgs e) { if (System.AnimationsEnabled) Icon.Translation = new(0, -6, 0); }
    void Lower(object sender, PointerRoutedEventArgs e) => Icon.Translation = default;
}
