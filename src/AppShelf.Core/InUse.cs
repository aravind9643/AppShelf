using System.ComponentModel;
using System.Diagnostics;

namespace AppShelf.Core;

/// <summary>An app's files are in use, so nothing was changed.</summary>
public sealed class InUseException(string message) : PackageException(message);

public sealed record RunningProgram(int ProcessId, string Name, DateTime Started);

/// <summary>
/// Apps without an installer of their own are plain folders that WinGet deletes and writes again. While one of their
/// programs runs, WinGet deletes what it can and then fails. So look first, and leave the app as it was.
/// </summary>
public static class InUse
{
    static readonly string[] Roots =
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WinGet\Packages"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"WinGet\Packages")
    ];

    public static List<RunningProgram> Find(string id, IEnumerable<string>? roots = null)
    {
        var found = new List<RunningProgram>();
        var folders = (roots ?? Roots).Where(Directory.Exists).SelectMany(r => Directory.EnumerateDirectories(r))
            .Where(f => Path.GetFileName(f).StartsWith(id + "_", StringComparison.OrdinalIgnoreCase)).Select(f => f + Path.DirectorySeparatorChar).ToList();
        if (folders.Count == 0) return found;
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                try { if (p.MainModule?.FileName is { } file && folders.Any(f => file.StartsWith(f, StringComparison.OrdinalIgnoreCase))) found.Add(new(p.Id, Path.GetFileName(file), p.StartTime)); }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException) { /* a protected program, or it just ended */ }
            }
        return found;
    }

    public static string Names(IEnumerable<RunningProgram> programs) => string.Join(" and ", programs.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Order());

    public static void Check(string id)
    {
        var running = Find(id);
        if (running.Count > 0) throw new InUseException($"{Names(running)} {(running.Select(r => r.Name).Distinct().Count() == 1 ? "is" : "are")} running, so the files are in use. Nothing was changed.");
    }

    /// <summary>
    /// Closes exactly these programs and whatever they started. Ones with a window are asked first, so they can save.
    /// Call it only after the user has agreed to this list.
    /// </summary>
    public static async Task CloseAsync(IReadOnlyList<RunningProgram> programs, TimeSpan patience)
    {
        foreach (var program in programs)
        {
            try
            {
                using var p = Process.GetProcessById(program.ProcessId);
                if (p.StartTime != program.Started) continue; // Windows gave its number to another program
                if (p.CloseMainWindow() && await EndsAsync(p, patience)) continue;
                if (p.MainWindowHandle != 0) throw new PackageException($"{program.Name} did not close. It may be asking you to save something. Close it yourself, then try again.");
                p.Kill(entireProcessTree: true);
                if (!await EndsAsync(p, TimeSpan.FromSeconds(10))) throw new PackageException($"{program.Name} could not be closed. Close it yourself, then try again.");
            }
            catch (ArgumentException) { /* it has already ended */ }
            catch (InvalidOperationException) when (HasEnded(program)) { }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or AggregateException)
            {
                if (!HasEnded(program)) throw new PackageException($"{program.Name} could not be closed. Close it yourself, then try again.", e);
            }
        }
    }

    static bool HasEnded(RunningProgram program)
    {
        try { using var p = Process.GetProcessById(program.ProcessId); return p.HasExited || p.StartTime != program.Started; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return true; }
        catch (Win32Exception) { return false; }
    }

    static async Task<bool> EndsAsync(Process p, TimeSpan time)
    {
        using var limit = new CancellationTokenSource(time);
        try { await p.WaitForExitAsync(limit.Token); return true; }
        catch (OperationCanceledException) { return false; }
    }
}
