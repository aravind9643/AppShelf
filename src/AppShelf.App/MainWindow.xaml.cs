using AppShelf.Pages;
using AppShelf.ViewModels;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;

namespace AppShelf;

public sealed partial class MainWindow : Window
{
    static readonly Dictionary<string, Type> Sections = new()
    {
        ["discover"] = typeof(DiscoverPage), ["all"] = typeof(AllAppsPage), ["updates"] = typeof(UpdatesPage), ["installed"] = typeof(InstalledPage), ["activity"] = typeof(ActivityPage), ["settings"] = typeof(SettingsPage)
    };

    public LibraryViewModel Library { get; } = App.Services.Library;
    public UpdateViewModel Updates { get; } = App.Services.UpdateVm;
    public ElementTheme Theme => RootGrid.RequestedTheme;
    public Visibility Active(int n) => Ui.VisibleIf(n > 0);

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppShelf.ico"));
        double scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        AppWindow.Resize(new((int)(1320 * scale), (int)(860 * scale)));
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.PreferredMinimumWidth = (int)(680 * scale);
            p.PreferredMinimumHeight = (int)(520 * scale);
        }
        // --page and --theme are for checking a screen without clicking there or changing the saved settings.
        var args = Environment.GetCommandLineArgs();
        string Option(string name) => Array.IndexOf(args, name) is > 0 and var i && i + 1 < args.Length ? args[i + 1] : "";
        ApplyTheme(Option("--theme") is { Length: > 0 } theme ? theme : App.Services.Settings.Theme);
        GoTo(Sections.ContainsKey(Option("--page")) ? Option("--page") : "discover");
        _ = Library.RefreshCommand.ExecuteAsync(null);
        _ = Library.LoadArtworkAsync();
        _ = Updates.StartAsync();
    }

    [System.Runtime.InteropServices.DllImport("user32")]
    static extern uint GetDpiForWindow(nint hwnd);

    public void ApplyTheme(string theme)
    {
        RootGrid.RequestedTheme = theme switch { "Light" => ElementTheme.Light, "Dark" => ElementTheme.Dark, _ => ElementTheme.Default };
        AppWindow.TitleBar.PreferredTheme = theme switch { "Light" => TitleBarTheme.Light, "Dark" => TitleBarTheme.Dark, _ => TitleBarTheme.UseDefaultAppMode };
    }

    public void GoTo(string tag) { if (PageFrame.CurrentSourcePageType != Sections[tag]) PageFrame.Navigate(Sections[tag]); }
    public void Browse(string collection) => PageFrame.Navigate(typeof(CollectionPage), collection);
    public void ShowDetails(AppItem item) => PageFrame.Navigate(typeof(DetailsPage), item);

    void Navigate(NavigationView sender, NavigationViewItemInvokedEventArgs e) => GoTo(e.IsSettingsInvoked ? "settings" : (string)e.InvokedItemContainer.Tag);

    /// <summary>Keeps the sidebar in step with the page, including after Back.</summary>
    void OnNavigated(object sender, NavigationEventArgs e)
    {
        AppTitleBar.IsBackButtonEnabled = PageFrame.CanGoBack;
        var tag = Sections.FirstOrDefault(s => s.Value == e.SourcePageType).Key;
        // An app or a category keeps the section it was opened from.
        if (tag is not null || e.SourcePageType == typeof(SearchPage)) Nav.SelectedItem = tag == "settings" ? Nav.SettingsItem : Nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => (string)i.Tag == tag);
        if (e.SourcePageType == typeof(SearchPage)) SearchBox.Text = (string)e.Parameter;
        else if (tag is not null) SearchBox.Text = "";
    }

    void Search(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs e)
    {
        var query = e.QueryText.Trim();
        if (query.Length > 0) PageFrame.Navigate(typeof(SearchPage), query);
    }

    /// <summary>The title bar cuts off a box that does not fit between its buttons.</summary>
    void FitSearch(object sender, SizeChangedEventArgs e) => SearchBox.Width = Math.Clamp(e.NewSize.Width - 500, 160, 480);

    void Back() { if (PageFrame.CanGoBack) PageFrame.GoBack(); }
    void GoBack(TitleBar sender, object args) => Back();
    void BackKey(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs e) { Back(); e.Handled = true; }
    void FocusSearch(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs e) { SearchBox.Focus(FocusState.Keyboard); e.Handled = true; }
    void RefreshAll(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs e) { Library.RefreshCommand.Execute(null); e.Handled = true; }
    void TogglePane(TitleBar sender, object args) => Nav.IsPaneOpen = !Nav.IsPaneOpen;
}
