using FluentAssertions;

namespace FamilyCoordinationApp.Tests.Integration;

/// <summary>
/// The page and the service worker keep their names from one build to the next, so a browser or a proxy must ask
/// before it uses a saved copy. The files the page loads are named after what is in them, and are left alone.
/// </summary>
[Trait("kind", "integration")]
public sealed class BuildFileCachingTests : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    private readonly UploadFiles _files = new();
    private readonly ChoresWebAppFactory _factory;

    public BuildFileCachingTests(PostgresContainerFixture postgres)
    {
        _factory = new(postgres) { WebRoot = _files.WebRoot };
        foreach (var file in new[] { "index.html", "service-worker.js", "_app/immutable/nodes/6.Hashed.js", "icons/icon-192.png" })
        {
            var path = _files.FullPath(file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "made up");
        }
    }

    public async Task InitializeAsync() => await _factory.EnsureSeededAsync();

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        _files.Dispose();
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/meal-plan")]
    [InlineData("/recipes/12")]
    [InlineData("/service-worker.js")]
    public async Task The_page_and_the_worker_are_checked_with_the_server_every_time(string url)
    {
        using var client = _factory.CreateClient();

        using var first = await client.GetAsync(url);

        first.IsSuccessStatusCode.Should().BeTrue();
        first.Headers.CacheControl!.ToString().Should().Be("no-cache");

        using var again = new HttpRequestMessage(HttpMethod.Get, url);
        again.Headers.IfNoneMatch.Add(first.Headers.ETag!);
        using var unchanged = await client.SendAsync(again);

        unchanged.StatusCode.Should().Be(System.Net.HttpStatusCode.NotModified, "a check that finds nothing new sends no file");
        unchanged.Headers.CacheControl!.ToString().Should().Be("no-cache");
    }

    [Theory]
    [InlineData("/_app/immutable/nodes/6.Hashed.js")]
    [InlineData("/icons/icon-192.png")]
    public async Task Every_other_file_may_be_kept(string url)
    {
        using var client = _factory.CreateClient();

        using var resp = await client.GetAsync(url);

        resp.IsSuccessStatusCode.Should().BeTrue();
        resp.Headers.CacheControl.Should().BeNull();
    }
}
