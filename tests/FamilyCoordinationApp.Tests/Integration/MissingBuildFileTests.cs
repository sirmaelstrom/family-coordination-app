using System.Net;
using FluentAssertions;

namespace FamilyCoordinationApp.Tests.Integration;

/// <summary>
/// A page left open across a deploy asks for build files that are gone. It gets a script that clears the saved copies
/// keeping it on the old version, never a 404 for its service worker to keep.
/// </summary>
[Trait("kind", "integration")]
public sealed class MissingBuildFileTests(PostgresContainerFixture postgres) : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    private readonly ChoresWebAppFactory _factory = new(postgres);

    public async Task InitializeAsync() => await _factory.EnsureSeededAsync();

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task A_missing_script_is_answered_with_one_that_clears_the_saved_copies_and_fails()
    {
        using var client = _factory.CreateClient();

        using var resp = await client.GetAsync("/_app/immutable/nodes/6.GoneGone.js");

        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        resp.Content.Headers.ContentType!.MediaType.Should().Be("text/javascript");
        resp.Headers.CacheControl!.NoStore.Should().BeTrue("it must not outlive its one use");
        (await resp.Content.ReadAsStringAsync()).Should().Contain("caches.delete(name)").And.Contain("throw new Error(");
    }

    [Fact]
    public async Task A_missing_style_sheet_is_empty_so_the_script_after_it_still_runs()
    {
        using var client = _factory.CreateClient();

        using var resp = await client.GetAsync("/_app/immutable/assets/6.GoneGone.css");

        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        resp.Content.Headers.ContentType!.MediaType.Should().Be("text/css");
        resp.Headers.CacheControl!.NoStore.Should().BeTrue();
        (await resp.Content.ReadAsStringAsync()).Should().BeEmpty();
    }

    [Theory]
    [InlineData("/_app/immutable/assets/literata.GoneGone.woff2")]
    [InlineData("/_app/gone.js")]
    [InlineData("/gone.js")]
    public async Task Any_other_missing_file_is_still_a_404(string url)
    {
        using var client = _factory.CreateClient();

        using var resp = await client.GetAsync(url);

        resp.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
