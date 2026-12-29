using AppShelf.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AppShelf.Controls;

/// <summary>A grid of apps with as many equal columns as there is room for. Clicking one opens its page.</summary>
public sealed partial class AppGrid : GridView
{
    const double Narrowest = 330;
    double _fitted;

    public AppGrid()
    {
        SelectionMode = ListViewSelectionMode.None;
        IsItemClickEnabled = true;
        ItemContainerStyle = (Style)Application.Current.Resources["Cell"];
        ItemsPanel = (ItemsPanelTemplate)Application.Current.Resources["CellPanel"];
        Padding = new(0, 0, 0, 24);
        Margin = new(-12, 0, -12, 0); // lines the icons up with the page title
        ItemClick += (_, e) => App.Window.ShowDetails((AppItem)e.ClickedItem);
        SizeChanged += (_, _) => Fit();
    }

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        base.PrepareContainerForItemOverride(element, item);
        Fit();
    }

    void Fit()
    {
        if (ActualWidth <= 0 || ActualWidth == _fitted || ItemsPanelRoot is not ItemsWrapGrid panel) return;
        _fitted = ActualWidth;
        panel.ItemWidth = Math.Floor(ActualWidth / Math.Max(1, Math.Floor(ActualWidth / Narrowest)));
    }
}
