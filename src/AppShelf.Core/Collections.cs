namespace AppShelf.Core;

public sealed record Pick(string Id, string Name, string Summary)
{
    public AppPackage ToPackage() => new("winget", "winget", Id, Name, Summary);
}

public sealed record AppCollection(string Title, IReadOnlyList<Pick> Picks);

/// <summary>Hand-picked apps for the Discover page. A live test checks that every id still exists.</summary>
public static class Collections
{
    public static IReadOnlyList<Pick> Spotlight { get; } =
    [
        new("Microsoft.PowerToys", "PowerToys", "Window layouts, a quick launcher, a colour picker and more tools for getting around Windows faster."),
        new("BlenderFoundation.Blender", "Blender", "Model, animate, sculpt and render in 3D. Free and open source, from first sketch to finished film."),
        new("OBSProject.OBSStudio", "OBS Studio", "Record your screen or stream live, with scenes, overlays and audio mixing built in."),
        new("Bitwarden.Bitwarden", "Bitwarden", "Keep strong, unique passwords for every account and fill them in on any device.")
    ];

    public static IReadOnlyList<AppCollection> All { get; } =
    [
        new("Essentials",
        [
            new("Mozilla.Firefox", "Firefox", "Private, independent web browser"), new("Google.Chrome", "Google Chrome", "Google's web browser"),
            new("7zip.7zip", "7-Zip", "Open and create archives"), new("VideoLAN.VLC", "VLC media player", "Plays almost any video or audio"),
            new("Microsoft.PowerToys", "PowerToys", "Power-user tools for Windows"), new("voidtools.Everything", "Everything", "Find files by name instantly"),
            new("Bitwarden.Bitwarden", "Bitwarden", "Password manager"), new("Notepad++.Notepad++", "Notepad++", "Fast text and code editor"),
            new("SumatraPDF.SumatraPDF", "Sumatra PDF", "Light PDF and e-book reader")
        ]),
        new("Work",
        [
            new("TheDocumentFoundation.LibreOffice", "LibreOffice", "Documents, sheets and slides"), new("Obsidian.Obsidian", "Obsidian", "Linked notes in plain files"),
            new("Notion.Notion", "Notion", "Notes, docs and projects"), new("SlackTechnologies.Slack", "Slack", "Team messaging"),
            new("Zoom.Zoom", "Zoom", "Video meetings"), new("Mozilla.Thunderbird", "Thunderbird", "Email and calendar"),
            new("ShareX.ShareX", "ShareX", "Screenshots and screen recording"), new("Google.GoogleDrive", "Google Drive", "Cloud files on your PC"),
            new("Joplin.Joplin", "Joplin", "Open source notes with sync")
        ]),
        new("Create",
        [
            new("BlenderFoundation.Blender", "Blender", "3D modelling and animation"), new("OBSProject.OBSStudio", "OBS Studio", "Recording and streaming"),
            new("GIMP.GIMP.3", "GIMP", "Photo editing"), new("KDE.Krita", "Krita", "Digital painting"),
            new("Inkscape.Inkscape", "Inkscape", "Vector drawing"), new("Audacity.Audacity", "Audacity", "Audio recording and editing"),
            new("HandBrake.HandBrake", "HandBrake", "Convert video files"), new("KDE.Kdenlive", "Kdenlive", "Video editing"),
            new("Figma.Figma", "Figma", "Interface design")
        ]),
        new("Develop",
        [
            new("Microsoft.VisualStudioCode", "Visual Studio Code", "Code editor"), new("Git.Git", "Git", "Version control"),
            new("Microsoft.WindowsTerminal", "Windows Terminal", "Tabbed command line"), new("OpenJS.NodeJS.LTS", "Node.js LTS", "JavaScript runtime"),
            new("Docker.DockerDesktop", "Docker Desktop", "Build and run containers"), new("GitHub.GitHubDesktop", "GitHub Desktop", "Git without the command line"),
            new("Postman.Postman", "Postman", "Build and test APIs"), new("DBeaver.DBeaver.Community", "DBeaver", "Browse and edit databases"),
            new("Microsoft.PowerShell", "PowerShell", "Shell and scripting language")
        ]),
        new("Play and chat",
        [
            new("Valve.Steam", "Steam", "PC games"), new("EpicGames.EpicGamesLauncher", "Epic Games", "PC games"),
            new("Discord.Discord", "Discord", "Voice, video and text chat"), new("Spotify.Spotify", "Spotify", "Music and podcasts"),
            new("Telegram.TelegramDesktop", "Telegram", "Messaging"), new("OpenWhisperSystems.Signal", "Signal", "Private messaging"),
            new("Playnite.Playnite", "Playnite", "All your games in one library"), new("GOG.Galaxy", "GOG Galaxy", "PC games"),
            new("XBMCFoundation.Kodi", "Kodi", "Home media centre")
        ])
    ];
}
