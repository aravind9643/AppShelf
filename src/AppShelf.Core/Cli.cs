using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace AppShelf.Core;

public sealed record CliResult(int ExitCode, string Output, string Error);

public static partial class Cli
{
    // Batch files re-read their arguments, so a name is only passed on if it cannot be anything but a name.
    [GeneratedRegex(@"^(@[a-z0-9~][a-z0-9._~-]*/)?[a-z0-9~][a-z0-9._~-]*$", RegexOptions.IgnoreCase)] private static partial Regex SafeName();
    public static string Checked(string name) => SafeName().IsMatch(name) ? name : throw new PackageException($"\"{name}\" is not a valid package name.");

    /// <summary>Looks on PATH only, never in the current folder.</summary>
    public static string? Find(params string[] names)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            foreach (var name in names)
            {
                if (!Path.IsPathFullyQualified(dir)) continue;
                var file = Path.Combine(dir, name);
                if (File.Exists(file)) return file;
            }
        return null;
    }

    /// <summary>Turns a PATH-style folder and names into the first file that exists.</summary>
    public static string? FirstIn(string? folder, params string[] names) =>
        string.IsNullOrEmpty(folder) || !Path.IsPathFullyQualified(folder) ? null : names.Select(n => Path.Combine(folder, n)).FirstOrDefault(File.Exists);

    /// <summary>Asks Windows for administrator rights. Its output cannot be read, and it cannot be stopped from here.</summary>
    public static async Task<int> RunElevatedAsync(string exe, IEnumerable<string> args)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
        foreach (var a in args) info.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(info) ?? throw new PackageException($"Could not start {Path.GetFileName(exe)}.");
            await p.WaitForExitAsync();
            return p.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { throw new PackageException("Permission was not given in the Windows prompt.", e); }
    }

    public static async Task<CliResult> RunAsync(string exe, IEnumerable<string> args, TimeSpan timeout, CancellationToken ct)
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = Path.GetTempPath()
        };
        foreach (var a in args) info.ArgumentList.Add(a);
        info.Environment["PYTHONIOENCODING"] = "utf-8";
        info.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        info.Environment["DOTNET_NOLOGO"] = "1";
        info.Environment["NO_COLOR"] = "1";
        // Each PowerShell edition builds its own; one inherited from the other edition breaks its modules.
        if (Path.GetFileNameWithoutExtension(exe).ToLowerInvariant() is "powershell" or "pwsh") info.Environment.Remove("PSModulePath");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        using var p = Process.Start(info) ?? throw new PackageException($"Could not start {Path.GetFileName(exe)}.");
        p.StandardInput.Close();
        try
        {
            var output = p.StandardOutput.ReadToEndAsync(limit.Token);
            var error = p.StandardError.ReadToEndAsync(limit.Token);
            await p.WaitForExitAsync(limit.Token);
            return new(p.ExitCode, await output, await error);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { /* it just ended */ }
            ct.ThrowIfCancellationRequested();
            throw new PackageException($"{Path.GetFileNameWithoutExtension(exe)} took too long and was stopped.");
        }
    }
}
