using System.Reflection;
using System.Text.RegularExpressions;
using FamilyCoordinationApp.Data;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FamilyCoordinationApp.Tests.Architecture;

/// <summary>
/// Structural invariants previously documented only in prose:
/// <list type="bullet">
/// <item><b>DbContextFactory injection:</b> services, endpoints, Razor Pages, and authorization handlers inject
/// <c>IDbContextFactory&lt;ApplicationDbContext&gt;</c>, never <c>ApplicationDbContext</c> or <c>DbContext</c>
/// directly via DI constructors or Minimal API endpoint handler parameters.</item>
/// <item><b>Single <c>/api</c> auth gate:</b> the <c>FallbackPolicy</c> (<c>ApiLoginGate</c>) enforces signed-in +
/// whitelisted on every <c>/api</c> route without its own metadata, so <c>/api</c> endpoint groups carry no redundant
/// parameterless <c>.RequireAuthorization()</c>. Only non-<c>/api</c> routes (<c>UploadsEndpoints</c>) or named
/// policies (<c>SiteAdmin</c>, <c>AgentAccess.*</c>) call <c>RequireAuthorization</c>.</item>
/// </list>
/// </summary>
public sealed class DiAndAuthArchitectureTests
{
    private static readonly Regex BareRequireAuthRe = new(@"\.\s*RequireAuthorization\s*\(\s*\)", RegexOptions.Compiled);
    private static readonly Regex DirectDbContextParamRe = new(@"(?<![<\w])(?:ApplicationDbContext|DbContext)\s+\w+", RegexOptions.Compiled);

    internal static readonly string[] BareRequireAuthorizationAllowedFiles =
    [
        "Endpoints/UploadsEndpoints.cs", // /uploads is off /api, so the /api FallbackPolicy does not cover it
    ];

    internal static List<string> DirectDbContextConstructorOffenders(IEnumerable<Type> types)
    {
        var offenders = new List<string>();
        foreach (var type in types)
        {
            var ns = type.Namespace ?? "";
            if (ns.StartsWith("FamilyCoordinationApp.Data", StringComparison.Ordinal)
                || ns.StartsWith("FamilyCoordinationApp.Tenancy", StringComparison.Ordinal))
                continue;

            foreach (var ctor in type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                foreach (var p in ctor.GetParameters())
                {
                    if (typeof(DbContext).IsAssignableFrom(p.ParameterType))
                        offenders.Add($"{type.FullName}({p.ParameterType.Name} {p.Name})");
                }
            }
        }
        return offenders;
    }

    internal static List<int> BareRequireAuthLines(string source)
    {
        var code = TenantScopeArchitectureTests.StripCommentsAndStrings(source);
        return BareRequireAuthRe.Matches(code)
            .Select(m => code[..m.Index].Count(c => c == '\n') + 1)
            .ToList();
    }

    internal static List<int> DirectDbContextParamLines(string source)
    {
        var code = TenantScopeArchitectureTests.StripCommentsAndStrings(source);
        return DirectDbContextParamRe.Matches(code)
            .Select(m => code[..m.Index].Count(c => c == '\n') + 1)
            .ToList();
    }

    [Fact]
    public void No_service_endpoint_page_or_handler_constructor_injects_DbContext_directly()
    {
        var appTypes = typeof(ApplicationDbContext).Assembly.GetTypes();
        appTypes.Length.Should().BeGreaterThan(50, "guard the guard: assembly reflection must scan real app types");

        var offenders = DirectDbContextConstructorOffenders(appTypes);

        offenders.Should().BeEmpty(
            "inject IDbContextFactory<ApplicationDbContext> and create short-lived contexts via CreateDbContextAsync(), " +
            "never inject ApplicationDbContext directly. Offenders:\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void Endpoints_inject_IDbContextFactory_never_ApplicationDbContext_directly()
    {
        var endpointFiles = TenantScopeArchitectureTests.AppSources()
            .Where(f => f.RelativePath.StartsWith("Endpoints/", StringComparison.Ordinal))
            .ToList();

        endpointFiles.Should().NotBeEmpty("guard the guard: Endpoints/ must exist");

        var offenders = endpointFiles
            .SelectMany(f => DirectDbContextParamLines(f.Source).Select(line => $"{f.RelativePath}:{line}"))
            .ToList();

        offenders.Should().BeEmpty(
            "Minimal API endpoints must inject IDbContextFactory<ApplicationDbContext>, never ApplicationDbContext directly. Offenders:\n  " +
            string.Join("\n  ", offenders));
    }

    [Fact]
    public void No_api_endpoint_adds_redundant_bare_RequireAuthorization()
    {
        var endpointFiles = TenantScopeArchitectureTests.AppSources()
            .Where(f => f.RelativePath.StartsWith("Endpoints/", StringComparison.Ordinal))
            .ToList();

        var found = endpointFiles
            .Select(f => (f.RelativePath, Lines: BareRequireAuthLines(f.Source)))
            .Where(x => x.Lines.Count > 0)
            .ToList();

        using var scope = new AssertionScope();
        found.Select(x => x.RelativePath).Should().BeEquivalentTo(BareRequireAuthorizationAllowedFiles,
            "the /api FallbackPolicy (ApiLoginGate) already requires signed-in + whitelisted on every /api route; " +
            "only non-/api routes (UploadsEndpoints) or named policies call RequireAuthorization");
    }

    // ── In-tree negative controls ────────────────────────────────────────────

    private sealed class BadInjectedService(ApplicationDbContext db)
    {
        public ApplicationDbContext Db { get; } = db;
    }

    [Fact]
    public void NC_direct_DbContext_constructor_and_endpoint_param_are_flagged()
    {
        DirectDbContextConstructorOffenders([typeof(BadInjectedService)]).Should().ContainSingle();

        const string endpointSource = """
            // ApplicationDbContext db in a comment is ignored
            var s = "ApplicationDbContext db";
            group.MapGet("/", async (IDbContextFactory<ApplicationDbContext> dbFactory) => Results.Ok());
            group.MapPost("/", async (ApplicationDbContext db) => Results.Ok());
            """;

        DirectDbContextParamLines(endpointSource).Should().Equal(4);
    }

    [Fact]
    public void NC_bare_RequireAuthorization_is_flagged_and_named_policy_is_not()
    {
        const string source = """
            // group.RequireAuthorization() in a comment
            var s = ".RequireAuthorization()";
            group.RequireAuthorization(AuthorizationPolicies.SiteAdmin);
            group.RequireAuthorization();
            group
                .RequireAuthorization( );
            """;

        BareRequireAuthLines(source).Should().Equal(4, 6);
    }
}
