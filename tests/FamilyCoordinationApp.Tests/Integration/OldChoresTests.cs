using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace FamilyCoordinationApp.Tests.Integration;

/// <summary>
/// The old one-off chores Home asks about, and both answers, through the real endpoints and Postgres. The app's clock
/// stands at local Sunday 2026-06-07, so 60 days ago is 2026-04-08.
/// </summary>
[Trait("kind", "integration")]
public sealed class OldChoresTests(PostgresContainerFixture postgres) : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    private const int A = ChoresWebAppFactory.HouseholdAId;
    private const int B = ChoresWebAppFactory.HouseholdBId;
    private static readonly DateOnly Today = new(2026, 6, 7);
    private static readonly DateTime LongAgo = new(2025, 11, 3, 15, 0, 0, DateTimeKind.Utc);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ChoresWebAppFactory _factory = new(postgres);

    public Task InitializeAsync() => _factory.EnsureSeededAsync();
    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private HttpClient ClientA => _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);
    private HttpClient ClientB => _factory.CreateClientAs(ChoresWebAppFactory.UserBEmail);

    private sealed record Old(int id, string name, string? dueOn, string addedOn, uint version);
    private sealed record Home(List<Old> oldChores);

    private static async Task<List<Old>> AskedAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<Home>("/api/dashboard", Json))!.oldChores;

    private ApplicationDbContext Db() => new PostgresDbContextFactory(_factory.ConnectionString).CreateDbContext();

    private async Task SeedAsync(int household, int id, string name, DateOnly? due, Action<Chore>? change = null)
    {
        var chore = new Chore
        {
            HouseholdId = household,
            ChoreId = id,
            Name = name,
            RecurrenceMode = RecurrenceMode.OneOff,
            AnchorDate = due,
            EffortTier = EffortTier.Standard,
            EffortPoints = ChoreEffort.PointsFor(EffortTier.Standard),
            Status = ChoreStatus.Active,
            EnteredByUserId = household == A ? ChoresWebAppFactory.UserAId : ChoresWebAppFactory.UserBId,
            AssignmentKind = AssignmentKind.None,
            CreatedAt = LongAgo,
        };
        change?.Invoke(chore);
        await using var db = Db();
        db.Chores.Add(chore);
        await db.SaveChangesAsync();
    }

    private static Task<HttpResponseMessage> KeepAsync(HttpClient client, int id, uint version) =>
        client.PostAsJsonAsync($"/api/chores/{id}/keep", new { version }, Json);

    private static Task<HttpResponseMessage> DeleteAsync(HttpClient client, int id, uint version) =>
        client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, $"/api/chores/{id}") { Content = JsonContent.Create(new { version }) });

    [Fact]
    public async Task AsksFromTheSixtiethDay_LongestWaitingFirst()
    {
        await SeedAsync(A, 10, "59 days", Today.AddDays(-59));
        await SeedAsync(A, 11, "60 days", Today.AddDays(-60));
        await SeedAsync(A, 12, "Long ago", Today.AddDays(-200));

        // 04:59Z on April 9 is still the 8th for this household; one minute later is the 9th.
        var midnight = new DateTime(2026, 4, 9, 5, 0, 0, DateTimeKind.Utc);
        await SeedAsync(A, 13, "No due date, 60 days", null, c => c.CreatedAt = midnight.AddMinutes(-1));
        await SeedAsync(A, 14, "No due date, 59 days", null, c => c.CreatedAt = midnight);

        // Added yesterday with an old date on it.
        await SeedAsync(A, 15, "New", Today.AddDays(-200), c => c.CreatedAt = ChoresWebAppFactory.FixedNowUtc.AddDays(-1));

        var asked = await AskedAsync(ClientA);

        asked.Select(c => c.name).Should().Equal("Long ago", "60 days", "No due date, 60 days");
        asked[1].dueOn.Should().Be("2026-04-08");
        asked[2].dueOn.Should().BeNull();
        asked[2].addedOn.Should().Be("2026-04-08");
    }

    [Fact]
    public async Task DoesNotAskAboutAChoreThatRepeats_IsDone_OrWasTouchedSince()
    {
        var due = Today.AddDays(-100);
        await SeedAsync(A, 10, "Repeats", due, c => { c.RecurrenceMode = RecurrenceMode.Flexible; c.IntervalDays = 7; });
        await SeedAsync(A, 11, "Done", due, c => c.Status = ChoreStatus.Done);
        await SeedAsync(A, 12, "Archived", due, c => c.Status = ChoreStatus.Archived);
        await SeedAsync(A, 13, "Put off to next week", due, c => c.SnoozedUntil = Today.AddDays(7));
        await SeedAsync(A, 14, "Put off to last week", due, c => c.SnoozedUntil = Today.AddDays(-7));
        await SeedAsync(A, 15, "Half done", due, c => { c.RequiredCount = 2; c.LastContributionAt = ChoresWebAppFactory.FixedNowUtc.AddDays(-5); });

        (await AskedAsync(ClientA)).Should().BeEmpty();
    }

    [Fact]
    public async Task AskingChangesNothing_UntilSomeoneAnswers()
    {
        await SeedAsync(A, 10, "Fix the gate", Today.AddDays(-300));

        var first = await AskedAsync(ClientA);
        var second = await AskedAsync(ClientA);

        second.Should().Equal(first);
        await using var db = Db();
        (await db.Chores.SingleAsync(c => c.HouseholdId == A && c.ChoreId == 10)).Status.Should().Be(ChoreStatus.Active);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Keep_StopsTheQuestionForSixtyDays_AndLeavesTheChoreAsItWas(bool hasDue, bool wasSnoozed)
    {
        await SeedAsync(A, 10, "Fix the gate", hasDue ? Today.AddDays(-100) : null, c =>
        {
            c.SnoozedUntil = wasSnoozed ? Today.AddDays(-90) : null;
            c.AssignmentKind = AssignmentKind.Assigned;
            c.AssigneeUserId = ChoresWebAppFactory.UserA2Id;
        });
        var asked = (await AskedAsync(ClientA)).Should().ContainSingle().Subject;

        (await KeepAsync(ClientA, 10, asked.version)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await AskedAsync(ClientA)).Should().BeEmpty();
        await using (var db = Db())
        {
            var chore = await db.Chores.SingleAsync(c => c.HouseholdId == A && c.ChoreId == 10);
            chore.Status.Should().Be(ChoreStatus.Active);
            chore.AnchorDate.Should().Be(hasDue ? Today.AddDays(-100) : null);
            chore.SnoozedUntil.Should().Be(wasSnoozed ? Today.AddDays(-90) : null);
            chore.AssigneeUserId.Should().Be(ChoresWebAppFactory.UserA2Id);
            var row = await db.ChoreSnoozeEvents.SingleAsync(e => e.HouseholdId == A && e.ChoreId == 10);
            row.SetByUserId.Should().Be(ChoresWebAppFactory.UserAId);
            row.SnoozedUntil.Should().Be(chore.SnoozedUntil);

            // Move the answer back in time instead of the clock forward: 59 days, then 60.
            row.SetAt = ChoresWebAppFactory.FixedNowUtc.AddDays(-59);
            await db.SaveChangesAsync();
            (await AskedAsync(ClientA)).Should().BeEmpty();
            row.SetAt = ChoresWebAppFactory.FixedNowUtc.AddDays(-60);
            await db.SaveChangesAsync();
        }
        (await AskedAsync(ClientA)).Should().ContainSingle().Which.id.Should().Be(10);

        // The pages that read the snooze history still answer.
        (await ClientA.GetAsync("/api/chores/ledger")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ClientA.GetAsync("/api/chores/recap")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task AnAnswerToAnOlderCopy_IsRefused_AndRecordsNothing()
    {
        await SeedAsync(A, 10, "Fix the gate", Today.AddDays(-100));
        var shown = (await AskedAsync(ClientA)).Single().version;
        (await KeepAsync(ClientA, 10, shown)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await KeepAsync(ClientA, 10, shown)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await DeleteAsync(ClientA, 10, shown)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        await using var db = Db();
        (await db.ChoreSnoozeEvents.CountAsync(e => e.HouseholdId == A && e.ChoreId == 10)).Should().Be(1);
        (await db.Chores.AnyAsync(c => c.HouseholdId == A && c.ChoreId == 10)).Should().BeTrue();
    }

    [Fact]
    public async Task KeepAndDeleteAtOnce_OneWins_AndTheOtherIsToldSo()
    {
        for (var id = 20; id < 30; id++)
        {
            await SeedAsync(A, id, $"Chore {id}", Today.AddDays(-100));
        }

        foreach (var chore in await AskedAsync(ClientA))
        {
            var answers = await Task.WhenAll(KeepAsync(ClientA, chore.id, chore.version), DeleteAsync(ClientA, chore.id, chore.version));

            answers.Count(r => r.IsSuccessStatusCode).Should().Be(1);
            answers.Single(r => !r.IsSuccessStatusCode).StatusCode
                .Should().BeOneOf(HttpStatusCode.Conflict, HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public async Task OnlyAnOpenOneOffChoreCanBeKept()
    {
        await SeedAsync(A, 10, "Done", Today.AddDays(-100), c => c.Status = ChoreStatus.Done);
        await SeedAsync(A, 11, "Repeats", null, c => { c.RecurrenceMode = RecurrenceMode.Flexible; c.IntervalDays = 7; });

        foreach (var id in new[] { 10, 11 })
        {
            (await KeepAsync(ClientA, id, version: 1)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }

    [Fact]
    public async Task TwoHouseholdsAtOnce_EachIsAskedAboutItsOwn_EvenUnderTheSameNumber()
    {
        // The same chore number in both homes. B's is kept, which must not quiet A's.
        await SeedAsync(A, 40, "Fix the gate", Today.AddDays(-100));
        await SeedAsync(B, 40, "Paint the fence", Today.AddDays(-100));
        await SeedAsync(B, 41, "Clear the shed", Today.AddDays(-90));
        var ofB = await AskedAsync(ClientB);
        (await KeepAsync(ClientB, 40, ofB.Single(c => c.id == 40).version)).StatusCode.Should().Be(HttpStatusCode.OK);

        var answers = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => AskedAsync(i % 2 == 0 ? ClientA : ClientB)));

        for (var i = 0; i < answers.Length; i++)
        {
            answers[i].Select(c => c.name).Should().Equal(i % 2 == 0 ? "Fix the gate" : "Clear the shed");
        }

        // A caller can neither keep nor delete the other home's chore, even with its right version.
        var shed = ofB.Single(c => c.id == 41);
        (await KeepAsync(ClientA, 41, shed.version)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await DeleteAsync(ClientA, 41, shed.version)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AskedAsync(ClientB)).Should().ContainSingle().Which.version.Should().Be(shed.version);
    }

    [Fact]
    public async Task Keep_NeedsASignedInMember()
    {
        (await KeepAsync(_factory.CreateAnonymousClient(), 1, version: 1)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
