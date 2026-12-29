using AppShelf.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace AppShelf.Pages;

public sealed partial class ActivityPage : Page
{
    public LibraryViewModel Library { get; } = App.Services.Library;
    public ActivityPage() => InitializeComponent();
    public Microsoft.UI.Xaml.Visibility IfNone(int count) => Ui.VisibleIf(count == 0);
}
