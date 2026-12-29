using System.Text.Json;
using System.Text.RegularExpressions;

namespace AppShelf.Core;

public sealed record Artwork(string? Icon, IReadOnlyList<string> Screenshots);

/// <summary>
/// Looks up icons and screenshots in the public list the UniGetUI project maintains (MIT licence).
/// The whole list is downloaded, so the server never learns which apps are looked up.
/// </summary>
public sealed partial class ArtworkService(HttpClient http, string folder)
{
    const string Url = "https://raw.githubusercontent.com/Devolutions/UniGetUI/main/WebBasedData/screenshot-database-v2.json";
    Dictionary<string, Artwork> _all = [];
    string CacheFile => Path.Combine(folder, "artwork.json");
    public bool IsLoaded => _all.Count > 0;

    // Wikimedia serves only a few fixed widths and refuses the odd sizes in the list; 250 is one it accepts.
    [GeneratedRegex(@"(?<=^https://upload\.wikimedia\.org/.*/thumb/.*/(?:lang[\w-]+?-)?)\d+(?=px-[^/]+$)")] private static partial Regex WikimediaWidth();
    [GeneratedRegex("[ _.]+")] private static partial Regex Separators();

    /// <summary>Uses the saved copy for a week. If the download fails, an old copy is better than none.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (IsLoaded) return;
        var file = new FileInfo(CacheFile);
        if (!file.Exists || DateTime.UtcNow - file.LastWriteTimeUtc > TimeSpan.FromDays(7))
        {
            try
            {
                var json = await http.GetStringAsync(Url, ct);
                _all = await Task.Run(() => Parse(json), ct);
                Directory.CreateDirectory(folder);
                await File.WriteAllTextAsync(CacheFile, json, ct);
                return;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException) { }
        }
        if (IsLoaded || !File.Exists(CacheFile)) return;
        try { _all = await Task.Run(() => Parse(File.ReadAllText(CacheFile)), ct); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException) { }
    }

    internal static Dictionary<string, Artwork> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var all = new Dictionary<string, Artwork>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in doc.RootElement.GetProperty("icons_and_screenshots").EnumerateObject())
        {
            var icon = e.Value.GetProperty("icon").GetString();
            all[e.Name] = new(IsHttps(icon) ? WikimediaWidth().Replace(icon!, "250") : null, e.Value.GetProperty("images").EnumerateArray().Select(i => i.GetString()).OfType<string>().Where(IsHttps).Select(i => WikimediaWidth().Replace(i, "960")).ToList());
        }
        return all;
    }

    static bool IsHttps(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https";

    public Artwork? Find(string provider, string id)
    {
        // The list's short names mean desktop apps, so a developer package with the same name must not get the icon.
        if (provider == "scoop") return _all.GetValueOrDefault(id[(id.IndexOf('/') + 1)..]);
        if (provider == "choco") return _all.GetValueOrDefault(id) ?? _all.GetValueOrDefault(id.Replace(".install", "").Replace(".portable", ""));
        if (provider != "winget") return null;
        if (_all.TryGetValue($"Winget.{id}", out var exact) && exact.Icon is not null) return exact;
        int dot = id.IndexOf('.');
        return dot > 0 && _all.TryGetValue(Separators().Replace(id[(dot + 1)..], "-"), out var a) ? a
            : _all.GetValueOrDefault(id.Replace(".", "")); // for names such as GOG.Galaxy, listed as goggalaxy
    }
}
