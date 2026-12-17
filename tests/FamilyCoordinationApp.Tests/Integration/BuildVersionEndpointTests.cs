using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;

namespace FamilyCoordinationApp.Tests.Integration;

/// <summary>
/// /health/version is what the pull deploy (deploy/host/fca-apply) and publish.yml's confirm job read back to know the
/// new build is answering: anonymous, outside the setup redirect, and naming the commit the image was built from.
/// </summary>
[Collection(IntegrationCollection.Name)]
[Trait("kind", "integration")]
public sealed class BuildVersionEndpointTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly ChoresWebAppFactory _factory = new(postgres);

    private sealed record VersionBody(string sha);

    public async Task InitializeAsync() => await _factory.EnsureSeededAsync();

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task An_anonymous_caller_reads_the_build_commit()
    {
        const string sha = "0123456789abcdef0123456789abcdef01234567";
        await using var built = _factory.WithWebHostBuilder(b => b.UseSetting("FCA_BUILD_SHA", sha));
        using var client = built.CreateClient();

        using var resp = await client.GetAsync("/health/version");

        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await resp.Content.ReadFromJsonAsync<VersionBody>())!.sha.Should().Be(sha);
    }

    [Fact]
    public async Task An_image_built_without_the_arg_says_unknown()
    {
        using var client = _factory.CreateAnonymousClient();

        using var resp = await client.GetAsync("/health/version");

        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await resp.Content.ReadFromJsonAsync<VersionBody>())!.sha.Should().Be("unknown");
    }
}
