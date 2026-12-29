using AppShelf.Core;
using AppShelf.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AppShelf.Pages;

public sealed partial class SettingsPage : Page
{
    static AppSettings S => App.Services.Settings;
    public UpdateViewModel Updates { get; } = App.Services.UpdateVm;

    public bool IncludeStore { get => S.IncludeStore; set => Set(S.IncludeStore, value, v => S.IncludeStore = v, reload: true); }
    public bool UseNpm { get => S.UseNpm; set => Set(S.UseNpm, value, v => S.UseNpm = v, reload: true); }
    public bool UsePip { get => S.UsePip; set => Set(S.UsePip, value, v => S.UsePip = v, reload: true); }
    public bool Interactive { get => S.Interactive; set => Set(S.Interactive, value, v => S.Interactive = v); }
    public bool WebArtwork
    {
        get => S.WebArtwork;
        set { if (value == S.WebArtwork) return; Set(!value, value, v => S.WebArtwork = v); App.Services.Library.ArtworkSettingChanged(); }
    }

    public SettingsPage()
    {
        InitializeComponent();
        ThemeBox.ItemsSource = new[] { "Use system setting", "Light", "Dark" };
        ThemeBox.SelectedIndex = S.Theme switch { "Light" => 1, "Dark" => 2, _ => 0 };
    }

    static void Set(bool old, bool value, Action<bool> apply, bool reload = false)
    {
        if (old == value) return;
        apply(value);
        App.Services.Save();
        if (reload) App.Services.Library.RefreshCommand.Execute(null);
    }

    void ThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        var theme = ThemeBox.SelectedIndex switch { 1 => "Light", 2 => "Dark", _ => "System" };
        if (theme == S.Theme) return;
        S.Theme = theme;
        App.Services.Save();
        App.Window.ApplyTheme(theme);
    }

    void OpenNotes(object sender, RoutedEventArgs e) => Updates.OpenNotes();
}
