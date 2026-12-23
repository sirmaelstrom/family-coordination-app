using System.Reflection;
using System.Threading.RateLimiting;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace FamilyCoordinationApp.Tests.Integration;

/// <summary>
/// Stops the rate limiter when a test host stops. The middleware starts a timer that it never stops, and the timer
/// keeps the middleware, and through it the whole host, in memory. Production has one host, so nothing is lost there.
/// The suite starts several hundred: about 3 MB each, and by the 300th a new one took twice as long to start.
/// ASP.NET gives no handle on the limiters, so this follows the request pipeline to them. If a new version hides
/// them somewhere else, <see cref="StopRateLimiterTimersTests"/> fails.
/// </summary>
public sealed class StopRateLimiterTimers : IStartupFilter, IDisposable
{
    private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private RequestDelegate? _pipeline;

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(inner => _pipeline = inner);
        next(app);
    };

    public void Dispose()
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var toVisit = new Stack<object?>([_pipeline?.Target]);
        while (toVisit.TryPop(out var middleware))
        {
            if (middleware is null || !seen.Add(middleware)) continue;
            foreach (var value in FieldsOf(middleware.GetType()).Select(f => f.GetValue(middleware)))
            {
                if (value is RequestDelegate step) toVisit.Push(step.Target);
                if (value is PartitionedRateLimiter<HttpContext> limiter) limiter.Dispose();
            }
        }
    }

    // A private field of a base class is only listed on that base class.
    private static IEnumerable<FieldInfo> FieldsOf(Type? type) =>
        type is null ? [] : type.GetFields(InstanceFields).Concat(FieldsOf(type.BaseType));
}

[Trait("kind", "integration")]
public sealed class StopRateLimiterTimersTests(PostgresContainerFixture postgres) : IClassFixture<PostgresContainerFixture>
{
    [Fact]
    public async Task A_stopped_host_is_not_kept_in_memory()
    {
        var hosts = new List<WeakReference>();
        for (var i = 0; i < 5; i++) hosts.Add(await StartAndStopAsync());

        // EF's shared model keeps the first host of the run, and this test's own stack may keep the last.
        for (var i = 0; i < 20 && hosts.Count(h => h.IsAlive) > 2; i++)
        {
            await Task.Delay(100);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        hosts.Count(h => h.IsAlive).Should().BeLessThanOrEqualTo(2);
    }

    private async Task<WeakReference> StartAndStopAsync()
    {
        await using var factory = new ChoresWebAppFactory(postgres);
        await factory.EnsureSeededAsync();
        (await factory.CreateClientAs(ChoresWebAppFactory.UserAEmail).GetAsync("/api/chores/board")).EnsureSuccessStatusCode();
        return new WeakReference(factory.Services);
    }
}
