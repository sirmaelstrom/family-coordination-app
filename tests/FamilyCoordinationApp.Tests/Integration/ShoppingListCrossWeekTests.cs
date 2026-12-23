using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace FamilyCoordinationApp.Tests.Integration;

/// <summary>
/// Generate-from-meal-plan reads only the Monday–Sunday plan that contains the start date. Two synthetic adjacent
/// weeks (Fri 2027-03-05 in week of Mon 2027-03-01; Mon 2027-03-08 in the next week), each with a distinct and a
/// shared ingredient, pin that a Friday→Monday range cannot silently drop the second week's meals.
/// </summary>
[Trait("kind", "integration")]
public sealed class ShoppingListCrossWeekTests(PostgresContainerFixture postgres) : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    private readonly ChoresWebAppFactory _factory = new(postgres);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task InitializeAsync() => await _factory.EnsureSeededAsync();

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Summary(int id, string name, bool isFavorite, int itemCount, int uncheckedCount);
    private sealed record Item(int id, string name, decimal? quantity, string? unit, string category);
    private sealed record ListDto(int id, string name, List<Item> items);

    private static async Task PlanAsync(HttpClient client, string date, string recipeName, params string[] ingredients)
    {
        var recipeResp = await client.PostAsJsonAsync("/api/recipes", new
        {
            name = recipeName,
            description = (string?)null,
            instructions = "Cook.",
            sourceUrl = (string?)null,
            servings = 4,
            prepTimeMinutes = (int?)null,
            cookTimeMinutes = (int?)null,
            recipeType = "main",
            imagePath = (string?)null,
            ingredients = ingredients.Select((n, i) => new
            {
                name = n, quantity = (decimal?)1m, unit = (string?)"cup",
                category = "Pantry", notes = (string?)null, groupName = (string?)null, sortOrder = i + 1,
            }).ToArray(),
            version = (int?)null,
        }, Json);
        recipeResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var recipeId = (await recipeResp.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("recipeId").GetInt32();

        var entryResp = await client.PostAsJsonAsync("/api/meal-plan/entries", new
        {
            date, mealType = "dinner", recipeId, customMealName = (string?)null, notes = (string?)null,
        }, Json);
        entryResp.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    private async Task<(HttpClient Client, string Fri, string Mon, string Shared)> SeedTwoWeeksAsync()
    {
        var client = _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);
        var tag = Guid.NewGuid().ToString("N")[..8];
        var (fri, mon, shared) = ($"FriOnly-{tag}", $"MonOnly-{tag}", $"Shared-{tag}");
        await PlanAsync(client, "2027-03-05", $"Friday dinner {tag}", fri, shared);
        await PlanAsync(client, "2027-03-08", $"Monday dinner {tag}", mon, shared);
        return (client, fri, mon, shared);
    }

    private static async Task<HttpResponseMessage> GenerateAsync(HttpClient client, string start, string end) =>
        await client.PostAsJsonAsync("/api/shopping-lists/actions/generate-from-meal-plan",
            new { startDate = start, endDate = end, name = $"trip {start}..{end}" }, Json);

    private static async Task<List<Item>> RowsAsync(HttpClient client, HttpResponseMessage created, string tag)
    {
        var id = (await created.Content.ReadFromJsonAsync<Summary>(Json))!.id;
        var list = (await client.GetFromJsonAsync<ListDto>($"/api/shopping-lists/{id}", Json))!;
        return list.items.Where(i => i.name.EndsWith(tag, StringComparison.Ordinal)).OrderBy(i => i.name).ToList();
    }

    private static string Dump(IEnumerable<Item> rows) =>
        string.Join("; ", rows.Select(r => $"{r.name} {r.quantity} {r.unit}"));

    [Fact]
    public async Task FridayToMonday_AcrossTheWeekBoundary_IsRefusedWithGuidance()
    {
        var (client, fri, mon, shared) = await SeedTwoWeeksAsync();
        var tag = shared["Shared-".Length..];

        var resp = await GenerateAsync(client, "2027-03-05", "2027-03-08");

        var evidence = resp.StatusCode == HttpStatusCode.Created
            ? "BASELINE rows: " + Dump(await RowsAsync(client, resp, tag)) + $" (expected also {mon}, and {shared} x2)"
            : await resp.Content.ReadAsStringAsync();
        resp.StatusCode.Should().Be(HttpStatusCode.BadRequest, evidence);
        var message = JsonDocument.Parse(evidence).RootElement.GetProperty("message").GetString();
        message.Should().Contain("2027-03-07").And.Contain("2027-03-08");
    }

    [Fact]
    public async Task ThreeWeekRange_IsRefused_WithOnlyValidSuggestedRanges()
    {
        var (client, _, _, _) = await SeedTwoWeeksAsync();

        var resp = await GenerateAsync(client, "2027-03-05", "2027-03-15");

        var body = await resp.Content.ReadAsStringAsync();
        resp.StatusCode.Should().Be(HttpStatusCode.BadRequest, body);
        var message = JsonDocument.Parse(body).RootElement.GetProperty("message").GetString();
        message.Should().Contain("Fri 2027-03-05 to Sun 2027-03-07").And.Contain("starting Mon 2027-03-08")
            .And.NotContain("2027-03-15", "a Mon 03-08..Mon 03-15 second range would itself cross a week");
    }

    [Fact]
    public async Task SundayToMonday_IsRefused_NamingTheSingleDayOnce()
    {
        var (client, _, _, _) = await SeedTwoWeeksAsync();

        var resp = await GenerateAsync(client, "2027-03-07", "2027-03-08");

        var body = await resp.Content.ReadAsStringAsync();
        resp.StatusCode.Should().Be(HttpStatusCode.BadRequest, body);
        var message = JsonDocument.Parse(body).RootElement.GetProperty("message").GetString();
        message.Should().Contain("Generate Sun 2027-03-07 first").And.Contain("starting Mon 2027-03-08");
    }

    [Fact]
    public async Task LastDayOfDateOnly_DoesNotOverflowTheGuard()
    {
        var client = _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);

        var resp = await GenerateAsync(client, "9999-12-31", "9999-12-31");

        resp.StatusCode.Should().NotBe(HttpStatusCode.InternalServerError, await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SameWeekRanges_StillGenerate_FridayToSunday_And_MondayToSunday()
    {
        var (client, fri, mon, shared) = await SeedTwoWeeksAsync();
        var tag = shared["Shared-".Length..];

        var first = await GenerateAsync(client, "2027-03-05", "2027-03-07");
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var firstRows = await RowsAsync(client, first, tag);
        firstRows.Select(r => (r.name, r.quantity)).Should().BeEquivalentTo(new[] { (fri, (decimal?)1m), (shared, (decimal?)1m) });

        var second = await GenerateAsync(client, "2027-03-08", "2027-03-14");
        second.StatusCode.Should().Be(HttpStatusCode.Created);
        var secondRows = await RowsAsync(client, second, tag);
        secondRows.Select(r => (r.name, r.quantity)).Should().BeEquivalentTo(new[] { (mon, (decimal?)1m), (shared, (decimal?)1m) });
    }
}
