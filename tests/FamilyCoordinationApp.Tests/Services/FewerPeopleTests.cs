using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Entities;
using FamilyCoordinationApp.Services;
using FamilyCoordinationApp.Services.Digest;

namespace FamilyCoordinationApp.Tests.Services;

/// <summary>Lowering how many people a chore needs must finish it when enough people have already done their part.</summary>
public class FewerPeopleTests
{
    private const int Avery = 1, Blake = 2, Casey = 3;
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");
    private readonly DbContextOptions<ApplicationDbContext> _options =
        new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
    private readonly Mock<IDbContextFactory<ApplicationDbContext>> _factory = new();
    private readonly FixedTimeProvider _clock = new(Noon(1));

    public FewerPeopleTests()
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
    [InlineData(3, 2)]
    [InlineData(2, 1)]
    public async Task Lowering_the_number_to_what_is_already_done_finishes_the_chore(int people, int lowered)
    {
        await Service.CreateChoreAsync(1, Avery, New(RecurrenceMode.Flexible, every: 7, people: people));
        for (var user = 1; user <= lowered; user++)
        {
            _clock.SetUtcNow(Noon(2 + user));
            await Service.CompleteAsync(1, 1, user, null, null, null, 0);
        }
        _clock.SetUtcNow(Noon(6));

        var chore = await Service.UpdateChoreAsync(1, 1, Edit(RecurrenceMode.Flexible, every: 7, people: lowered), 0);

        chore.LastCompletedAt.Should().Be(Noon(2 + lowered), "the last person did their part then, not when the chore was edited");
        (await Board.GetBoardAsync(1, Avery, Noon(6))).Chores.Single().DueState.Should().Be(DueState.NotDue);
    }

    [Fact]
    public async Task Lowering_the_number_but_not_far_enough_leaves_it_open()
    {
        await Service.CreateChoreAsync(1, Avery, New(RecurrenceMode.Flexible, every: 7, people: 3));
        await Service.CompleteAsync(1, 1, Avery, null, null, null, 0);

        (await Service.UpdateChoreAsync(1, 1, Edit(RecurrenceMode.Flexible, every: 7, people: 2), 0)).LastCompletedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_new_next_due_date_in_the_same_edit_is_kept()
    {
        await Service.CreateChoreAsync(1, Avery, New(RecurrenceMode.Flexible, every: 7, people: 2));
        await Service.CompleteAsync(1, 1, Avery, null, null, null, 0);

        var chore = await Service.UpdateChoreAsync(1, 1, Edit(RecurrenceMode.Flexible, every: 7, people: 1, nextDue: June(20)), 0);

        chore.SnoozedUntil.Should().Be(June(20));
    }
}
