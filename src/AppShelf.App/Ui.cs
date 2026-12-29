using System.ComponentModel;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AppShelf;

public static class Ui
{
    public static Visibility VisibleIf(bool b) => b ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility VisibleIfNot(bool b) => b ? Visibility.Collapsed : Visibility.Visible;
    public static bool HasText(string? s) => !string.IsNullOrWhiteSpace(s);
    public static Visibility VisibleIfText(string? s) => string.IsNullOrWhiteSpace(s) ? Visibility.Collapsed : Visibility.Visible;
    public static bool Not(bool b) => !b;

    public static async Task<bool> ConfirmAsync(string title, string body, string action)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = App.Window.Content.XamlRoot, RequestedTheme = App.Window.Theme,
            Title = title, Content = new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = action, CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    /// <summary>Opens web links only: these addresses come from package authors.</summary>
    public static void OpenLink(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http")) return;
        try { Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true })?.Dispose(); }
        catch (Win32Exception) { }
    }
}
