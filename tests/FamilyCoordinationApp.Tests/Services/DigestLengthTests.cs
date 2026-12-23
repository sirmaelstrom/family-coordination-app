using FluentAssertions;
using FamilyCoordinationApp.Services.Digest;

namespace FamilyCoordinationApp.Tests.Services;

/// <summary>Discord answers 400 to an embed field value over 1,024 characters, so a longer digest never arrives.</summary>
public class DigestLengthTests
{
    [Fact]
    public void A_long_needs_attention_list_fits_in_a_discord_field_and_says_how_many_are_left_out()
    {
        var names = Enumerable.Range(1, 45).Select(i => $"Wipe down the kitchen shelf {i}").ToList();
        var model = new DigestModel("Test house knocked out 3 chores this week", 3, 6, [], names, 0);

        var field = DiscordWebhookDigestSender.BuildPayload(model).Embeds.Single().Fields.Single();

        field.Value.Length.Should().BeLessThanOrEqualTo(1024);
        var shown = field.Value.Split('\n').Count(l => l.StartsWith("• Wipe", StringComparison.Ordinal));
        field.Value.Should().EndWith($"…and {45 - shown} more");
    }

    [Fact]
    public void A_short_list_is_unchanged()
    {
        var model = new DigestModel("Headline", 3, 6, [], ["Dishes", "Bins"], 0);

        DiscordWebhookDigestSender.BuildPayload(model).Embeds.Single().Fields.Single().Value.Should().Be("• Dishes\n• Bins");
    }
}
