using AppShelf.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AppShelf.Controls;

/// <summary>Install or Update, which turns into progress with a cancel button while it runs.</summary>
public sealed partial class ActionButton : UserControl
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(nameof(Item), typeof(AppItem), typeof(ActionButton),
        new(null, (d, _) => ((ActionButton)d).Bindings.Update()));
    public AppItem? Item { get => (AppItem?)GetValue(ItemProperty); set => SetValue(ItemProperty, value); }
    /// <summary>Set where this is the one main action on the page.</summary>
    public bool Prominent { set { if (value) Primary.Style = (Style)Application.Current.Resources["AccentButtonStyle"]; } }

    public ActionButton()
    {
        InitializeComponent();
        Unloaded += (_, _) => Bindings.StopTracking();
        Loaded += (_, _) => Bindings.Update();
    }
}
