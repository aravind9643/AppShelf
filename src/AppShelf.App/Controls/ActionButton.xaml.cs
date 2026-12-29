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
    public bool Prominent { set { if (value) Install.Style = Update.Style = (Style)Application.Current.Resources["AccentButtonStyle"]; } }
    /// <summary>Which edge the button keeps to. Shelves and details read from the left, lists from the right.</summary>
    public HorizontalAlignment Edge { set => Install.HorizontalAlignment = Update.HorizontalAlignment = Done.HorizontalAlignment = Busy.HorizontalAlignment = value; }
    public double BusyWidth { set => Busy.Width = value; }

    public ActionButton()
    {
        InitializeComponent();
        Edge = HorizontalAlignment.Right;
        Unloaded += (_, _) => Bindings.StopTracking();
        Loaded += (_, _) => Bindings.Update();
    }
}
