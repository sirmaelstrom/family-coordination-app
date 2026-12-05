using System.Text.RegularExpressions;
using FluentAssertions;
using FluentAssertions.Execution;
using Xunit;

namespace FamilyCoordinationApp.Tests.Architecture;

/// <summary>
/// SPA-at-root fallback parity: the SvelteKit SPA owns the site root via explicit per-prefix
/// <c>MapFallbackToFile("/&lt;prefix&gt;/{**slug}", "index.html")</c> routes plus <c>"/"</c> in <c>Program.cs</c>,
/// never a broad catch-all (which would shadow static Razor Pages under <c>/account</c>, <c>/household</c>,
/// <c>/setup</c>, <c>/privacy</c>, <c>/terms</c>, <c>/Error</c>, <c>/not-found</c>).
/// Adding a top-level SPA route directory under <c>frontend/app/src/routes/</c> requires adding its fallback prefix.
/// </summary>
public sealed class SpaFallbackArchitectureTests
{
    private static readonly Regex FallbackCallRe = new(@"\.\s*MapFallbackToFile\s*\(", RegexOptions.Compiled);
    private static readonly Regex QuotedArgRe = new(@"""([^""]*)""", RegexOptions.Compiled);

    private static readonly HashSet<string> RazorPagePrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "account", "household", "setup", "privacy", "terms", "error", "not-found", "health", "uploads", "api", "mcp",
    };

    internal sealed record FallbackRegistration(int Line, string? Pattern, string FilePath);

    internal static List<FallbackRegistration> ParseFallbacks(string source)
    {
        var stripped = TenantScopeArchitectureTests.StripCommentsAndStrings(source);
        var list = new List<FallbackRegistration>();
        foreach (Match m in FallbackCallRe.Matches(stripped))
        {
            var open = m.Index + m.Length - 1;
            var close = MatchingParen(stripped, open);
            var rawArgs = source[(open + 1)..close];
            var strings = QuotedArgRe.Matches(rawArgs).Select(x => x.Groups[1].Value).ToList();
            var line = stripped[..m.Index].Count(c => c == '\n') + 1;
            if (strings.Count == 1)
                list.Add(new FallbackRegistration(line, null, strings[0]));
            else if (strings.Count >= 2)
                list.Add(new FallbackRegistration(line, strings[0], strings[1]));
        }
        return list;
    }

    internal static bool IsBroadCatchAll(FallbackRegistration reg)
    {
        if (reg.Pattern is null) return true; // MapFallbackToFile("index.html")
        var p = reg.Pattern.Trim();
        return Regex.IsMatch(p, @"^/?\{\*\*?[^}]+\}$");
    }

    internal static string? PrefixOf(FallbackRegistration reg)
    {
        if (reg.Pattern is null) return null;
        var m = Regex.Match(reg.Pattern.Trim(), @"^/([a-z0-9-]+)(?:/\{\*\*slug\})?$", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    private static int MatchingParen(string code, int open)
    {
        var depth = 0;
        for (var i = open; i < code.Length; i++)
        {
            if (code[i] == '(') depth++;
            else if (code[i] == ')' && --depth == 0) return i;
        }
        return code.Length - 1;
    }

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(TenantScopeArchitectureTests.AppSourceRoot(), "..", ".."));

    [Fact]
    public void Program_registers_exact_per_prefix_SPA_fallbacks_matching_SvelteKit_routes_and_no_broad_catch_all()
    {
        var programPath = Path.Combine(TenantScopeArchitectureTests.AppSourceRoot(), "Program.cs");
        var routesRoot = Path.Combine(RepoRoot(), "frontend", "app", "src", "routes");

        var fallbacks = ParseFallbacks(File.ReadAllText(programPath));
        var spaRoutePrefixes = Directory.GetDirectories(routesRoot)
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrEmpty(name) && !name.StartsWith('(') && !name.StartsWith('['))
            .Select(name => name!)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();

        var registeredPrefixes = fallbacks
            .Select(PrefixOf)
            .Where(p => p is not null)
            .Select(p => p!)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();

        using var scope = new AssertionScope();
        spaRoutePrefixes.Should().NotBeEmpty("guard the guard: frontend/app/src/routes must contain top-level route dirs");
        fallbacks.Where(IsBroadCatchAll).Should().BeEmpty(
            "a broad root catch-all shadows Razor Pages (/account/*, /household/*, /setup, /privacy, /terms, /Error, /not-found)");
        fallbacks.Should().Contain(f => f.Pattern == "/" && f.FilePath == "index.html",
            "the SPA root fallback '/' -> 'index.html' must stay registered");
        registeredPrefixes.Should().BeEquivalentTo(spaRoutePrefixes,
            "every top-level directory in frontend/app/src/routes/ must have a matching MapFallbackToFile(\"/<prefix>/{**slug}\", \"index.html\") in Program.cs");
        registeredPrefixes.Where(RazorPagePrefixes.Contains).Should().BeEmpty(
            "an SPA fallback prefix must never collide with a Razor Page or backend prefix");
    }

    // ── In-tree negative controls ────────────────────────────────────────────

    [Fact]
    public void NC_detector_flags_broad_catch_alls_and_ignores_comments()
    {
        const string source = """
            // app.MapFallbackToFile("index.html");
            app.MapFallbackToFile("index.html");
            app.MapFallbackToFile("/{**slug}", "index.html");
            app.MapFallbackToFile("{*path}", "index.html");
            app.MapFallbackToFile("/", "index.html");
            app.MapFallbackToFile("/chores/{**slug}", "index.html");
            """;

        var regs = ParseFallbacks(source);
        regs.Should().HaveCount(5);
        regs.Where(IsBroadCatchAll).Select(r => r.Line).Should().Equal(2, 3, 4);
        regs.Select(PrefixOf).Where(p => p is not null).Should().Equal("chores");
    }
}
