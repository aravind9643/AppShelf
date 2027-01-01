using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace AppShelf.Core;

public sealed record UpdateInfo(Version Version, string Url, long Size, string Sha256, string Page);

/// <summary>
/// Finds and downloads new versions from this project's GitHub releases. Nothing about the user or PC is sent.
/// A download is kept only if its size and SHA-256 match what GitHub published for it.
/// </summary>
public sealed class UpdateService(HttpMessageHandler? handler = null)
{
    const string Repo = "aravind9643/appshelf-windows";
    const long MaxBytes = 500L * 1024 * 1024;
    readonly HttpClient _http = Create(handler);

    public static string ReleasesPage => $"https://github.com/{Repo}/releases/latest";
    public static string DownloadFolder => Path.Combine(Path.GetTempPath(), "AppShelf-update");

    static HttpClient Create(HttpMessageHandler? handler)
    {
        var http = handler is null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = TimeSpan.FromMinutes(15);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("AppShelf"); // GitHub refuses requests without one
        return http;
    }

    /// <summary>Returns the newer version, or null when this one is current.</summary>
    public async Task<UpdateInfo?> CheckAsync(Version current, CancellationToken ct = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        using var r = await _http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest", limit.Token);
        if (r.StatusCode == HttpStatusCode.NotFound) return null; // nothing released
        r.EnsureSuccessStatusCode();
        return Parse(await r.Content.ReadAsStringAsync(limit.Token), current);
    }

    internal static UpdateInfo? Parse(string json, Version current)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        if (r.GetProperty("draft").GetBoolean() || r.GetProperty("prerelease").GetBoolean()) return null;
        if (!Version.TryParse(r.GetProperty("tag_name").GetString()?.TrimStart('v'), out var v) || Trim(v) <= Trim(current)) return null;

        foreach (var a in r.GetProperty("assets").EnumerateArray())
        {
            var url = a.GetProperty("browser_download_url").GetString() ?? "";
            var digest = a.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
            long size = a.GetProperty("size").GetInt64();
            if (url.StartsWith($"https://github.com/{Repo}/releases/download/", StringComparison.Ordinal) && url.EndsWith("-x64.msi", StringComparison.Ordinal)
                && size is > 0 and <= MaxBytes && digest.StartsWith("sha256:", StringComparison.Ordinal) && digest.Length == 71)
                return new(Trim(v), url, size, digest[7..], $"https://github.com/{Repo}/releases/tag/v{Trim(v)}");
        }
        throw new InvalidDataException($"Version {Trim(v)} is out, but its installer could not be verified.");
    }

    /// <summary>1.2 and 1.2.0.0 are the same version here.</summary>
    static Version Trim(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    public async Task<string> DownloadAsync(UpdateInfo update, string folder, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, $"AppShelf-{update.Version}-x64.msi");
        var part = file + ".part";
        try
        {
            using var r = await _http.GetAsync(update.Url, HttpCompletionOption.ResponseHeadersRead, ct);
            r.EnsureSuccessStatusCode();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long done = 0;
            await using (var from = await r.Content.ReadAsStreamAsync(ct))
            await using (var to = File.Create(part))
            {
                var buffer = new byte[128 * 1024];
                for (int n; (n = await from.ReadAsync(buffer, ct)) > 0;)
                {
                    done += n;
                    if (done > update.Size) break;
                    hash.AppendData(buffer, 0, n);
                    await to.WriteAsync(buffer.AsMemory(0, n), ct);
                    progress?.Report(100.0 * done / update.Size);
                }
            }
            if (done != update.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The download does not match the published file, so it was discarded.");
            File.Move(part, file, overwrite: true);
            return file;
        }
        catch
        {
            try { File.Delete(part); } catch (IOException) { }
            throw;
        }
    }
}
