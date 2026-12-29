using AppShelf.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace AppShelf.Controls;

public enum RowMode { Installed, Update, Ignored }

public sealed partial class AppRow : UserControl
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(nameof(Item), typeof(AppItem), typeof(AppRow),
        new(null, (d, _) => { var r = (AppRow)d; r.Bindings.Update(); r.Watch(); }));
    public AppItem? Item { get => (AppItem?)GetValue(ItemProperty); set => SetValue(ItemProperty, value); }

    RowMode _mode;
    AppItem? _watched;
    public RowMode Mode { get => _mode; set { _mode = value; Arrange(); } }

    public AppRow()
    {
        InitializeComponent();
        Unloaded += (_, _) => { Bindings.StopTracking(); if (_watched is not null) _watched.PropertyChanged -= OnItem; _watched = null; };
        Loaded += (_, _) => { Bindings.Update(); Watch(); };
    }

    void Watch()
    {
        if (_watched is not null) _watched.PropertyChanged -= OnItem;
        _watched = Item;
        if (_watched is not null) _watched.PropertyChanged += OnItem;
        Arrange();
    }

    void OnItem(object? s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppItem.IsWorking) or nameof(AppItem.HasUpdate)) Arrange();
    }

    void Arrange()
    {
        bool working = Item?.IsWorking == true;
        // On the Installed page "Installed" says nothing new, so the button shows only for updates and progress.
        Main.Visibility = Ui.VisibleIf(_mode switch { RowMode.Installed => working || Item?.HasUpdate == true, RowMode.Ignored => working, _ => true });
        Remove.Visibility = Ui.VisibleIf(_mode == RowMode.Installed && !working);
        Hide.Visibility = Ui.VisibleIf(_mode is RowMode.Update or RowMode.Ignored && !working);
        Hide.Content = _mode == RowMode.Ignored ? "Show again" : "Ignore";
        AutomationProperties.SetName(Hide, $"{Hide.Content} {Item?.Name}");
    }

    /// <summary>In a narrow window the name matters more than where it came from.</summary>
    void Reflow(object sender, SizeChangedEventArgs e)
    {
        MainColumn.MinWidth = e.NewSize.Width < 700 ? 0 : 92; // keeps versions in line whether or not a row has a button
        SourceColumn.Width = new(e.NewSize.Width < 860 ? 0 : 130);
        VersionColumn.Width = new(e.NewSize.Width < 700 ? 130 : 230);
    }

    void ToggleIgnored(object sender, RoutedEventArgs e) { if (Item is { } i) App.Services.Library.SetIgnored(i, _mode == RowMode.Update); }
}
