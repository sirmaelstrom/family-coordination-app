using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Entities;
using FamilyCoordinationApp.Services;
using FamilyCoordinationApp.Services.Digest;

namespace FamilyCoordinationApp.Tests.Services;

/// <summary>Days before a chore was first due are not days the family missed.</summary>
public class FirstDueLookBackTests
{
    private const int Avery = 1, Blake = 2, Casey = 3;
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");
    private readonly DbContextOptions<ApplicationDbContext> _options =
        new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
    private readonly Mock<IDbContextFactory<ApplicationDbContext>> _factory = new();
    private readonly FixedTimeProvider _clock = new(Noon(1));

    public FirstDueLookBackTests()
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
    private ChoreHistoryService History => new(_factory.Object, new ChoreEquityCalculator(), Chicago, _clock);

    private static CreateChoreCommand New(RecurrenceMode mode, ChoreDaysOfWeek? days = null, int? every = null, DateOnly? due = null, int people = 1, DateOnly? firstDue = null) =>
        new("Water the plants", null, mode, every, due, days, null, EffortTier.Standard, null, null, null, RequiredCount: people, SnoozedUntil: firstDue);
    private static UpdateChoreCommand Edit(RecurrenceMode mode, ChoreDaysOfWeek? days = null, int? every = null, DateOnly? due = null, int people = 1, DateOnly? nextDue = null) =>
        new("Water the plants", null, mode, every, due, days, null, EffortTier.Standard, null, null, RequiredCount: people, SnoozedUntil: nextDue);

    [Fact]
    public async Task Days_before_the_first_due_date_are_not_called_missed_after_it_is_done()
    {
        // Added on Monday the 1st for Monday to Saturday, "first due" Friday the 5th, done on the 5th and 6th.
        await Service.CreateChoreAsync(1, Avery, New(RecurrenceMode.Fixed, (ChoreDaysOfWeek)126, firstDue: June(5)));
        _clock.SetUtcNow(Noon(5));
        await Service.CompleteAsync(1, 1, Avery, null, null, null, 0);
        _clock.SetUtcNow(Noon(6));
        await Service.CompleteAsync(1, 1, Avery, null, null, null, 0);

        (await History.GetHistoryAsync(1, 1, Noon(6))).Ghosts
            .Where(g => string.CompareOrdinal(g.ExpectedLocalDate, "2026-06-05") < 0).Should().NotContain(g => g.Reason == "slipped");
    }

    [Fact]
    public async Task Days_put_off_from_the_edit_sheet_are_not_called_missed_after_it_is_done()
    {
        await Service.CreateChoreAsync(1, Avery, New(RecurrenceMode.Fixed, (ChoreDaysOfWeek)126));
        await Service.CompleteAsync(1, 1, Avery, null, null, null, 0);
        _clock.SetUtcNow(Noon(2));
        await Service.UpdateChoreAsync(1, 1, Edit(RecurrenceMode.Fixed, (ChoreDaysOfWeek)126, nextDue: June(6)), 0);
        _clock.SetUtcNow(Noon(6));
        await Service.CompleteAsync(1, 1, Avery, null, null, null, 0);

        (await History.GetHistoryAsync(1, 1, Noon(6))).Ghosts
            .Where(g => string.CompareOrdinal(g.ExpectedLocalDate, "2026-06-05") < 0).Should().NotContain(g => g.Reason == "slipped");
    }
}
