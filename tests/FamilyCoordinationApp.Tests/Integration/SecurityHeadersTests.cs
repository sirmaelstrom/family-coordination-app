using System.Net;
using FamilyCoordinationApp.Authorization;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FamilyCoordinationApp.Tests.Integration;

/// <summary>
/// The app, not the host's proxy, sends the browser security policy: a Content-Security-Policy on every kind of
/// response (SPA shell, Razor page, /api error, health, static asset) and HSTS for one year on HTTPS.
/// </summary>
[Collection(IntegrationCollection.Name)]
[Trait("kind", "integration")]
public sealed class SecurityHeadersTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly ChoresWebAppFactory _factory = new(postgres);

    public async Task InitializeAsync() => await _factory.EnsureSeededAsync();

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private HttpClient Https() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://family.test"),
        AllowAutoRedirect = false,
    });

    [Theory]
    [InlineData("/")]
    [InlineData("/account/login")]
    [InlineData("/api/me")]
    [InlineData("/health")]
    [InlineData("/no-such-page")]
    [InlineData("/favicon-16x16.png")]
    public async Task Every_response_carries_the_policy(string url)
    {
        using var client = Https();

        using var resp = await client.GetAsync(url);

        resp.Headers.TryGetValues("Content-Security-Policy", out var values).Should().BeTrue($"{url} ({(int)resp.StatusCode}) must carry the policy");
        values.Should().ContainSingle().Which.Should().Be(SecurityHeaders.ContentSecurityPolicy);
    }

    [Fact]
    public void The_policy_keeps_framing_to_this_origin_and_allows_no_eval()
    {
        var directives = SecurityHeaders.ContentSecurityPolicy.Split(';', StringSplitOptions.TrimEntries)
            .ToDictionary(d => d.Split(' ')[0], d => d.Split(' ').Skip(1).ToArray());

        directives["frame-ancestors"].Should().Equal("'self'");
        directives["default-src"].Should().Equal("'self'");
        directives["object-src"].Should().Equal("'none'");
        directives["script-src"].Should().NotContain("'unsafe-eval'").And.NotContain(s => s.StartsWith("http"));
        directives["connect-src"].Should().Equal("'self'");
    }

    [Fact]
    public async Task Https_responses_carry_HSTS_for_one_year()
    {
        using var client = Https();

        using var resp = await client.GetAsync("/health");

        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        resp.Headers.TryGetValues("Strict-Transport-Security", out var values).Should().BeTrue();
        values.Should().ContainSingle().Which.Should().Be("max-age=31536000");
    }
}
