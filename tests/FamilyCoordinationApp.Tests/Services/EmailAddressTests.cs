using FluentAssertions;
using FamilyCoordinationApp.Services;

namespace FamilyCoordinationApp.Tests.Services;

public class EmailAddressTests
{
    [Theory]
    [InlineData("june@example.test")]
    [InlineData("  June.Whitfield+family@mail.example.test ")]
    [InlineData("o'brien_7@example-mail.test")]
    [InlineData("jörg@bücher.example")]
    public void LooksLikeAddress_AcceptsAddresses(string text) =>
        EmailAddress.LooksLikeAddress(text).Should().BeTrue();

    [Theory]
    [InlineData("Grandma June")]
    [InlineData("june")]
    [InlineData("june@")]
    [InlineData("@example.test")]
    [InlineData("june@example")]
    [InlineData("june@example,test")]
    [InlineData("june@example..test")]
    [InlineData("june@example.test.")]
    [InlineData("june@@example.test")]
    [InlineData("june @example.test")]
    [InlineData("June <june@example.test>")]
    [InlineData("june@example.test, omar@example.test")]
    public void LooksLikeAddress_RefusesEverythingElse(string text) =>
        EmailAddress.LooksLikeAddress(text).Should().BeFalse();
}
