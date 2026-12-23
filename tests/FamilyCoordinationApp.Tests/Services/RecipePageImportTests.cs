using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Entities;
using FamilyCoordinationApp.Services;
using FamilyCoordinationApp.Services.AgentAccess;
using FamilyCoordinationApp.Services.Interfaces;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FamilyCoordinationApp.Tests.Services;

/// <summary>
/// From a recipe page's HTML to the recipe the import offers, through the real page reader and importer. Each case is
/// a shape found on a public recipe site.
/// </summary>
public class RecipePageImportTests
{
    private const string Url = "https://example.com/recipe";

    private static async Task<RecipeImportResult> ImportScripts(params string[] scripts)
    {
        var html = "<html><head>"
            + string.Concat(scripts.Select(json => $"<script type=\"application/ld+json\">{json}</script>"))
            + "</head></html>";
        var scraper = new RecipeScraperService(null!, NullLogger<RecipeScraperService>.Instance);
        var importer = new RecipeImportService(
            Mock.Of<IUrlValidator>(), scraper, new IngredientParser(), Mock.Of<ICategoryInferenceService>(),
            Mock.Of<IYouTubeRecipeExtractor>(), NullLogger<RecipeImportService>.Instance, Mock.Of<IHouseholdClock>());

        return importer.FromSchema(await scraper.ExtractJsonLdAsync(html), Url, householdId: 1, userId: 1);
    }

    private static async Task<Recipe> Import(string fields)
    {
        var result = await ImportScripts(
            $$"""{"@type":"Recipe","name":"Pie","recipeIngredient":["1 cup flour"],{{fields}}}""");
        result.Success.Should().BeTrue(result.ErrorMessage);
        return result.Recipe!;
    }

    private static async Task<string?> Steps(string recipeInstructions) =>
        (await Import($"\"recipeInstructions\":{recipeInstructions}")).Instructions;

    private static string Lines(params string[] lines) => string.Join("\n\n", lines);

    [Fact]
    public async Task Steps_in_sections_are_all_kept_under_their_headings()
    {
        var steps = await Steps("""
            [{"@type":"HowToStep","text":"Heat the oven."},
             {"@type":"HowToSection","name":"For the crust:","itemListElement":[
                {"@type":"HowToStep","text":"Mix the flour."},{"@type":"HowToStep","text":"Chill."}]},
             {"@type":"HowToSection","name":"Filling","itemListElement":{"@type":"HowToStep","text":"Slice the apples."}}]
            """);

        steps.Should().Be(Lines(
            "1. Heat the oven.", "**For the crust:**", "1. Mix the flour.", "2. Chill.", "**Filling**", "1. Slice the apples."));
        MarkdownHelper.ToSafeHtml(steps).Should()
            .Contain("<strong>For the crust:</strong>").And.Contain("<li>").And.NotContain("**");
    }

    [Theory]
    // A section without a name adds no heading; the site's own numbers are not repeated.
    [InlineData("""[{"@type":"HowToSection","name":"","itemListElement":[{"text":"1. Mix"},{"text":"2. Bake"}]}]""")]
    [InlineData("""[["Mix","Bake"]]""")]
    [InlineData("""[[{"@type":"HowToStep","text":"Mix"},{"@type":"HowToStep","text":"Bake"}]]""")]
    [InlineData("""{"@type":"ItemList","itemListElement":[{"@type":"ListItem","item":{"@type":"HowToStep","text":"Mix"}},{"text":"Bake"}]}""")]
    // One step holding the whole method, and an HTML list.
    [InlineData("""[{"@type":"HowToStep","text":"<p>Mix</p><p>Bake</p>"}]""")]
    [InlineData("\"<ol><li>Mix</li><li>Bake</li></ol>\"")]
    // Empty text falls back to the name; a value of another type is skipped, not a crash.
    [InlineData("""[{"text":"","name":"Mix"},{"text":5},{"text":"Bake"}]""")]
    [InlineData("""[{"@type":"HowToSection","ItemListElement":[{"text":"Mix"},{"text":"Bake"}]}]""")]
    // The directions under a step repeat its text.
    [InlineData("""[{"@type":"HowToStep","text":"Mix","itemListElement":[{"@type":"HowToDirection","text":"Mix"}]},"Bake"]""")]
    public async Task Steps_are_read_from_every_shape(string recipeInstructions)
    {
        (await Steps(recipeInstructions)).Should().Be(Lines("1. Mix", "2. Bake"));
    }

    [Fact]
    public async Task Steps_the_page_numbers_on_through_its_sections_get_one_number_each()
    {
        var steps = await Steps("""
            [{"@type":"HowToSection","name":"Dough","itemListElement":[{"text":"1. Mix"},{"text":"2. Rest"}]},
             {"@type":"HowToSection","name":"Loaf","itemListElement":[{"text":"3. Roll"},{"text":"4. Bake"}]}]
            """);

        steps.Should().Be(Lines("**Dough**", "1. Mix", "2. Rest", "**Loaf**", "1. Roll", "2. Bake"));
    }

    [Fact]
    public async Task A_section_with_no_steps_keeps_its_name_as_a_step()
    {
        (await Steps("""[{"@type":"HowToSection","name":"Mix it all","itemListElement":[]}]""")).Should().Be("1. Mix it all");
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[{\"@type\":\"HowToStep\"}]")]
    public async Task No_steps_is_no_text(string recipeInstructions)
    {
        (await Steps(recipeInstructions)).Should().BeNull();
    }

    [Fact]
    public async Task A_step_starting_with_another_number_keeps_it()
    {
        (await Steps("""["350. That is the oven","2. Bake"]""")).Should().Be(Lines("1. 350. That is the oven", "2. Bake"));
    }

    [Theory]
    [InlineData("Mom&#39;s &amp;quot;best&amp;quot; pie &amp; cream", "Mom's \"best\" pie & cream")]
    [InlineData("<strong>Pie</strong> with <a href='x'>cream</a>", "Pie with cream")]
    [InlineData("Keep it < 5 °C and > 1 °C", "Keep it < 5 °C and > 1 °C")]
    [InlineData("&lt;script&gt;alert(1)&lt;/script&gt;Pie", "Pie")]
    public async Task Html_codes_and_tags_become_plain_text(string published, string expected)
    {
        var text = System.Text.Json.JsonSerializer.Serialize(published);
        var recipe = await Import($"\"description\":{text},\"recipeInstructions\":[{text}]");

        recipe.Description.Should().Be(expected);
        recipe.Instructions.Should().Be("1. " + expected);
    }

    [Fact]
    public async Task A_description_too_long_to_save_is_cut_after_a_sentence()
    {
        var sentences = string.Concat(Enumerable.Repeat("A very good pie. ", 200));

        var description = (await Import($"\"description\":\"{sentences}\"")).Description!;

        description.Length.Should().BeInRange(980, FieldLengths.Recipe.Description);
        description.Should().EndWith("A very good pie.");
    }

    [Theory]
    [InlineData("one two three", 13, "one two three")]
    [InlineData("one two three", 9, "one two…")]
    [InlineData("one. two three four", 17, "one. two three…")]
    [InlineData("onetwothree", 5, "onet…")]
    [InlineData("one two.", 8, "one two.")]
    [InlineData("one two. three", 8, "one two.")]
    public void A_text_is_cut_to_fit(string text, int maxLength, string expected)
    {
        var cut = RecipePageText.CleanToFit(text, maxLength);

        cut.Should().Be(expected);
        cut!.Length.Should().BeLessThanOrEqualTo(maxLength);
    }

    [Theory(Timeout = 20_000)]
    [InlineData("<style>")]
    [InlineData("<script ")]
    [InlineData("<!--")]
    [InlineData("<a ")]
    [InlineData("<p ")]
    [InlineData("</li")]
    public async Task A_hostile_page_does_not_hang_the_import(string repeated)
    {
        var text = string.Concat(Enumerable.Repeat(repeated, SafeRecipeFetcher.MaxBytes / repeated.Length));

        await Task.Run(() => RecipePageText.Clean(text));
    }

    [Theory]
    [InlineData("P0DT1H30M", 90)]
    [InlineData("PT0D0H30M", 30)]
    [InlineData("P0Y0M0DT0H35M0.000S", 35)]
    [InlineData("P1DT2H", 1560)]
    [InlineData("PT1500S", 25)]
    [InlineData("PT0M", null)]
    [InlineData("P1Y", null)]
    [InlineData("PT475323H42M", null)]
    [InlineData("PT99999999999999999999H", null)]
    public async Task Times_are_read_as_pages_write_them(string published, int? minutes)
    {
        (await Import($"\"cookTime\":\"{published}\"")).CookTimeMinutes.Should().Be(minutes);
    }

    [Theory]
    [InlineData("""{"@type":"recipe","name":"Pie","recipeIngredient":["1 cup flour"]}""")]
    [InlineData("""{"@type":"https://schema.org/Recipe","name":"Pie","recipeIngredient":["1 cup flour"]}""")]
    [InlineData("""{"@type":"WebPage","mainEntity":{"@type":"Recipe","name":"Pie","recipeIngredient":["1 cup flour"]}}""")]
    [InlineData("""{"@type":"Recipe","name":"Pie","ingredients":["1 cup flour"]}""")]
    [InlineData("""{"@type":"Recipe","name":"Pie","description":false,"prepTime":20,"recipeIngredient":"1 cup flour"}""")]
    [InlineData("""{"@type":"Recipe","name":"Pie","recipeIngredient":["1 cup flour",],}""")]
    [InlineData("""{"@type":"Recipe","name":"Pie","recipeIngredient":["1 cup flour"]};""")]
    [InlineData("""{"@type":"Recipe","name":"Pie","description":"don\'t","recipeIngredient":["1 cup flour"]}""")]
    [InlineData("{\"@type\":\"Recipe\",\"name\":\"Pie\",\"description\":\"two\r\n\tlines\",\"recipeIngredient\":[\"1 cup flour\"]}")]
    [InlineData("""
        // <![CDATA[
        {"@type":"Recipe","name":"Pie","recipeIngredient":["1 cup flour"]}
        // ]]>
        """)]
    public async Task A_recipe_is_found_despite_the_page_s_mistakes(string script)
    {
        var result = await ImportScripts(script);

        result.Success.Should().BeTrue(result.ErrorMessage);
        result.Recipe!.Name.Should().Be("Pie");
        result.Recipe.Ingredients.Should().ContainSingle().Which.Name.Should().Be("flour");
    }

    [Fact]
    public async Task The_recipe_with_ingredients_wins_over_an_incomplete_copy()
    {
        var result = await ImportScripts(
            """{"@graph":[{"@type":"Recipe","name":"Copy"}]}""",
            "not json",
            """{"@type":"Recipe","name":"Pie","recipeIngredient":["1 cup flour"]}""");

        result.Recipe!.Name.Should().Be("Pie");
    }

    [Fact]
    public async Task An_incomplete_recipe_is_still_offered_for_completing_by_hand()
    {
        var result = await ImportScripts("""{"@type":"Recipe","name":"Mom&#39;s pie","recipeInstructions":["Bake"]}""");

        result.Success.Should().BeFalse();
        result.ErrorType.Should().Be(RecipeImportErrorType.ValidationFailed);
        result.PartialData!.Name.Should().Be("Mom's pie");
        result.PartialData.Instructions.Should().Be("1. Bake");
    }
}
