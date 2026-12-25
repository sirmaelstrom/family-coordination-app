using System.Net;
using FluentAssertions;
using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Entities;
using FamilyCoordinationApp.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace FamilyCoordinationApp.Tests.Integration;

/// <summary>
/// End-to-end proof that <c>/uploads/*</c> is authorization-gated through the REAL middleware pipeline (A5).
///
/// <para>This is the test the change actually needs. The defect was a PIPELINE ORDERING bug —
/// <c>UseStaticFiles()</c> ran before <c>UseAuthentication()</c>, so household photos were served anonymously —
/// and no unit test can see pipeline ordering. <see cref="Anonymous_CannotReadAnUploadThatExists"/> is also the
/// regression pin for the second door: if <c>UseStaticFiles</c> OR <c>MapStaticAssets</c> ever serves
/// <c>wwwroot/uploads</c> again, the anonymous request returns 200 and this fails.</para>
///
/// <para>Files are written under the host's real <c>WebRootPath</c> and removed in <c>Dispose</c>. Nothing may
/// be committed under <c>wwwroot/uploads/</c> — a file present there at publish time becomes an anonymous
/// literal <c>MapStaticAssets</c> endpoint that outranks the gated route.</para>
/// </summary>
[Trait("kind", "integration")]
public sealed class UploadsGateIntegrationTests(PostgresContainerFixture postgres) : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    private readonly ChoresWebAppFactory _factory = new(postgres);
    private readonly List<string> _writtenFiles = [];
    private string _webRoot = string.Empty;

    private const string HouseholdAFile = "aaaaaaaa-0000-0000-0000-00000000000a.jpg";
    private const string HouseholdBFile = "bbbbbbbb-0000-0000-0000-00000000000b.jpg";
    private const string HouseholdBChorePhoto = "bbbbbbbb-0000-0000-0000-00000000000c.jpg";

    public async Task InitializeAsync()
    {
        await _factory.EnsureSeededAsync();

        _webRoot = _factory.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;

        WriteUpload(ChoresWebAppFactory.HouseholdAId, HouseholdAFile);
        WriteUpload(ChoresWebAppFactory.HouseholdBId, HouseholdBFile);
        WriteUpload(ChoresWebAppFactory.HouseholdBId, HouseholdBChorePhoto);
    }

    public async Task DisposeAsync()
    {
        foreach (var file in _writtenFiles)
        {
            try { File.Delete(file); } catch { /* best-effort cleanup */ }
        }
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Anonymous_CannotReadAnUploadThatExists()
    {
        // THE REGRESSION PIN. Before the gate this returned 200 with the image bytes — measured on a running
        // stack at 538,155 bytes. It must never be 200 again, by any serving path.
        using var client = _factory.CreateAnonymousClient();

        var response = await client.GetAsync($"/uploads/{ChoresWebAppFactory.HouseholdAId}/{HouseholdAFile}");

        response.StatusCode.Should().NotBe(HttpStatusCode.OK);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task OwnHouseholdUpload_IsServed_WithPrivateCaching()
    {
        using var client = _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);

        var response = await client.GetAsync($"/uploads/{ChoresWebAppFactory.HouseholdAId}/{HouseholdAFile}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("image/jpeg");
        // Authorized per-caller: no shared cache may retain it.
        response.Headers.CacheControl!.Private.Should().BeTrue();
        response.Headers.CacheControl.Public.Should().BeFalse();
    }

    [Fact]
    public async Task CrossHouseholdUpload_IsNotFound_NotForbidden()
    {
        // 404, never 403 — a forbidden file and a missing one must be indistinguishable, or the response
        // confirms which household ids and file names exist.
        using var client = _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);

        var response = await client.GetAsync($"/uploads/{ChoresWebAppFactory.HouseholdBId}/{HouseholdBFile}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync()).Should().NotBeEmpty(
            "an empty 4xx re-executes through the GET-only /not-found page");
    }

    [Fact]
    public async Task ConnectedHousehold_ServesARecipeImage_ButNotAnUnreferencedPhoto()
    {
        // Connections share RECIPES. A connected caller may read household B's recipe image, but NOT B's
        // chore/room photos — a directory-wide grant would leak files the connected API never exposes.
        await ConnectHouseholdsAsync();
        await SetRecipeImageAsync(
            ChoresWebAppFactory.HouseholdBId, $"/uploads/{ChoresWebAppFactory.HouseholdBId}/{HouseholdBFile}");

        using var client = _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);

        var recipeImage = await client.GetAsync($"/uploads/{ChoresWebAppFactory.HouseholdBId}/{HouseholdBFile}");
        var chorePhoto = await client.GetAsync($"/uploads/{ChoresWebAppFactory.HouseholdBId}/{HouseholdBChorePhoto}");

        recipeImage.StatusCode.Should().Be(HttpStatusCode.OK);
        chorePhoto.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ForgedOwnRecipeImagePath_DoesNotGrantCrossHouseholdRead()
    {
        // Recipe.ImagePath is unvalidated client input. Pointing one of household A's OWN recipes at
        // household B's file must not authorize reading it.
        await SetRecipeImageAsync(
            ChoresWebAppFactory.HouseholdAId, $"/uploads/{ChoresWebAppFactory.HouseholdBId}/{HouseholdBFile}");

        using var client = _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);

        var response = await client.GetAsync($"/uploads/{ChoresWebAppFactory.HouseholdBId}/{HouseholdBFile}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Anonymous_DenialCarriesABody()
    {
        // An empty 4xx re-executes through the GET-only /not-found page; the gate's own doc mandates a body.
        using var client = _factory.CreateAnonymousClient();

        var response = await client.GetAsync($"/uploads/{ChoresWebAppFactory.HouseholdAId}/{HouseholdAFile}");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await response.Content.ReadAsStringAsync()).Should().NotBeEmpty();
    }

    [Fact]
    public async Task Head_IsServed_LikeTheStaticFileMiddlewareUsedTo()
    {
        // MapMethods registers GET + HEAD: the middleware this endpoint replaced answered both.
        using var client = _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);

        using var request = new HttpRequestMessage(
            HttpMethod.Head, $"/uploads/{ChoresWebAppFactory.HouseholdAId}/{HouseholdAFile}");
        var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("..%2F..%2Fappsettings.json")]
    [InlineData("..%5C..%5Cappsettings.json")]
    [InlineData("%2e%2e%2fappsettings.json")]
    public async Task EncodedTraversalInTheFileNameSegment_NeverServesAFile(string encodedFileName)
    {
        // The route parameter cannot hold a raw '/', so these are the shapes that actually reach the handler.
        using var client = _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);

        var response = await client.GetAsync($"/uploads/{ChoresWebAppFactory.HouseholdAId}/{encodedFileName}");

        response.StatusCode.Should().NotBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task NonImageExtension_IsRefused()
    {
        WriteUpload(ChoresWebAppFactory.HouseholdAId, "notes.txt");
        using var client = _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);

        var response = await client.GetAsync($"/uploads/{ChoresWebAppFactory.HouseholdAId}/notes.txt");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ASmallCopy_FollowsTheSameRulesAsItsOriginal()
    {
        // The kept copy sits beside the original on disk; no caller may reach it who could not read the original.
        var mine = WriteLargePhoto(ChoresWebAppFactory.HouseholdAId);
        var theirs = WriteLargePhoto(ChoresWebAppFactory.HouseholdBId);
        using var client = _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);
        using var owner = _factory.CreateClientAs(ChoresWebAppFactory.UserBEmail);
        using var anonymous = _factory.CreateAnonymousClient();

        var original = await client.GetAsync(mine);
        var small = await client.GetAsync($"{mine}?size=small");
        (await owner.GetAsync($"{theirs}?size=small")).Content.Headers.ContentType!.MediaType.Should().Be("image/webp");

        small.StatusCode.Should().Be(HttpStatusCode.OK);
        small.Content.Headers.ContentType!.MediaType.Should().Be("image/webp");
        small.Content.Headers.ContentLength.Should().BeLessThan(original.Content.Headers.ContentLength!.Value);
        small.Headers.CacheControl!.Private.Should().BeTrue();
        small.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");

        (await client.GetAsync($"{theirs}?size=small")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await anonymous.GetAsync($"{mine}?size=small")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Asking for the kept file by its own address must not get round the gate.
        var keptPath = theirs.Insert(theirs.LastIndexOf('/'), "/small") + ".webp";
        foreach (var caller in new[] { client, anonymous })
        {
            var direct = await caller.GetAsync(keptPath);
            direct.Content.Headers.ContentType?.MediaType.Should().NotStartWith("image/");
        }
    }

    [Fact]
    public async Task ASmallCopyOfAConnectedHouseholdsPhoto_IsServedForItsRecipesOnly()
    {
        await ConnectHouseholdsAsync();
        var recipePhoto = WriteLargePhoto(ChoresWebAppFactory.HouseholdBId);
        var chorePhoto = WriteLargePhoto(ChoresWebAppFactory.HouseholdBId);
        await SetRecipeImageAsync(ChoresWebAppFactory.HouseholdBId, recipePhoto);
        using var owner = _factory.CreateClientAs(ChoresWebAppFactory.UserBEmail);
        using var client = _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);
        (await owner.GetAsync($"{chorePhoto}?size=small")).StatusCode.Should().Be(HttpStatusCode.OK);

        var recipe = await client.GetAsync($"{recipePhoto}?size=small");
        var chore = await client.GetAsync($"{chorePhoto}?size=small");

        recipe.StatusCode.Should().Be(HttpStatusCode.OK);
        recipe.Content.Headers.ContentType!.MediaType.Should().Be("image/webp");
        chore.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task TwoHouseholdsAtOnce_EachGetsItsOwnPicture_EvenUnderTheSameFileName()
    {
        var name = $"{Guid.NewGuid()}.png";
        WritePlainPhoto(ChoresWebAppFactory.HouseholdAId, name, SKColors.Red);
        WritePlainPhoto(ChoresWebAppFactory.HouseholdBId, name, SKColors.Blue);
        using var a = _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);
        using var b = _factory.CreateClientAs(ChoresWebAppFactory.UserBEmail);
        string For(int householdId) => $"/uploads/{householdId}/{name}?size=small";

        var asked = Enumerable.Range(0, 8).Select(async _ =>
        {
            var answers = await Task.WhenAll(
                a.GetAsync(For(ChoresWebAppFactory.HouseholdAId)), b.GetAsync(For(ChoresWebAppFactory.HouseholdBId)),
                a.GetAsync(For(ChoresWebAppFactory.HouseholdBId)), b.GetAsync(For(ChoresWebAppFactory.HouseholdAId)));
            answers.Select(r => r.StatusCode).Should().Equal(
                HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.NotFound, HttpStatusCode.NotFound);
            return (A: await ColourOf(answers[0]), B: await ColourOf(answers[1]));
        });

        (await Task.WhenAll(asked)).Should().AllBeEquivalentTo((A: "red", B: "blue"));
    }

    [Fact]
    public async Task ASmallCopy_IsGoneAsSoonAsItsOriginalIs()
    {
        var photo = WriteLargePhoto(ChoresWebAppFactory.HouseholdAId);
        using var client = _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);
        (await client.GetAsync($"{photo}?size=small")).StatusCode.Should().Be(HttpStatusCode.OK);

        File.Delete(Path.Combine(_webRoot, photo.TrimStart('/')));

        (await client.GetAsync($"{photo}?size=small")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("?size=small")] // the file is four bytes, so there is nothing to shrink
    [InlineData("?size=9999")]
    [InlineData("?size=")]
    [InlineData("?size=small&size=small")]
    public async Task AnythingThatHasNoSmallCopy_GetsTheOriginal(string query)
    {
        using var client = _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);

        var response = await client.GetAsync($"/uploads/{ChoresWebAppFactory.HouseholdAId}/{HouseholdAFile}{query}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("image/jpeg");
        (await response.Content.ReadAsByteArrayAsync()).Should().Equal(0xFF, 0xD8, 0xFF, 0xE0);
    }

    // ─── Helpers ────────────────────────────────────────────────────────────────────

    private void WriteUpload(int householdId, string fileName)
    {
        var dir = Path.Combine(_webRoot, "uploads", householdId.ToString());
        Directory.CreateDirectory(dir);
        var fullPath = Path.Combine(dir, fileName);
        File.WriteAllBytes(fullPath, [0xFF, 0xD8, 0xFF, 0xE0]); // JPEG magic; content is irrelevant to the gate
        _writtenFiles.Add(fullPath);
    }

    /// <summary>A real 1600 x 1200 photo, returned as its address.</summary>
    private string WriteLargePhoto(int householdId)
    {
        var name = $"{Guid.NewGuid()}.png";
        WriteUpload(householdId, name);
        using var bitmap = new SKBitmap(1600, 1200);
        bitmap.Pixels = Enumerable.Range(0, 1600 * 1200).Select(i => new SKColor((uint)(i * 2654435761) | 0xFF000000)).ToArray();
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var path = Path.Combine(_webRoot, "uploads", householdId.ToString(), name);
        File.WriteAllBytes(path, png.ToArray());
        _writtenFiles.Add(SmallPhotos.PathFor(path));
        return $"/uploads/{householdId}/{name}";
    }

    /// <summary>A photo of one colour, large enough to have a small copy.</summary>
    private void WritePlainPhoto(int householdId, string name, SKColor colour)
    {
        WriteUpload(householdId, name);
        using var bitmap = new SKBitmap(1600, 1200);
        bitmap.Erase(colour);
        // Speckles, or the original would compress to less than its small copy.
        for (var i = 0; i < 20_000; i++) bitmap.SetPixel(i * 7919 % 1600, i * 104729 % 600, SKColors.Gray);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var path = Path.Combine(_webRoot, "uploads", householdId.ToString(), name);
        File.WriteAllBytes(path, png.ToArray());
        _writtenFiles.Add(SmallPhotos.PathFor(path));
    }

    private static async Task<string> ColourOf(HttpResponseMessage response)
    {
        response.Content.Headers.ContentType!.MediaType.Should().Be("image/webp");
        using var picture = SKBitmap.Decode(await response.Content.ReadAsByteArrayAsync());
        var pixel = picture.GetPixel(320, 460);
        return pixel.Red > 200 && pixel.Blue < 60 ? "red" : pixel.Blue > 200 && pixel.Red < 60 ? "blue" : pixel.ToString();
    }

    private async Task ConnectHouseholdsAsync()
    {
        var dbFactory = _factory.Services.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
        await using var context = await dbFactory.CreateDbContextAsync();

        var min = Math.Min(ChoresWebAppFactory.HouseholdAId, ChoresWebAppFactory.HouseholdBId);
        var max = Math.Max(ChoresWebAppFactory.HouseholdAId, ChoresWebAppFactory.HouseholdBId);
        if (!await context.HouseholdConnections.AnyAsync(c => c.HouseholdId1 == min && c.HouseholdId2 == max))
        {
            context.HouseholdConnections.Add(new HouseholdConnection
            {
                HouseholdId1 = min,
                HouseholdId2 = max,
                ConnectedAt = DateTime.UtcNow
            });
            await context.SaveChangesAsync();
        }
    }

    private async Task SetRecipeImageAsync(int householdId, string imagePath)
    {
        var dbFactory = _factory.Services.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
        await using var context = await dbFactory.CreateDbContextAsync();

        var recipe = await context.Recipes.FirstOrDefaultAsync(r => r.HouseholdId == householdId);
        if (recipe is null)
        {
            recipe = new Recipe
            {
                HouseholdId = householdId,
                RecipeId = 900 + householdId,
                Name = $"Gate probe {householdId}",
                CreatedAt = DateTime.UtcNow
            };
            context.Recipes.Add(recipe);
        }

        recipe.ImagePath = imagePath;
        await context.SaveChangesAsync();
    }
}
