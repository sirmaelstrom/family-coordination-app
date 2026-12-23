using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Entities;
using FamilyCoordinationApp.Services;
using FamilyCoordinationApp.Services.Digest;

namespace FamilyCoordinationApp.Tests.Services;

/// <summary>A repeating chore changed to "Just once" must still come due on its date.</summary>
public class RepeatToOnceTests
{
    private const int Avery = 1, Blake = 2, Casey = 3;
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");
    private readonly DbContextOptions<ApplicationDbContext> _options =
        new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
    private readonly Mock<IDbContextFactory<ApplicationDbContext>> _factory = new();
    private readonly FixedTimeProvider _clock = new(Noon(1));

    public RepeatToOnceTests()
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
    public async Task A_repeating_chore_changed_to_just_once_comes_due_on_its_date()
    {
        await Service.CreateChoreAsync(1, Avery, New(RecurrenceMode.Flexible, every: 7));
        _clock.SetUtcNow(Noon(2));
        await Service.CompleteAsync(1, 1, Avery, null, null, null, 0);
        _clock.SetUtcNow(Noon(3));
        await Service.UpdateChoreAsync(1, 1, Edit(RecurrenceMode.OneOff, due: June(10)), 0);

        var due = (await Board.GetBoardAsync(1, Avery, Noon(10))).Chores.Single();
        due.DueState.Should().Be(DueState.DueToday);
        (await Board.GetHomeStatsAsync(1, Avery, Noon(10))).DueToday.Should().Be(1);
        (await Board.GetBoardAsync(1, Avery, Noon(12))).Chores.Single().DueState.Should().Be(DueState.Overdue);
    }

    [Fact]
    public async Task Once_done_it_leaves_the_board()
    {
        await Service.CreateChoreAsync(1, Avery, New(RecurrenceMode.OneOff, due: June(3)));
        await Service.CompleteAsync(1, 1, Avery, null, null, null, 0);

        (await Board.GetBoardAsync(1, Avery, Noon(4))).Chores.Should().BeEmpty();
        (await Board.GetHomeStatsAsync(1, Avery, Noon(4))).Overdue.Should().Be(0);
    }
}
