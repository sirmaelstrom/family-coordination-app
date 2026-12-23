using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Entities;
using FamilyCoordinationApp.Services;
using FamilyCoordinationApp.Services.Digest;

namespace FamilyCoordinationApp.Tests.Services;

/// <summary>Look back must name the day that was really skipped, and only that day.</summary>
public class LookBackTruthTests
{
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");
    // Sunday 2026-06-14, 8 pm Central. The week list starts Monday 2026-06-08 (weeks: 1) or 2026-06-01 (weeks: 2).
    private static readonly DateTime Now = At(new DateOnly(2026, 6, 14), 20);

    private readonly DbContextOptions<ApplicationDbContext> _options =
        new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

    private static DateTime At(DateOnly day, int hour) =>
        TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(hour, 0)), Chicago);

    private static DateOnly June(int day) => new(2026, 6, day);

    private async Task<ChoreHistoryResult> LookBackAsync(Chore chore, params (int User, DateOnly Day)[] done)
    {
        await using (var seed = new ApplicationDbContext(_options))
        {
            seed.Households.Add(new Household { Id = 1, Name = "Test" });
            seed.Users.Add(new User { Id = 1, HouseholdId = 1, Email = "a@x.com", DisplayName = "Avery", IsWhitelisted = true });
            seed.Users.Add(new User { Id = 2, HouseholdId = 1, Email = "b@x.com", DisplayName = "Blake", IsWhitelisted = true });
            (chore.HouseholdId, chore.ChoreId, chore.Name, chore.EnteredByUserId) = (1, 1, "Feed the cat", 1);
            chore.CreatedAt = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            seed.Chores.Add(chore);
            var id = 0;
            seed.ChoreCompletions.AddRange(done.Select(d => new ChoreCompletion
            {
                HouseholdId = 1, ChoreId = 1, CompletionId = ++id, CompletedByUserId = d.User, CompletedAt = At(d.Day, 18),
            }));
            await seed.SaveChangesAsync();
        }
        var factory = new Mock<IDbContextFactory<ApplicationDbContext>>();
        factory.Setup(f => f.CreateDbContextAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => TestTenancy.Context(_options, TestTenancy.Caller(1)));
        return await new ChoreHistoryService(factory.Object, new ChoreEquityCalculator(), Chicago, TimeProvider.System)
            .GetHistoryAsync(1, weeks: 1, Now);
    }

    [Fact]
    public async Task Mon_wed_fri_chore_skipped_on_wednesday_shows_wednesday_and_not_friday()
    {
        var days = new[] { 1, 3, 5, 8, 12 }.Select(d => (1, June(d))).ToArray(); // not Wednesday the 10th

        var result = await LookBackAsync(
            new Chore
            {
                RecurrenceMode = RecurrenceMode.Fixed, LastCompletedAt = At(June(12), 18),
                DaysOfWeek = ChoreDaysOfWeek.Monday | ChoreDaysOfWeek.Wednesday | ChoreDaysOfWeek.Friday,
            }, days);

        result.Ghosts.Select(g => g.ExpectedLocalDate).Should().Equal("2026-06-10");
    }

    [Fact]
    public async Task Sun_mon_chore_skipped_on_the_first_day_of_the_window_still_shows_it()
    {
        // Skipped Monday the 8th, the first day shown. Sunday the 7th's completion belongs to Sunday.
        var days = new[] { 1, 7, 14 }.Select(d => (1, June(d))).ToArray();

        var result = await LookBackAsync(
            new Chore { RecurrenceMode = RecurrenceMode.Fixed, DaysOfWeek = ChoreDaysOfWeek.Sunday | ChoreDaysOfWeek.Monday, LastCompletedAt = At(June(14), 18) }, days);

        result.Ghosts.Select(g => g.ExpectedLocalDate).Should().Equal("2026-06-08");
    }

    [Fact]
    public async Task Two_person_chore_the_second_persons_row_does_not_cover_a_skipped_day()
    {
        // Mon/Tue/Wed chore for two. Both did it Monday and Wednesday; nobody did Tuesday.
        var result = await LookBackAsync(
            new Chore
            {
                RecurrenceMode = RecurrenceMode.Fixed, RequiredCount = 2, LastCompletedAt = At(June(10), 18),
                DaysOfWeek = ChoreDaysOfWeek.Monday | ChoreDaysOfWeek.Tuesday | ChoreDaysOfWeek.Wednesday,
            },
            (1, June(8)), (2, June(8)), (1, June(10)), (2, June(10)));

        result.Ghosts.Select(g => g.ExpectedLocalDate).Should().Equal("2026-06-09");
    }

    [Fact]
    public async Task Two_person_chore_done_by_only_one_person_is_not_done()
    {
        // Needs two people on Wednesday; only Avery turned up, so the board still shows it unfinished.
        var result = await LookBackAsync(
            new Chore { RecurrenceMode = RecurrenceMode.Fixed, RequiredCount = 2, DaysOfWeek = ChoreDaysOfWeek.Wednesday, LastCompletedAt = null },
            (1, June(10)));

        result.Ghosts.Select(g => g.ExpectedLocalDate).Should().Equal("2026-06-10");
    }

    [Fact]
    public async Task Every_one_day_chore_the_last_completion_does_not_cover_the_next_day()
    {
        // "Every 1 day", last done Wednesday the 10th: 11, 12, 13 and 14 were all due and not done.
        var result = await LookBackAsync(
            new Chore { RecurrenceMode = RecurrenceMode.Flexible, IntervalDays = 1, LastCompletedAt = At(June(10), 18) },
            (1, June(8)), (1, June(9)), (1, June(10)));

        result.Ghosts.Select(g => g.ExpectedLocalDate).Should().Contain("2026-06-11");
    }
}
