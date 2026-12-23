namespace FamilyCoordinationApp.Tests.Integration;

/// <summary>
/// A web root of a test's own, so it can see exactly which files its host wrote under <c>uploads</c>
/// (<see cref="All"/>) while other test classes run beside it. Give <see cref="WebRoot"/> to
/// <see cref="ChoresWebAppFactory.WebRoot"/>. Removed on dispose, after the host.
/// </summary>
public sealed class UploadFiles : IDisposable
{
    public string WebRoot { get; } = Directory.CreateTempSubdirectory("fca-webroot-").FullName;

    public string FullPath(string storedPath) => Path.Combine(WebRoot, storedPath.TrimStart('/'));

    /// <summary>The files there now, as stored paths (<c>/uploads/{household}/{file}</c>).</summary>
    public IReadOnlyList<string> All() =>
        Directory.EnumerateFiles(WebRoot, "*", SearchOption.AllDirectories)
            .Select(f => "/" + Path.GetRelativePath(WebRoot, f).Replace('\\', '/'))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

    public void Dispose()
    {
        try { Directory.Delete(WebRoot, recursive: true); } catch { /* best-effort cleanup */ }
    }
}
