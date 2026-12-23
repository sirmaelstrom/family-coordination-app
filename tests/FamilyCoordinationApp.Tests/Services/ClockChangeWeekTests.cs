using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Entities;
using FamilyCoordinationApp.Services;
using FamilyCoordinationApp.Services.Digest;

namespace FamilyCoordinationApp.Tests.Services;

/// <summary>The list of weeks must hold each week once, also in the weeks after a clock change.</summary>
public class ClockChangeWeekTests
{
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");

    [Theory]
    // Sunday 2026-11-15, 11:30 pm Central, two weeks after the clocks went back.
    [InlineData("2026-11-16T05:30:00Z", "2026-10-19 2026-10-26 2026-11-02 2026-11-09")]
    // Monday 2027-03-15, 00:30 am Central, the day after the clocks went forward.
    [InlineData("2027-03-15T05:30:00Z", "2027-02-22 2027-03-01 2027-03-08 2027-03-15")]
    public async Task Each_week_is_listed_once(string now, string weeks)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var asOf = DateTimeOffset.Parse(now).UtcDateTime;
        await using (var seed = new ApplicationDbContext(options))
        {
            seed.Households.Add(new Household { Id = 1, Name = "Test" });
            seed.Users.Add(new User { Id = 1, HouseholdId = 1, Email = "a@x.com", DisplayName = "Avery", IsWhitelisted = true });
            await seed.SaveChangesAsync();
        }
        var factory = new Mock<IDbContextFactory<ApplicationDbContext>>();
        factory.Setup(f => f.CreateDbContextAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => TestTenancy.Context(options, TestTenancy.Caller(1)));
        var history = new ChoreHistoryService(factory.Object, new ChoreEquityCalculator(), Chicago, TimeProvider.System);
        var recap = new ChoreRecapService(factory.Object, new ChoreEquityCalculator(), new ChoreStatusCalculator(), new DigestBuilder(), Chicago, TimeProvider.System, history);

        (await history.GetHistoryAsync(1, 4, asOf)).Weeks.Select(w => w.WeekStartLocal).Should().Equal(weeks.Split(' '));
        (await recap.GetRecapAsync(1, 4, asOf)).Trend.Select(t => t.WeekStartLocal).Should().Equal(weeks.Split(' '));
    }

    [Fact]
    public void Digest_set_for_1_am_is_sent_once_on_the_night_the_clocks_go_back()
    {
        // 2026-11-01: 1:07 am happens twice, at 06:07Z and 07:07Z.
        var first = new DateTime(2026, 11, 1, 6, 7, 0, DateTimeKind.Utc);
        DigestDue.IsDue(DayOfWeek.Sunday, 1, first.AddDays(-7), first, Chicago).Should().BeTrue();

        DigestDue.IsDue(DayOfWeek.Sunday, 1, lastSentAt: first, now: first.AddHours(1), Chicago).Should().BeFalse();
    }
}
