using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Entities;
using FamilyCoordinationApp.Services;

namespace FamilyCoordinationApp.Tests.Services;

/// <summary>A repeat too long for the calendar must be refused: once Done, it stopped the whole board from loading.</summary>
public class LongRepeatChoreTests
{
    private const int Avery = 1, Blake = 2, Casey = 3;
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");
    private readonly DbContextOptions<ApplicationDbContext> _options =
        new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
    private readonly Mock<IDbContextFactory<ApplicationDbContext>> _factory = new();
    private readonly FixedTimeProvider _clock = new(Noon(1));

    public LongRepeatChoreTests()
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

    [Theory]
    [InlineData(3_651)]
    [InlineData(9_999_999)]
    [InlineData(int.MaxValue)]
    public async Task A_repeat_longer_than_ten_years_is_refused_when_adding_and_editing(int days)
    {
        await Service.Invoking(s => s.CreateChoreAsync(1, Avery, New(RecurrenceMode.Flexible, every: days)))
            .Should().ThrowAsync<ChoreValidationException>();

        await Service.CreateChoreAsync(1, Avery, New(RecurrenceMode.Flexible, every: 7));
        await Service.Invoking(s => s.UpdateChoreAsync(1, 1, Edit(RecurrenceMode.Flexible, every: days), 0))
            .Should().ThrowAsync<ChoreValidationException>();
    }

    [Fact]
    public async Task The_longest_repeat_still_loads_on_the_board_after_done()
    {
        await Service.CreateChoreAsync(1, Avery, New(RecurrenceMode.Flexible, every: 3_650));
        await Service.CompleteAsync(1, 1, Avery, null, null, null, 0);

        (await Board.GetBoardAsync(1, Avery, Noon(2))).Chores.Should().ContainSingle();
    }
}
