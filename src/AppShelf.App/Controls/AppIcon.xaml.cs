using System.ComponentModel;
using AppShelf.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace AppShelf.Controls;

/// <summary>The app's icon, or its first letter on a colour until (or unless) the picture loads.</summary>
public sealed partial class AppIcon : UserControl
{
    static readonly Windows.UI.Color[] Colors = [Rgb(0x2F6690), Rgb(0x7A4E9E), Rgb(0x9C4A3C), Rgb(0x2E7D5B), Rgb(0x8A5A14), Rgb(0x4A5BB0), Rgb(0x9B3D6B), Rgb(0x3D6E78)];
    static Windows.UI.Color Rgb(int c) => Windows.UI.Color.FromArgb(255, (byte)(c >> 16), (byte)(c >> 8), (byte)c);

    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(nameof(Item), typeof(AppItem), typeof(AppIcon),
        new(null, (d, e) => ((AppIcon)d).Changed((AppItem?)e.OldValue)));
    public AppItem? Item { get => (AppItem?)GetValue(ItemProperty); set => SetValue(ItemProperty, value); }
    /// <summary>On a shelf, a wide picture sits at the bottom of its square instead of floating in the middle.</summary>
    public bool Standing { set => Picture.VerticalAlignment = value ? VerticalAlignment.Bottom : VerticalAlignment.Stretch; }
    string? _shown;

    public AppIcon()
    {
        InitializeComponent();
        // Items outlive pages, so listen only while on screen.
        Loaded += (_, _) => { if (Item is { } i) { i.PropertyChanged -= OnItem; i.PropertyChanged += OnItem; Render(); } };
        Unloaded += (_, _) => { if (Item is { } i) i.PropertyChanged -= OnItem; };
        SizeChanged += (_, e) => { Letter.FontSize = Math.Max(8, e.NewSize.Height * 0.45); Tile.CornerRadius = new(e.NewSize.Height * 0.2); };
        Picture.ImageOpened += (_, _) => Tile.Visibility = Visibility.Collapsed;
        Picture.ImageFailed += (_, _) => { Picture.Visibility = Visibility.Collapsed; Tile.Visibility = Visibility.Visible; };
    }

    void Changed(AppItem? old)
    {
        if (old is not null) old.PropertyChanged -= OnItem;
        if (Item is not null && IsLoaded) Item.PropertyChanged += OnItem;
        Render();
    }

    void OnItem(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName == nameof(AppItem.Artwork)) Render(); }

    void Render()
    {
        if (Item is null) return;
        var name = Item.Name.TrimStart('@', '.', ' ');
        Letter.Text = name.Length > 0 ? char.ToUpperInvariant(name[0]).ToString() : "?";
        Tile.Background = new SolidColorBrush(Colors[Item.Package.Id.Sum(c => c) % Colors.Length]);
        var url = Item.Artwork?.Icon;
        if (url == _shown && url is not null) return;
        _shown = url;
        Tile.Visibility = Visibility.Visible;
        Picture.Visibility = Ui.VisibleIf(url is not null);
        Picture.Source = url is null ? null : url.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ? new SvgImageSource(new(url)) : new BitmapImage(new(url)) { DecodePixelHeight = 192 };
    }
}
