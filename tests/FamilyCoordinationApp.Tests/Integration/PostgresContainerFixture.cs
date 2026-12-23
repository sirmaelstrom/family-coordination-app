using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace FamilyCoordinationApp.Tests.Integration;

/// <summary>
/// Spins up a throwaway PostgreSQL container (Testcontainers) for the chore integration suite and exposes its
/// connection string. This is the real database the InMemory provider cannot stand in for: it has the
/// PostgreSQL <c>xmin</c> system column that <see cref="FamilyCoordinationApp.Data.Entities.Chore.Version"/>
/// maps to, so the optimistic-concurrency (409) race in <see cref="ChoreConcurrencyTests"/> exercises the
/// actual production save path against a real engine.
/// <para>One container serves the whole run: the first class to need it starts it, and Testcontainers' reaper removes
/// it when the test process ends. Every integration test class takes this as an <see cref="IClassFixture{TFixture}"/>
/// and gets databases of its own, so xUnit can run the classes side by side.</para>
/// <para><b>Requires Docker.</b> All integration tests carry <c>[Trait("kind","integration")]</c>, so
/// the fast unit suite (<c>dotnet test --filter "kind!=integration"</c>) never loads this fixture and never
/// touches Docker.</para>
/// </summary>
public sealed class PostgresContainerFixture : IAsyncLifetime
{
    private static readonly PostgreSqlContainer Container = new PostgreSqlBuilder()
        // Pin a known-good Postgres image; xmin behavior is identical across modern majors.
        .WithImage("postgres:16-alpine")
        .WithDatabase("family_test")
        .WithUsername("family_test")
        .WithPassword("family_test_pw")
        // One pool per database, and as many classes at once as the machine has cores: the default 100 is too few.
        .WithCommand("-c", "max_connections=500")
        .Build();

    private static readonly Lazy<Task> Started = new(() => Container.StartAsync());

    private static readonly Lazy<Task<string>> MigratedTemplate = new(CreateMigratedTemplateAsync);

    /// <summary>
    /// The Npgsql connection string for the running throwaway database (the default <c>family_test</c> DB),
    /// with BOUNDED pooling applied (see <see cref="ApplyPoolLimits"/>). Per-DB strings from
    /// <see cref="CreateDatabaseConnectionStringAsync"/> inherit these limits (they are built from this string).
    /// </summary>
    public string ConnectionString => ServerConnectionString;

    private static string ServerConnectionString => ApplyPoolLimits(Container.GetConnectionString());

    /// <summary>
    /// Cap pool size and prune idle connections aggressively. The whole integration suite shares ONE
    /// container, but each test class boots its own WebApplicationFactory against its own database — i.e. its
    /// own Npgsql pool keyed by the connection string. With the defaults (100 max per pool, 300s idle lifetime)
    /// the per-class pools accumulate idle connections across the suite and can blow past Postgres
    /// <c>max_connections</c> → <c>53300: sorry, too many clients already</c>. A small per-pool cap plus
    /// fast idle pruning keeps the suite well under the cap (within a class tests are sequential, so a small
    /// pool is ample — the 2-writer concurrency tests need only a couple of connections). Pruning only ever
    /// closes IDLE connections, never in-use ones, so it cannot affect a running operation.
    /// </summary>
    private static string ApplyPoolLimits(string raw) =>
        new NpgsqlConnectionStringBuilder(raw)
        {
            MaxPoolSize = 10,
            ConnectionIdleLifetime = 2,
            ConnectionPruningInterval = 1,
        }.ConnectionString;

    /// <summary>
    /// Create a brand-new, uniquely-named database on the shared container and return its connection string.
    /// <para>Each integration test class that materializes a schema (an HTTP <see cref="ChoresWebAppFactory"/>
    /// via <c>MigrateAsync</c>, or the service-level test via <c>EnsureCreated</c>) MUST run against its own DB:
    /// the container is shared across the suite, but a single database cannot be shared by both a
    /// <c>MigrateAsync</c>-based harness (which expects <c>__EFMigrationsHistory</c> to drive table creation) and
    /// an <c>EnsureCreated</c>-based one (which creates tables without history) — they collide with
    /// <c>42P07 relation already exists</c>. Isolating per database keeps each class's schema lifecycle
    /// independent while still using the one container (fast).</para>
    /// </summary>
    public Task<string> CreateDatabaseConnectionStringAsync() => CreateDatabaseAsync(template: null);

    /// <summary>
    /// Like <see cref="CreateDatabaseConnectionStringAsync"/>, but the database already has every migration applied.
    /// The migrations run once per suite, into a template database, and each call copies it: a copy takes a fraction
    /// of the time that replaying every migration does. Tests about migrating or first-run setup want the empty one.
    /// </summary>
    public async Task<string> CreateMigratedDatabaseConnectionStringAsync() =>
        await CreateDatabaseAsync(await MigratedTemplate.Value);

    private static async Task<string> CreateMigratedTemplateAsync()
    {
        // Unpooled: Postgres refuses to copy a database that anyone is still connected to.
        var connectionString = new NpgsqlConnectionStringBuilder(await CreateDatabaseAsync(template: null)) { Pooling = false };
        await using var context = new PostgresDbContextFactory(connectionString.ConnectionString).CreateDbContext();
        await context.Database.MigrateAsync();
        return connectionString.Database!;
    }

    private static async Task<string> CreateDatabaseAsync(string? template)
    {
        var dbName = $"it_{Guid.NewGuid():N}";

        await using (var admin = new NpgsqlConnection(ServerConnectionString))
        {
            await admin.OpenAsync();
            await using var cmd = admin.CreateCommand();
            // Both names are GUID identifiers made here (no user input) — safe to interpolate.
            cmd.CommandText = $"CREATE DATABASE \"{dbName}\"" + (template is null ? ";" : $" TEMPLATE \"{template}\";");
            await cmd.ExecuteNonQueryAsync();
        }

        var builder = new NpgsqlConnectionStringBuilder(ServerConnectionString) { Database = dbName };
        return builder.ConnectionString;
    }

    public Task InitializeAsync() => Started.Value;

    // Other classes may still be using the container.
    public Task DisposeAsync() => Task.CompletedTask;
}
