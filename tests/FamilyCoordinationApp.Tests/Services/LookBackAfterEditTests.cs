using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Entities;
using FamilyCoordinationApp.Services;
using FamilyCoordinationApp.Services.Digest;

namespace FamilyCoordinationApp.Tests.Services;

/// <summary>Look back stays true when the people needed change, and for a chore done early on the day it was added.</summary>
public class LookBackAfterEditTests
{
    private const int Avery = 1, Blake = 2;
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");
    private readonly DbContextOptions<ApplicationDbContext> _options =
        new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
    private readonly Mock<IDbContextFactory<ApplicationDbContext>> _factory = new();
    private readonly FixedTimeProvider _clock = new(Noon(1));

    public LookBackAfterEditTests()
    {
        _factory.Setup(f => f.CreateDbContextAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => TestTenancy.Context(_options, TestTenancy.Caller(1)));
        using var seed = new ApplicationDbContext(_options);
        seed.Households.Add(new Household { Id = 1, Name = "Test" });
        foreach (var (id, name) in new[] { (Avery, "Avery"), (Blake, "Blake"), (3, "Casey") })
        {
            seed.Users.Add(new User { Id = id, HouseholdId = 1, Email = $"{name}@x.com", DisplayName = name, IsWhitelisted = true });
        }
        seed.SaveChanges();
    }

    // June 2026: the 1st is a Monday. Noon Central.
    private static DateTime Noon(int day) => new(2026, 6, day, 17, 0, 0, DateTimeKind.Utc);
    private static DateOnly June(int day) => new(2026, 6, day);
    private ChoreService Service => new(_factory.Object, new ChoreStatusCalculator(), Mock.Of<IImageService>(), _clock, NullLogger<ChoreService>.Instance, TestKeys.Allocator);
    private ChoreHistoryService History => new(_factory.Object, new ChoreEquityCalculator(), Chicago, _clock);

    private static CreateChoreCommand New(RecurrenceMode mode, ChoreDaysOfWeek? days = null, int? every = null, DateOnly? due = null, int people = 1, DateOnly? firstDue = null) =>
        new("Water the plants", null, mode, every, due, days, null, EffortTier.Standard, null, null, null, RequiredCount: people, SnoozedUntil: firstDue);
    private static UpdateChoreCommand Edit(RecurrenceMode mode, ChoreDaysOfWeek? days = null, int? every = null, DateOnly? due = null, int people = 1, DateOnly? nextDue = null) =>
        new("Water the plants", null, mode, every, due, days, null, EffortTier.Standard, null, null, RequiredCount: people, SnoozedUntil: nextDue);

    private async Task CreateAt(DateTime at, CreateChoreCommand cmd)
    {
        _clock.SetUtcNow(at);
        await Service.CreateChoreAsync(1, Avery, cmd);
        await using var c = new ApplicationDbContext(_options);
        (await c.Chores.SingleAsync()).CreatedAt.Should().Be(at);
    }

    private async Task DoneAt(int day, int who)
    {
        _clock.SetUtcNow(Noon(day));
        await Service.CompleteAsync(1, 1, who, null, null, null, 0);
    }

    private async Task<List<string>> GhostsAt(int day)
    {
        _clock.SetUtcNow(Noon(day));
        return (await History.GetHistoryAsync(1, 2, Noon(day))).Ghosts.Select(g => $"{g.ExpectedLocalDate} {g.Reason}").ToList();
    }

    /// <summary>A chore one person did every day, then changed to need two people. The done days stay done.</summary>
    [Fact]
    public async Task Raising_the_people_needed_does_not_turn_done_days_into_missed_days()
    {
        await CreateAt(Noon(1), New(RecurrenceMode.Fixed, (ChoreDaysOfWeek)126)); // Mon-Sat
        for (var d = 1; d <= 5; d++) await DoneAt(d, Avery);
        await Service.UpdateChoreAsync(1, 1, Edit(RecurrenceMode.Fixed, (ChoreDaysOfWeek)126, people: 2), 0);

        (await GhostsAt(5)).Should().BeEmpty("Avery did it every day from the 1st to the 5th");
    }

    /// <summary>Days before the chore existed must not use up a completion.</summary>
    [Fact]
    public async Task A_day_before_the_chore_existed_does_not_take_a_completion()
    {
        // Mon/Wed/Fri chore added on Thursday the 4th and done that day, a day early for Friday the 5th.
        await CreateAt(Noon(4), New(RecurrenceMode.Fixed, ChoreDaysOfWeek.Monday | ChoreDaysOfWeek.Wednesday | ChoreDaysOfWeek.Friday));
        await DoneAt(4, Avery);

        (await GhostsAt(6)).Should().BeEmpty("Friday's turn was done on Thursday");
    }

    /// <summary>Lowering the people needed finishes the turn and clears a later snooze; the log must agree.</summary>
    [Fact]
    public async Task Snooze_cleared_by_lowering_people_is_also_cleared_in_the_log()
    {
        await CreateAt(Noon(1), New(RecurrenceMode.Fixed, (ChoreDaysOfWeek)126, people: 2));
        await DoneAt(1, Avery);
        _clock.SetUtcNow(Noon(2));
        await Service.SnoozeAsync(1, 1, Avery, June(12), 0);
        _clock.SetUtcNow(Noon(3));
        var saved = await Service.UpdateChoreAsync(1, 1, Edit(RecurrenceMode.Fixed, (ChoreDaysOfWeek)126, people: 1, nextDue: June(12)), 0);

        saved.SnoozedUntil.Should().BeNull();
        (await GhostsAt(9)).Where(g => g.StartsWith("2026-06-08", StringComparison.Ordinal)).Should().Equal("2026-06-08 slipped");
    }

}
