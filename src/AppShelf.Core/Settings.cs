using System.Text.Json;

namespace AppShelf.Core;

public sealed class AppSettings
{
    public string Theme { get; set; } = "System";
    public bool CheckForUpdates { get; set; } = true;
    public DateTime LastUpdateCheck { get; set; }
    /// <summary>Off by default: the Store has its own terms and receives the PC's region.</summary>
    public bool IncludeStore { get; set; }
    /// <summary>Ids of package managers that are turned off. New ones start on, and do nothing unless installed.</summary>
    public HashSet<string> Disabled { get; set; } = [];
    // Version 1.0 saved these two. They are only read, so that its choices carry over.
    public bool UseNpm { set { if (!value) Disabled.Add("npm"); } }
    public bool UsePip { set { if (!value) Disabled.Add("pip"); } }
    public bool WebArtwork { get; set; } = true;
    public bool Interactive { get; set; }
    /// <summary>Keys of apps whose updates are hidden.</summary>
    public HashSet<string> Ignored { get; set; } = [];
}

public sealed class SettingsStore(string folder)
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppShelf");
    string File_ => Path.Combine(folder, "settings.json");

    public AppSettings Load()
    {
        try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(File_)) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    /// <summary>Written to a second file first, so a crash cannot leave half a file.</summary>
    public void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(File_ + ".new", JsonSerializer.Serialize(settings, Options));
            File.Move(File_ + ".new", File_, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* settings still apply until the app closes */ }
    }
}
