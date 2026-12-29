using AppShelf.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace AppShelf.Pages;

public sealed partial class UpdatesPage : Page
{
    public LibraryViewModel Library { get; } = App.Services.Library;
    public UpdatesPage() => InitializeComponent();
    public Microsoft.UI.Xaml.Visibility IfAny(IReadOnlyList<AppItem> items) => Ui.VisibleIf(items.Count > 0);
    public string IgnoredTitle(IReadOnlyList<AppItem> items) => $"Ignored updates ({items.Count})";
    void Open(object sender, ItemClickEventArgs e) => App.Window.ShowDetails((AppItem)e.ClickedItem);
}
