using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Entities;
using FamilyCoordinationApp.Services;
using FamilyCoordinationApp.Services.AgentAccess;
using FamilyCoordinationApp.Services.Interfaces;
using FamilyCoordinationApp.Tests.Architecture;
using FamilyCoordinationApp.Tests.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FamilyCoordinationApp.Tests.Security;

/// <summary>
/// Security regression tests for ARTEX P0-5 (browser recipe import SSRF + generic fetch errors)
/// and P1 (CSPRNG invite generation, /accept rate limiting, and non-enumerable invite error replies).
/// </summary>
public sealed class HardeningSecurityTests
{
    // ── P0-5: UrlValidator non-public ranges ──────────────────────────────────────────────────────

    [Theory]
    [InlineData("http://100.64.0.1/recipe")]           // CGNAT start (Tailscale / RFC 6598)
    [InlineData("http://100.127.255.254/recipe")]      // CGNAT end
    [InlineData("http://[fc00::1]/recipe")]            // IPv6 ULA fc00::/7
    [InlineData("http://[fd00::1]/recipe")]            // IPv6 ULA fd00::/8
    [InlineData("http://[fe80::1]/recipe")]            // IPv6 link-local fe80::/10
    [InlineData("http://[::ffff:127.0.0.1]/recipe")]   // IPv4-mapped IPv6 loopback
    [InlineData("http://[::ffff:10.0.0.1]/recipe")]    // IPv4-mapped IPv6 RFC1918
    [InlineData("http://[::ffff:100.64.0.1]/recipe")]  // IPv4-mapped IPv6 CGNAT
    [InlineData("http://0.1.2.3/recipe")]              // 0.0.0.0/8 "this network"
    public void UrlValidator_BlocksCgnatIpv6UlaLinkLocalAndIpv4MappedAddresses(string url)
    {
        var validator = new UrlValidator();

        var (isValid, errorMessage) = validator.ValidateUrl(url);

        isValid.Should().BeFalse($"'{url}' points to a non-public address and must be blocked");
        errorMessage.Should().Contain("internal networks");
    }

    // ── P0-5: RecipeImportService never echoes raw ex.Message ─────────────────────────────────────

    [Fact]
    public async Task RecipeImportService_FetchFailure_NeverEchoesRawExceptionMessage()
    {
        const string url = "https://recipes.example.com/chili";
        var validator = new Mock<IUrlValidator>();
        validator.Setup(v => v.ValidateUrl(url)).Returns((true, null));

        var scraper = new Mock<IRecipeScraperService>();
        scraper.Setup(s => s.ScrapeRecipeAsync(url, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Connection refused (192.0.2.63:3100)"));

        var service = new RecipeImportService(
            validator.Object,
            scraper.Object,
            new Mock<IIngredientParser>().Object,
            new Mock<ICategoryInferenceService>().Object,
            new Mock<IYouTubeRecipeExtractor>().Object,
            NullLogger<RecipeImportService>.Instance,
            TestClocks.System);

        var result = await service.ImportFromUrlAsync(url, householdId: 1, userId: 1);

        result.Success.Should().BeFalse();
        result.ErrorType.Should().Be(RecipeImportErrorType.FetchFailed);
        result.ErrorMessage.Should().NotBeNullOrWhiteSpace();
        result.ErrorMessage.Should().NotContain("192.0.2.63");
        result.ErrorMessage.Should().NotContain("3100");
        result.ErrorMessage.Should().NotContain("Connection refused");
    }

    // ── P0-5: RecipeScraperService reuses SafeRecipeFetcher ───────────────────────────────────────

    [Fact]
    public void RecipeScraperService_UsesSafeRecipeFetcher_NotRawHttpClientFactory()
    {
        var ctors = typeof(RecipeScraperService).GetConstructors();
        ctors.Should().ContainSingle();
        var paramTypes = ctors[0].GetParameters().Select(p => p.ParameterType).ToList();

        paramTypes.Should().Contain(typeof(SafeRecipeFetcher),
            "browser recipe scraping must reuse SafeRecipeFetcher so every redirect hop and connect target is SSRF-checked");
        paramTypes.Should().NotContain(typeof(IHttpClientFactory),
            "the legacy unhardened RecipeScraper HttpClient must not be used");
    }

    // ── P1: CSPRNG invite code generation guard ───────────────────────────────────────────────────

    [Fact]
    public void HouseholdConnectionService_UsesCsprng_NeverRandomShared()
    {
        var source = TenantScopeArchitectureTests.AppSources()
            .Single(f => f.RelativePath == "Services/HouseholdConnectionService.cs")
            .Source;
        var stripped = TenantScopeArchitectureTests.StripCommentsAndStrings(source);

        stripped.Should().Contain("RandomNumberGenerator",
            "invite codes are cross-household capabilities and must be generated with a CSPRNG");
        stripped.Should().NotContain("Random.Shared",
            "Random.Shared is non-cryptographic and must not generate invite codes");
        stripped.Should().NotContain("new Random(",
            "System.Random is non-cryptographic and must not generate invite codes");
    }

    // ── P1: /accept rate limit + failure recording ────────────────────────────────────────────────

    [Fact]
    public async Task AcceptInvite_EnforcesRateLimitAfterFiveFailedAttempts()
    {
        HouseholdConnectionService.ClearRateLimitState();
        try
        {
            var (service, _, tenant) = CreateConnectionServiceHarness();

            var validInvite = await service.GenerateInviteAsync(householdId: 1, userId: 1);

            // 5 failed /accept attempts from household 2 must exhaust its 5/hour budget.
            for (var i = 0; i < 5; i++)
            {
                var attempt = await tenant.As(2, () => service.AcceptInviteAsync($"BAD00{i}", acceptingHouseholdId: 2, userId: 2));
                attempt.Success.Should().BeFalse();
                attempt.Error.Should().NotContain("Too many failed attempts");
            }

            // 6th attempt — even with a REAL valid invite code — must be rate-limited.
            var blocked = await tenant.As(2, () => service.AcceptInviteAsync(validInvite.InviteCode, acceptingHouseholdId: 2, userId: 2));
            blocked.Success.Should().BeFalse();
            blocked.Error.Should().Contain("Too many failed attempts");
        }
        finally
        {
            HouseholdConnectionService.ClearRateLimitState();
        }
    }

    // ── P1: Non-enumerable invite error responses ─────────────────────────────────────────────────

    [Fact]
    public async Task ValidateAndAccept_ReturnSameGenericError_ForNonexistentUsedAndExpiredCodes()
    {
        HouseholdConnectionService.ClearRateLimitState();
        try
        {
            var (service, options, tenant) = CreateConnectionServiceHarness();

            await using (var ctx = new ApplicationDbContext(options))
            {
                ctx.HouseholdInvites.AddRange(
                    new HouseholdInvite
                    {
                        HouseholdId = 1,
                        InviteCode = "EXPRD1",
                        CreatedByUserId = 1,
                        CreatedAt = TestClocks.System.UtcNow.AddHours(-49),
                        ExpiresAt = TestClocks.System.UtcNow.AddHours(-1),
                        IsUsed = false,
                    },
                    new HouseholdInvite
                    {
                        HouseholdId = 1,
                        InviteCode = "USED01",
                        CreatedByUserId = 1,
                        CreatedAt = TestClocks.System.UtcNow.AddHours(-2),
                        ExpiresAt = TestClocks.System.UtcNow.AddHours(46),
                        IsUsed = true,
                        UsedAt = TestClocks.System.UtcNow.AddHours(-1),
                        UsedByHouseholdId = 3,
                        UsedByUserId = 3,
                    });
                await ctx.SaveChangesAsync();
            }

            var valMissing = await tenant.As(2, () => service.ValidateInviteCodeAsync("NOPE99", 2));
            HouseholdConnectionService.ClearRateLimitState();
            var valUsed = await tenant.As(2, () => service.ValidateInviteCodeAsync("USED01", 2));
            HouseholdConnectionService.ClearRateLimitState();
            var valExpired = await tenant.As(2, () => service.ValidateInviteCodeAsync("EXPRD1", 2));
            HouseholdConnectionService.ClearRateLimitState();

            var accMissing = await tenant.As(2, () => service.AcceptInviteAsync("NOPE99", 2, 2));
            HouseholdConnectionService.ClearRateLimitState();
            var accUsed = await tenant.As(2, () => service.AcceptInviteAsync("USED01", 2, 2));
            HouseholdConnectionService.ClearRateLimitState();
            var accExpired = await tenant.As(2, () => service.AcceptInviteAsync("EXPRD1", 2, 2));

            valMissing.IsValid.Should().BeFalse();
            valUsed.IsValid.Should().BeFalse();
            valExpired.IsValid.Should().BeFalse();
            accMissing.Success.Should().BeFalse();
            accUsed.Success.Should().BeFalse();
            accExpired.Success.Should().BeFalse();

            var errors = new[]
            {
                valMissing.Error,
                valUsed.Error,
                valExpired.Error,
                accMissing.Error,
                accUsed.Error,
                accExpired.Error,
            };

            errors.Should().AllSatisfy(e => e.Should().NotBeNullOrWhiteSpace());
            errors.Distinct().Should().ContainSingle(
                "invalid, used, and expired invite codes must return the same generic message so callers cannot enumerate existing codes");
        }
        finally
        {
            HouseholdConnectionService.ClearRateLimitState();
        }
    }

    private static (HouseholdConnectionService Service, DbContextOptions<ApplicationDbContext> Options, FamilyCoordinationApp.Tenancy.TenantContext Tenant)
        CreateConnectionServiceHarness()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        using (var seed = new ApplicationDbContext(options))
        {
            seed.Households.AddRange(
                new Household { Id = 1, Name = "Household One", CreatedAt = TestClocks.System.UtcNow },
                new Household { Id = 2, Name = "Household Two", CreatedAt = TestClocks.System.UtcNow },
                new Household { Id = 3, Name = "Household Three", CreatedAt = TestClocks.System.UtcNow });
            seed.Users.AddRange(
                new User { Id = 1, HouseholdId = 1, Email = "one@test.example", DisplayName = "One", Initials = "O1" },
                new User { Id = 2, HouseholdId = 2, Email = "two@test.example", DisplayName = "Two", Initials = "T2" },
                new User { Id = 3, HouseholdId = 3, Email = "three@test.example", DisplayName = "Three", Initials = "T3" });
            seed.SaveChanges();
        }

        var tenant = TestTenancy.Caller(1);
        var dbFactory = new Mock<IDbContextFactory<ApplicationDbContext>>();
        dbFactory.Setup(f => f.CreateDbContextAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => TestTenancy.Context(options, tenant));

        var service = new HouseholdConnectionService(dbFactory.Object, NullLogger<HouseholdConnectionService>.Instance, TestClocks.System);
        return (service, options, tenant);
    }
}
