namespace AppShelf.Core;

/// <summary>One app from one provider. Versions are null when unknown or not applicable.</summary>
public sealed record AppPackage(string Provider, string Source, string Id, string Name, string Summary = "",
    string? InstalledVersion = null, string? AvailableVersion = null, bool HasUpdate = false)
{
    public string Key => MakeKey(Provider, Id);
    public static string MakeKey(string provider, string id) => $"{provider}:{id}".ToLowerInvariant();
}

public sealed record AppDetails(string Description, string Publisher, string Version, string License, string Homepage,
    string ReleaseNotes, string ReleaseNotesUrl, IReadOnlyList<string> Tags, string? IconUrl = null);

public enum OperationKind { Install, Update, Uninstall }
public enum OperationState { Queued, Running, Succeeded, Failed, Cancelled }

/// <summary>Percent is null while the amount of work left is unknown.</summary>
public sealed record OperationProgress(string Text, double? Percent = null);

/// <summary>A failure whose message is written for the user.</summary>
public sealed class PackageException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A package manager. Add another by implementing this and listing it in the app's Services.</summary>
public interface IPackageProvider
{
    string Id { get; }
    string DisplayName { get; }
    Task<bool> IsAvailableAsync(CancellationToken ct = default);
    Task<IReadOnlyList<AppPackage>> SearchAsync(string query, CancellationToken ct = default);
    Task<IReadOnlyList<AppPackage>> ListInstalledAsync(CancellationToken ct = default);
    Task<AppDetails> GetDetailsAsync(AppPackage package, CancellationToken ct = default);
    /// <summary>Returns a note for the user, such as a restart being needed, or an empty string.</summary>
    Task<string> RunAsync(OperationKind kind, AppPackage package, IProgress<OperationProgress> progress, CancellationToken ct = default);
}
