using AppShelf.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AppShelf.Controls;

/// <summary>An app in a grid of many: small, and the same height for each.</summary>
public sealed partial class AppCell : UserControl
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(nameof(Item), typeof(AppItem), typeof(AppCell),
        new(null, (d, _) => ((AppCell)d).Bindings.Update()));
    public AppItem? Item { get => (AppItem?)GetValue(ItemProperty); set => SetValue(ItemProperty, value); }
    /// <summary>For results from several package managers at once.</summary>
    public bool ShowSource { set => Origin.Visibility = Ui.VisibleIf(value); }

    public AppCell()
    {
        InitializeComponent();
        Unloaded += (_, _) => Bindings.StopTracking();
        Loaded += (_, _) => Bindings.Update();
    }
}
