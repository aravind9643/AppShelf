using System.ComponentModel;
using System.Diagnostics;

namespace AppShelf.Core;

/// <summary>
/// Apps without an installer of their own are plain folders that WinGet deletes and writes again. While one of their
/// programs runs, WinGet deletes what it can and then fails. So look first, and leave the app as it was.
/// </summary>
static class InUse
{
    static readonly string[] Roots =
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WinGet\Packages"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"WinGet\Packages")
    ];

    public static string? Problem(string id, IEnumerable<string>? roots = null)
    {
        var folders = (roots ?? Roots).Where(Directory.Exists).SelectMany(r => Directory.EnumerateDirectories(r))
            .Where(f => Path.GetFileName(f).StartsWith(id + "_", StringComparison.OrdinalIgnoreCase)).Select(f => f + Path.DirectorySeparatorChar).ToList();
        if (folders.Count == 0) return null;

        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                try { if (p.MainModule?.FileName is { } file && folders.Any(f => file.StartsWith(f, StringComparison.OrdinalIgnoreCase))) names.Add(Path.GetFileName(file)); }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException) { /* a protected program, or it just ended */ }
            }
        return names.Count == 0 ? null
            : $"{string.Join(" and ", names)} {(names.Count == 1 ? "is" : "are")} running, so the files are in use. Close {(names.Count == 1 ? "it" : "them")}, then try again. Look in open terminals and editors too.";
    }
}
