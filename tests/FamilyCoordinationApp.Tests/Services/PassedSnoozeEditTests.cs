using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Entities;
using FamilyCoordinationApp.Services;
using FamilyCoordinationApp.Services.Digest;
using FamilyCoordinationApp.Tenancy;
using Microsoft.AspNetCore.Http;
using System.Reflection;
using FamilyCoordinationApp.Endpoints;

namespace FamilyCoordinationApp.Tests.Services;

/// <summary>Editing a chore must not undo a snooze that has already run out.</summary>
public class PassedSnoozeEditTests
{
    private const int Avery = 1, Blake = 2, Casey = 3;
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");
    private readonly DbContextOptions<ApplicationDbContext> _options =
        new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
    private readonly Mock<IDbContextFactory<ApplicationDbContext>> _factory = new();
    private readonly FixedTimeProvider _clock = new(Noon(1));

    public PassedSnoozeEditTests()
    {
        _factory.Setup(f => f.CreateDbContextAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => TestTenancy.Context(_options, TestTenancy.Caller(1)));
        using var seed = new ApplicationDbContext(_options);
        seed.Households.Add(new Household { Id = 1, Name = "Test" });
        foreach (var (id, name) in new[] { (Avery, "Avery"), (Blake, "Blake"), (Casey, "Casey") })
        {
            seed.Users.Add(new User { Id = id, HouseholdId = 1, Email = $"{name}@x.com", DisplayName = name, IsWhitelisted = true });
        }
        seed.SaveChanges();
    }

    /// <summary>Noon Central on a day of June 2026 (the 1st is a Monday).</summary>
    private static DateTime Noon(int day) => new(2026, 6, day, 17, 0, 0, DateTimeKind.Utc);
    private static DateOnly June(int day) => new(2026, 6, day);

    private ChoreService Service => new(_factory.Object, new ChoreStatusCalculator(), Mock.Of<IImageService>(), _clock, NullLogger<ChoreService>.Instance, TestKeys.Allocator);
    private ChoreBoardService Board => new(_factory.Object, new ChoreStatusCalculator(), Chicago, _clock);

    private static CreateChoreCommand New(RecurrenceMode mode, ChoreDaysOfWeek? days = null, int? every = null, DateOnly? due = null, int people = 1, DateOnly? firstDue = null) =>
        new("Water the plants", null, mode, every, due, days, null, EffortTier.Standard, null, null, null, RequiredCount: people, SnoozedUntil: firstDue);
    private static UpdateChoreCommand Edit(RecurrenceMode mode, ChoreDaysOfWeek? days = null, int? every = null, DateOnly? due = null, int people = 1, DateOnly? nextDue = null) =>
        new("Water the plants", null, mode, every, due, days, null, EffortTier.Standard, null, null, RequiredCount: people, SnoozedUntil: nextDue);

    [Fact]
    public async Task Renaming_a_chore_after_its_snooze_ran_out_saves_and_does_not_make_it_overdue()
    {
        // Every Wednesday. Done on the 3rd; on Wednesday the 10th it was put off to Friday the 12th, so that turn is skipped.
        await Service.CreateChoreAsync(1, Avery, New(RecurrenceMode.Fixed, ChoreDaysOfWeek.Wednesday));
        _clock.SetUtcNow(Noon(3));
        await Service.CompleteAsync(1, 1, Avery, null, null, null, 0);
        _clock.SetUtcNow(Noon(10));
        await Service.SnoozeAsync(1, 1, Avery, June(12), 0);
        _clock.SetUtcNow(Noon(13));
        (await Board.GetBoardAsync(1, Avery, Noon(13))).Chores.Single().DueState.Should().Be(DueState.Scheduled);

        (await PutAsync(June(12))).Should().Be(200, "the date is the one already stored, not a new date in the past");
        (await Board.GetBoardAsync(1, Avery, Noon(13))).Chores.Single().DueState.Should().Be(DueState.Scheduled);
    }

    [Fact]
    public async Task A_new_date_in_the_past_is_still_refused()
    {
        await Service.CreateChoreAsync(1, Avery, New(RecurrenceMode.Fixed, ChoreDaysOfWeek.Wednesday));
        _clock.SetUtcNow(Noon(13));

        (await PutAsync(June(12))).Should().Be(400);
    }

    private async Task<int> PutAsync(DateOnly? floor)
    {
        var request = new ChoresEndpoints.UpdateChoreRequest("Water the ferns", null, RecurrenceMode.Fixed, null, null, ChoreDaysOfWeek.Wednesday, null,
            EffortTier.Standard, null, null, 0, SnoozedUntil: floor);
        var handler = typeof(ChoresEndpoints).GetMethod("UpdateChore", BindingFlags.NonPublic | BindingFlags.Static)!;
        var result = await (Task<IResult>)handler.Invoke(null,
            [1, request, new CallerScope(1, Avery), Service, Board, _clock, Chicago, new HouseholdClock(_clock, Chicago), _factory.Object, CancellationToken.None])!;
        return ((IStatusCodeHttpResult)result).StatusCode!.Value;
    }
}
