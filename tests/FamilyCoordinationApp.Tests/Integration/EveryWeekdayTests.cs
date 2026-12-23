using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace FamilyCoordinationApp.Tests.Integration;

/// <summary>A chore for all seven days must save. Real Postgres: the in-memory provider ignores column lengths.</summary>
[Collection(IntegrationCollection.Name)]
[Trait("kind", "integration")]
public sealed class EveryWeekdayTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private const string AllSeven = "sunday, monday, tuesday, wednesday, thursday, friday, saturday";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly ChoresWebAppFactory _factory = new(postgres);

    public async Task InitializeAsync() => await _factory.EnsureSeededAsync();

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Saved(int Id, uint Version, string? DaysOfWeek);
    private sealed record Board(List<Saved> Chores);

    private static object Chore(string days, uint version = 0) =>
        new { name = "Feed the cat", recurrenceMode = "fixed", daysOfWeek = days, effortTier = "quick", version };

    private static async Task<Saved> ReadAsync(HttpClient client, int id) =>
        (await client.GetFromJsonAsync<Board>("/api/chores/board", Json))!.Chores.Single(c => c.Id == id);

    [Fact]
    public async Task A_chore_for_all_seven_days_can_be_added()
    {
        var client = _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);

        var response = await client.PostAsJsonAsync("/api/chores/", Chore(AllSeven), Json);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var saved = (await response.Content.ReadFromJsonAsync<Saved>(Json))!;
        (await ReadAsync(client, saved.Id)).DaysOfWeek.Should().Be(AllSeven);
    }

    [Fact]
    public async Task A_chore_can_be_changed_to_all_seven_days()
    {
        var client = _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);
        var added = await client.PostAsJsonAsync("/api/chores/", Chore("monday, thursday"), Json);
        var saved = (await added.Content.ReadFromJsonAsync<Saved>(Json))!;

        var response = await client.PutAsJsonAsync($"/api/chores/{saved.Id}", Chore(AllSeven, saved.Version), Json);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadAsync(client, saved.Id)).DaysOfWeek.Should().Be(AllSeven);
    }

    [Fact]
    public async Task Days_saved_before_this_change_still_read_the_same()
    {
        var client = _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);
        var added = await client.PostAsJsonAsync("/api/chores/", Chore("friday"), Json);
        var saved = (await added.Content.ReadFromJsonAsync<Saved>(Json))!;
        await using (var context = new PostgresDbContextFactory(_factory.ConnectionString).CreateDbContext())
        {
            // The old form, with spaces.
            await context.Database.ExecuteSqlAsync(
                $"""UPDATE "Chores" SET "DaysOfWeek" = 'Monday, Thursday' WHERE "HouseholdId" = {ChoresWebAppFactory.HouseholdAId} AND "ChoreId" = {saved.Id}""");
        }

        (await ReadAsync(client, saved.Id)).DaysOfWeek.Should().Be("monday, thursday");
    }
}
