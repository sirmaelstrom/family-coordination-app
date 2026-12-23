using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FamilyCoordinationApp.Services;
using FamilyCoordinationApp.Services.AgentAccess;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyCoordinationApp.Tests.Integration;

/// <summary>
/// End-to-end integration tests proving ARTEX P0-4 (ASP.NET Core rate limiting across auth, invite /accept,
/// recipe import, and general API endpoints, plus safe ForwardedHeaders trust boundaries) and P0-5
/// (browser recipe import blocking redirects to internal/CGNAT/ULA targets without echoing exception text).
/// </summary>
[Trait("kind", "integration")]
public sealed class RateLimitingAndSsrfIntegrationTests(PostgresContainerFixture postgres) : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly FakeWebServer _web = new();
    private HardeningWebAppFactory _factory = null!;

    public async Task InitializeAsync()
    {
        _factory = new HardeningWebAppFactory(postgres, _web.CreateFetcher());
        await _factory.EnsureSeededAsync();
        HouseholdConnectionService.ClearRateLimitState();
    }

    public async Task DisposeAsync()
    {
        HouseholdConnectionService.ClearRateLimitState();
        await _factory.DisposeAsync();
        await _web.DisposeAsync();
    }

    // ── P0-4: Rate limiting on /api/settings/connections/accept ───────────────────────────────────

    [Fact]
    public async Task InviteAccept_ExceedingRateLimit_Returns429WithJsonMessageAndRetryAfter()
    {
        var client = _factory.CreateClientAs(ChoresWebAppFactory.UserBEmail);

        HttpResponseMessage? last = null;
        for (var i = 0; i < 15; i++)
        {
            last = await client.PostAsJsonAsync("/api/settings/connections/accept", new { code = $"BAD00{i % 9}" }, Json);
            if (last.StatusCode == HttpStatusCode.TooManyRequests) break;
        }

        last.Should().NotBeNull();
        last!.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        last.Headers.Should().ContainKey("Retry-After");
        var body = await last.Content.ReadAsStringAsync();
        body.Should().Contain("message");
    }

    // ── P0-4: Rate limiting on /api/recipes/import/preview ────────────────────────────────────────

    [Fact]
    public async Task RecipeImportPreview_ExceedingRateLimit_Returns429WithJsonMessageAndRetryAfter()
    {
        var client = _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);

        HttpResponseMessage? last = null;
        for (var i = 0; i < 15; i++)
        {
            last = await client.PostAsJsonAsync(
                "/api/recipes/import/preview",
                new { url = "http://127.0.0.1/rate-limit-probe", force = true },
                Json);
            if (last.StatusCode == HttpStatusCode.TooManyRequests) break;
        }

        last.Should().NotBeNull();
        last!.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        last.Headers.Should().ContainKey("Retry-After");
        (await last.Content.ReadAsStringAsync()).Should().Contain("message");
    }

    // ── P0-4: Rate limiting on /account/login-google ──────────────────────────────────────────────

    [Fact]
    public async Task AuthLoginGoogle_ExceedingRateLimit_Returns429WithNonEmptyBody()
    {
        var client = _factory.CreateAnonymousClient();
        client.DefaultRequestHeaders.Add(HardeningWebAppFactory.RemoteIpHeader, "198.51.100.10");

        HttpResponseMessage? last = null;
        for (var i = 0; i < 25; i++)
        {
            last = await client.PostAsync("/account/login-google", content: null);
            if (last.StatusCode == HttpStatusCode.TooManyRequests) break;
        }

        last.Should().NotBeNull();
        last!.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        last.Headers.Should().ContainKey("Retry-After");
        (await last.Content.ReadAsStringAsync()).Should().NotBeNullOrWhiteSpace(
            "a non-empty body prevents UseStatusCodePagesWithReExecute(/not-found) from turning 429 on POST into 405");
    }

    // ── P0-4: General API rate limiting (per-user partitioned) ────────────────────────────────────

    [Fact]
    public async Task Photos_HaveTheirOwnLimit_AndNeverUseUpTheApiCalls()
    {
        await using var tightFactory = new HardeningWebAppFactory(postgres, _web.CreateFetcher(), apiPermitLimit: 4, photoPermitLimit: 6);
        await tightFactory.EnsureSeededAsync();
        var client = tightFactory.CreateClientAs(ChoresWebAppFactory.UserAEmail);
        var photo = $"/uploads/{ChoresWebAppFactory.HouseholdAId}/not-there.png";

        for (var i = 0; i < 6; i++)
            (await client.GetAsync(photo)).StatusCode.Should().Be(HttpStatusCode.NotFound, "photo {0} is within the photo limit", i + 1);

        (await client.GetAsync(photo)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests, "photos are still limited");
        (await client.GetAsync("/api/me")).StatusCode.Should().Be(HttpStatusCode.OK, "photos must not block the rest of the app");
    }

    [Fact]
    public async Task ApiEndpoints_ExceedingRateLimit_Returns429PerUserWithoutBlockingOtherUsers()
    {
        await using var tightFactory = new HardeningWebAppFactory(postgres, _web.CreateFetcher(), apiPermitLimit: 4);
        await tightFactory.EnsureSeededAsync();

        var clientA = tightFactory.CreateClientAs(ChoresWebAppFactory.UserAEmail);
        var clientB = tightFactory.CreateClientAs(ChoresWebAppFactory.UserBEmail);

        for (var i = 0; i < 4; i++)
        {
            var ok = await clientA.GetAsync("/api/me");
            ok.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var limited = await clientA.GetAsync("/api/me");
        limited.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await limited.Content.ReadAsStringAsync()).Should().Contain("message");

        // Another authenticated user has an independent partition and is not blocked.
        var otherUser = await clientB.GetAsync("/api/me");
        otherUser.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ── P0-4: Spoofed X-Forwarded-For from untrusted proxy is ignored ─────────────────────────────

    [Fact]
    public async Task UntrustedProxy_SpoofedXForwardedFor_CannotBypassRateLimit()
    {
        await using var tightFactory = new HardeningWebAppFactory(postgres, _web.CreateFetcher(), authPermitLimit: 3);
        await tightFactory.EnsureSeededAsync();

        var client = tightFactory.CreateAnonymousClient();

        // Direct peer 198.51.100.25 is NOT in KnownIPNetworks (Docker bridge / loopback),
        // so rotating X-Forwarded-For on every request must NOT create fresh buckets.
        HttpResponseMessage? last = null;
        for (var i = 0; i < 5; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/account/login-google");
            req.Headers.Add(HardeningWebAppFactory.RemoteIpHeader, "198.51.100.25");
            req.Headers.Add("X-Forwarded-For", $"203.0.113.{10 + i}");
            last = await client.SendAsync(req);
            if (last.StatusCode == HttpStatusCode.TooManyRequests) break;
        }

        last.Should().NotBeNull();
        last!.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    // ── P0-4: Trusted proxy honors rightmost X-Forwarded-For, ignores leftmost spoof ─────────────

    [Fact]
    public async Task TrustedProxy_RightmostXForwardedFor_PartitionsClientsAndIgnoresLeftmostSpoof()
    {
        await using var tightFactory = new HardeningWebAppFactory(postgres, _web.CreateFetcher(), authPermitLimit: 3);
        await tightFactory.EnsureSeededAsync();

        var client = tightFactory.CreateAnonymousClient();

        // Peer 172.18.0.1 IS a trusted Docker bridge proxy (nginx).
        // Attacker injects a rotating leftmost X-Forwarded-For, while nginx appends the real client 203.0.113.9 on the right.
        for (var i = 0; i < 3; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/account/login-google");
            req.Headers.Add(HardeningWebAppFactory.RemoteIpHeader, "172.18.0.1");
            req.Headers.Add("X-Forwarded-For", $"198.51.100.{50 + i}, 203.0.113.9");
            var resp = await client.SendAsync(req);
            resp.StatusCode.Should().NotBe(HttpStatusCode.TooManyRequests);
        }

        using (var blockedReq = new HttpRequestMessage(HttpMethod.Post, "/account/login-google"))
        {
            blockedReq.Headers.Add(HardeningWebAppFactory.RemoteIpHeader, "172.18.0.1");
            blockedReq.Headers.Add("X-Forwarded-For", "198.51.100.99, 203.0.113.9");
            var blocked = await client.SendAsync(blockedReq);
            blocked.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        }

        // A distinct legitimate client (203.0.113.10) behind the same trusted proxy is NOT blocked.
        using (var otherReq = new HttpRequestMessage(HttpMethod.Post, "/account/login-google"))
        {
            otherReq.Headers.Add(HardeningWebAppFactory.RemoteIpHeader, "172.18.0.1");
            otherReq.Headers.Add("X-Forwarded-For", "203.0.113.10");
            var other = await client.SendAsync(otherReq);
            other.StatusCode.Should().NotBe(HttpStatusCode.TooManyRequests);
        }
    }

    // ── P0-4: /health is exempt from rate limiting ────────────────────────────────────────────────

    [Fact]
    public async Task HealthEndpoint_IsExemptFromRateLimiting()
    {
        await using var tightFactory = new HardeningWebAppFactory(postgres, _web.CreateFetcher(), apiPermitLimit: 2, authPermitLimit: 2);
        await tightFactory.EnsureSeededAsync();

        var client = tightFactory.CreateAnonymousClient();
        for (var i = 0; i < 10; i++)
        {
            var resp = await client.GetAsync("/health");
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
        }
    }

    // ── P0-5: Browser recipe import blocks redirects to internal/CGNAT/ULA with generic error ────

    private sealed record PreviewResponse(bool success, string? errorMessage, string? errorType);

    [Theory]
    [InlineData("/redirect-metadata", "http://169.254.169.254/latest/meta-data", "169.254.169.254")]
    [InlineData("/redirect-cgnat", "http://100.64.0.1/admin", "100.64.0.1")]
    [InlineData("/redirect-ula", "http://[fd00::1]/secret", "fd00")]
    [InlineData("/redirect-loopback", "http://127.0.0.1/internal", "127.0.0.1")]
    public async Task RecipeImportPreview_RedirectToInternalCgnatOrUla_IsBlockedWithGenericError(
        string startPath, string redirectTarget, string forbiddenLeak)
    {
        ServeRedirect(_web, startPath, redirectTarget);
        var client = _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);

        var resp = await client.PostAsJsonAsync(
            "/api/recipes/import/preview",
            new { url = $"http://public-redirect.test{startPath}", force = true },
            Json);

        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await resp.Content.ReadFromJsonAsync<PreviewResponse>(Json);
        body.Should().NotBeNull();
        body!.success.Should().BeFalse();
        body.errorType.Should().Be("FetchFailed");
        body.errorMessage.Should().NotBeNullOrWhiteSpace();
        body.errorMessage.Should().NotContain(forbiddenLeak, "client errors must not leak redirected internal targets or exception messages");
        body.errorMessage.Should().NotContain("Error:");
        _web.Requests.Should().Contain(startPath, "the request must actually have reached SafeRecipeFetcher via RecipeScraperService");
    }

    private static void ServeRedirect(FakeWebServer web, string path, string location) =>
        web.Serve(path, async (stream, ct) =>
        {
            var raw = $"HTTP/1.1 302 Found\r\nLocation: {location}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(raw), ct);
        });

    /// <summary>
    /// Boots the real Program pipeline (including real RecipeScraperService + SafeRecipeFetcher wired to
    /// FakeWebServer, and real ForwardedHeaders + RateLimiter middleware) with an outer startup filter
    /// that sets <see cref="Microsoft.AspNetCore.Http.ConnectionInfo.RemoteIpAddress"/> from a test header.
    /// </summary>
    private sealed class HardeningWebAppFactory(
        PostgresContainerFixture postgres,
        SafeRecipeFetcher fetcher,
        int? apiPermitLimit = null,
        int? authPermitLimit = null,
        int? photoPermitLimit = null) : ChoresWebAppFactory(postgres)
    {
        public const string RemoteIpHeader = "X-Test-Remote-Ip";

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);

            if (apiPermitLimit is { } apiLimit)
                builder.UseSetting("RateLimiting:ApiPerMinute", apiLimit.ToString());
            if (photoPermitLimit is { } photoLimit)
                builder.UseSetting("RateLimiting:PhotoPerMinute", photoLimit.ToString());
            if (authPermitLimit is { } authLimit)
                builder.UseSetting("RateLimiting:AuthPerMinute", authLimit.ToString());

            builder.ConfigureServices(services =>
            {
                // Keep real RecipeScraperService and real RecipeImportService; only inject the FakeWebServer-backed
                // SafeRecipeFetcher and a stubbed IUrlValidator for synthetic *.test hostnames so no live DNS runs.
                services.AddSingleton(fetcher);
                services.AddSingleton<IUrlValidator>(new PassThroughTestHostUrlValidator());
                services.AddSingleton<IStartupFilter>(new TestRemoteIpStartupFilter());
            });
        }

        private sealed class PassThroughTestHostUrlValidator : IUrlValidator
        {
            private readonly UrlValidator _real = new();
            public bool IsUrlSafe(string url) => ValidateUrl(url).IsValid;
            public (bool IsValid, string? ErrorMessage) ValidateUrl(string url)
            {
                if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.EndsWith(".test", StringComparison.OrdinalIgnoreCase))
                    return (true, null);
                return _real.ValidateUrl(url);
            }
        }

        private sealed class TestRemoteIpStartupFilter : IStartupFilter
        {
            public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
            {
                app.Use(async (context, nextMiddleware) =>
                {
                    if (context.Request.Headers.TryGetValue(RemoteIpHeader, out var ipValues)
                        && IPAddress.TryParse(ipValues.ToString(), out var ip))
                    {
                        context.Connection.RemoteIpAddress = ip;
                    }
                    await nextMiddleware();
                });
                next(app);
            };
        }
    }
}
