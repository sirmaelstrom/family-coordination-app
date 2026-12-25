using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace FamilyCoordinationApp.Tests.Integration;

/// <summary>
/// Full recipe create (POST /api/recipes — editor and import) and picker quick-create (POST /api/meal-plan/recipes)
/// recognise a retried request id and save once; requests without an id keep today's behaviour.
/// </summary>
[Trait("kind", "integration")]
public sealed class RecipesAddOnceTests(PostgresContainerFixture postgres) : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    private readonly ChoresWebAppFactory _factory = new(postgres);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task InitializeAsync() => await _factory.EnsureSeededAsync();
    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private HttpClient Alice => _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);
    private HttpClient Amy => _factory.CreateClientAs(ChoresWebAppFactory.UserA2Email);
    private HttpClient Bob => _factory.CreateClientAs(ChoresWebAppFactory.UserBEmail);

    private sealed record RecipeFull(int recipeId, string name, string recipeType, int? servings);
    private sealed record RecipeListItem(int recipeId, string name);
    private sealed record RecipeList(List<RecipeListItem> recipes);
    private sealed record RecipeSummary(int recipeId, string name, string recipeType);

    private static string NewId() => "req-" + Guid.NewGuid().ToString("N");

    private static Task<HttpResponseMessage> PostFullAsync(
        HttpClient c,
        string name,
        string? requestId,
        int? servings = 4,
        string recipeType = "main")
    {
        object body = requestId is null
            ? new
            {
                name,
                description = (string?)null,
                instructions = "Cook gently.",
                sourceUrl = (string?)null,
                servings,
                prepTimeMinutes = 10,
                cookTimeMinutes = 20,
                recipeType,
                imagePath = (string?)null,
                ingredients = Array.Empty<object>(),
                version = (uint?)null,
            }
            : new
            {
                name,
                description = (string?)null,
                instructions = "Cook gently.",
                sourceUrl = (string?)null,
                servings,
                prepTimeMinutes = 10,
                cookTimeMinutes = 20,
                recipeType,
                imagePath = (string?)null,
                ingredients = Array.Empty<object>(),
                version = (uint?)null,
                requestId,
            };
        return c.PostAsJsonAsync("/api/recipes", body, Json);
    }

    private static Task<HttpResponseMessage> PostQuickAsync(
        HttpClient c,
        string name,
        string? requestId,
        string recipeType = "main") =>
        c.PostAsJsonAsync("/api/meal-plan/recipes", requestId is null
            ? new { name, recipeType }
            : (object)new { name, recipeType, requestId }, Json);

    private static async Task<List<RecipeListItem>> ListRecipesAsync(HttpClient c)
    {
        var r = await c.GetAsync("/api/recipes");
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await r.Content.ReadFromJsonAsync<RecipeList>(Json))!.recipes;
    }

    private static async Task<int> CountAsync(HttpClient c, string name) =>
        (await ListRecipesAsync(c)).Count(r => r.name == name);

    // ─── POST /api/recipes (CreateRecipe: editor + import) ────────────────────

    [Fact]
    public async Task CreateRecipe_without_id_every_request_creates_a_row()
    {
        var name = "Recipe NoId " + Guid.NewGuid().ToString("N")[..8];
        (await PostFullAsync(Alice, name, null)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await PostFullAsync(Alice, name, null)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await CountAsync(Alice, name)).Should().Be(2);
    }

    [Fact]
    public async Task CreateRecipe_same_id_lost_answer_retry_creates_once_and_answers_with_saved_recipe()
    {
        var name = "Recipe Retry " + Guid.NewGuid().ToString("N")[..8];
        var id = NewId();
        var first = await PostFullAsync(Alice, name, id);
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var saved = (await first.Content.ReadFromJsonAsync<RecipeFull>(Json))!;

        var retry = await PostFullAsync(Alice, name, id);
        retry.StatusCode.Should().Be(HttpStatusCode.OK);
        (await retry.Content.ReadFromJsonAsync<RecipeFull>(Json))!.recipeId.Should().Be(saved.recipeId);
        (await CountAsync(Alice, name)).Should().Be(1);
    }

    [Fact]
    public async Task CreateRecipe_two_deliberate_submissions_with_new_ids_create_two_rows()
    {
        var name = "Recipe Deliberate " + Guid.NewGuid().ToString("N")[..8];
        (await PostFullAsync(Alice, name, NewId())).StatusCode.Should().Be(HttpStatusCode.Created);
        (await PostFullAsync(Alice, name, NewId())).StatusCode.Should().Be(HttpStatusCode.Created);
        (await CountAsync(Alice, name)).Should().Be(2);
    }

    [Fact]
    public async Task CreateRecipe_same_id_with_edited_field_is_refused_and_new_id_saves_as_typed()
    {
        var name = "Recipe Edit " + Guid.NewGuid().ToString("N")[..8];
        var id = NewId();
        (await PostFullAsync(Alice, name, id, servings: 4)).StatusCode.Should().Be(HttpStatusCode.Created);

        var sameIdEdited = await PostFullAsync(Alice, name, id, servings: 8);
        sameIdEdited.StatusCode.Should().Be(HttpStatusCode.Conflict);
        await SaysPlainly(sameIdEdited);

        var newIdEdited = await PostFullAsync(Alice, name, NewId(), servings: 8);
        newIdEdited.StatusCode.Should().Be(HttpStatusCode.Created);
        (await newIdEdited.Content.ReadFromJsonAsync<RecipeFull>(Json))!.servings.Should().Be(8);
        (await CountAsync(Alice, name)).Should().Be(2);
    }

    [Fact]
    public async Task CreateRecipe_retry_after_delete_does_not_bring_it_back()
    {
        var name = "Recipe Deleted " + Guid.NewGuid().ToString("N")[..8];
        var id = NewId();
        var saved = (await (await PostFullAsync(Alice, name, id)).Content.ReadFromJsonAsync<RecipeFull>(Json))!;
        (await Amy.DeleteAsync($"/api/recipes/{saved.recipeId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var retry = await PostFullAsync(Alice, name, id);
        retry.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await retry.Content.ReadAsStringAsync()).Should().Contain("has since been deleted");
        (await CountAsync(Alice, name)).Should().Be(0);
    }

    [Fact]
    public async Task CreateRecipe_same_id_across_members_and_households_never_returns_anothers_row()
    {
        var aliceName = "Recipe Alice " + Guid.NewGuid().ToString("N")[..8];
        var amyName = "Recipe Amy " + Guid.NewGuid().ToString("N")[..8];
        var bobName = "Recipe Bob " + Guid.NewGuid().ToString("N")[..8];
        var id = NewId();

        var a = (await (await PostFullAsync(Alice, aliceName, id)).Content.ReadFromJsonAsync<RecipeFull>(Json))!;
        var a2Resp = await PostFullAsync(Amy, amyName, id);
        a2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var a2 = (await a2Resp.Content.ReadFromJsonAsync<RecipeFull>(Json))!;
        a2.recipeId.Should().NotBe(a.recipeId);
        a2.name.Should().Be(amyName);

        var bResp = await PostFullAsync(Bob, bobName, id);
        bResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var b = (await bResp.Content.ReadFromJsonAsync<RecipeFull>(Json))!;
        b.name.Should().Be(bobName);
        (await ListRecipesAsync(Bob)).Should().NotContain(r => r.name == aliceName);
    }

    [Fact]
    public async Task CreateRecipe_concurrent_retries_while_first_is_running_create_one_row()
    {
        var name = "Recipe Concurrent " + Guid.NewGuid().ToString("N")[..8];
        var id = NewId();
        var answers = await Task.WhenAll(PostFullAsync(Alice, name, id), PostFullAsync(Alice, name, id));
        answers.Should().OnlyContain(r => r.IsSuccessStatusCode);
        var ids = await Task.WhenAll(answers.Select(async r => (await r.Content.ReadFromJsonAsync<RecipeFull>(Json))!.recipeId));
        ids.Distinct().Should().ContainSingle();
        (await CountAsync(Alice, name)).Should().Be(1);
    }

    [Fact]
    public async Task CreateRecipe_malformed_id_is_refused_and_creates_nothing()
    {
        var name = "Recipe BadId " + Guid.NewGuid().ToString("N")[..8];
        var r = await PostFullAsync(Alice, name, "x");
        r.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CountAsync(Alice, name)).Should().Be(0);
    }

    // ─── POST /api/meal-plan/recipes (QuickCreateRecipe: picker) ──────────────

    [Fact]
    public async Task QuickCreateRecipe_without_id_every_request_creates_a_row()
    {
        var name = "Quick NoId " + Guid.NewGuid().ToString("N")[..8];
        (await PostQuickAsync(Alice, name, null)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await PostQuickAsync(Alice, name, null)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await CountAsync(Alice, name)).Should().Be(2);
    }

    [Fact]
    public async Task QuickCreateRecipe_same_id_lost_answer_retry_creates_once_and_answers_with_saved_recipe()
    {
        var name = "Quick Retry " + Guid.NewGuid().ToString("N")[..8];
        var id = NewId();
        var first = await PostQuickAsync(Alice, name, id);
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var saved = (await first.Content.ReadFromJsonAsync<RecipeSummary>(Json))!;

        var retry = await PostQuickAsync(Alice, name, id);
        retry.StatusCode.Should().Be(HttpStatusCode.OK);
        (await retry.Content.ReadFromJsonAsync<RecipeSummary>(Json))!.recipeId.Should().Be(saved.recipeId);
        (await CountAsync(Alice, name)).Should().Be(1);
    }

    [Fact]
    public async Task QuickCreateRecipe_two_deliberate_submissions_with_new_ids_create_two_rows()
    {
        var name = "Quick Deliberate " + Guid.NewGuid().ToString("N")[..8];
        (await PostQuickAsync(Alice, name, NewId())).StatusCode.Should().Be(HttpStatusCode.Created);
        (await PostQuickAsync(Alice, name, NewId())).StatusCode.Should().Be(HttpStatusCode.Created);
        (await CountAsync(Alice, name)).Should().Be(2);
    }

    [Fact]
    public async Task QuickCreateRecipe_same_id_with_edited_field_is_refused_and_new_id_saves_as_typed()
    {
        var name = "Quick Edit " + Guid.NewGuid().ToString("N")[..8];
        var id = NewId();
        (await PostQuickAsync(Alice, name, id, recipeType: "main")).StatusCode.Should().Be(HttpStatusCode.Created);

        var sameIdEdited = await PostQuickAsync(Alice, name, id, recipeType: "side");
        sameIdEdited.StatusCode.Should().Be(HttpStatusCode.Conflict);
        await SaysPlainly(sameIdEdited);

        var newIdEdited = await PostQuickAsync(Alice, name, NewId(), recipeType: "side");
        newIdEdited.StatusCode.Should().Be(HttpStatusCode.Created);
        (await newIdEdited.Content.ReadFromJsonAsync<RecipeSummary>(Json))!.recipeType.Should().Be("side");
        (await CountAsync(Alice, name)).Should().Be(2);
    }

    [Fact]
    public async Task QuickCreateRecipe_retry_after_delete_does_not_bring_it_back()
    {
        var name = "Quick Deleted " + Guid.NewGuid().ToString("N")[..8];
        var id = NewId();
        var saved = (await (await PostQuickAsync(Alice, name, id)).Content.ReadFromJsonAsync<RecipeSummary>(Json))!;
        (await Amy.DeleteAsync($"/api/recipes/{saved.recipeId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var retry = await PostQuickAsync(Alice, name, id);
        retry.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await retry.Content.ReadAsStringAsync()).Should().Contain("has since been deleted");
        (await CountAsync(Alice, name)).Should().Be(0);
    }

    [Fact]
    public async Task QuickCreateRecipe_same_id_across_members_and_households_never_returns_anothers_row()
    {
        var aliceName = "Quick Alice " + Guid.NewGuid().ToString("N")[..8];
        var amyName = "Quick Amy " + Guid.NewGuid().ToString("N")[..8];
        var bobName = "Quick Bob " + Guid.NewGuid().ToString("N")[..8];
        var id = NewId();

        var a = (await (await PostQuickAsync(Alice, aliceName, id)).Content.ReadFromJsonAsync<RecipeSummary>(Json))!;
        var a2Resp = await PostQuickAsync(Amy, amyName, id);
        a2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var a2 = (await a2Resp.Content.ReadFromJsonAsync<RecipeSummary>(Json))!;
        a2.recipeId.Should().NotBe(a.recipeId);
        a2.name.Should().Be(amyName);

        var bResp = await PostQuickAsync(Bob, bobName, id);
        bResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var b = (await bResp.Content.ReadFromJsonAsync<RecipeSummary>(Json))!;
        b.name.Should().Be(bobName);
        (await ListRecipesAsync(Bob)).Should().NotContain(r => r.name == aliceName);
    }

    [Fact]
    public async Task QuickCreateRecipe_concurrent_retries_while_first_is_running_create_one_row()
    {
        var name = "Quick Concurrent " + Guid.NewGuid().ToString("N")[..8];
        var id = NewId();
        var answers = await Task.WhenAll(PostQuickAsync(Alice, name, id), PostQuickAsync(Alice, name, id));
        answers.Should().OnlyContain(r => r.IsSuccessStatusCode);
        var ids = await Task.WhenAll(answers.Select(async r => (await r.Content.ReadFromJsonAsync<RecipeSummary>(Json))!.recipeId));
        ids.Distinct().Should().ContainSingle();
        (await CountAsync(Alice, name)).Should().Be(1);
    }

    [Fact]
    public async Task QuickCreateRecipe_malformed_id_is_refused_and_creates_nothing()
    {
        var name = "Quick BadId " + Guid.NewGuid().ToString("N")[..8];
        var r = await PostQuickAsync(Alice, name, "x");
        r.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CountAsync(Alice, name)).Should().Be(0);
    }
    /// <summary>What a person reads: no request ids and no operation names, which are for agent callers.</summary>
    private static async Task SaysPlainly(HttpResponseMessage r)
    {
        var said = await r.Content.ReadAsStringAsync();
        said.Should().NotContainEquivalentOf("requestId").And.NotContain("ui:");
    }

    [Fact]
    public async Task CreateRecipe_a_request_older_than_a_week_is_refused_in_plain_words_and_saves_nothing()
    {
        var name = "Recipe Week " + Guid.NewGuid().ToString("N")[..8];
        var id = NewId();
        (await PostFullAsync(Alice, name, id)).StatusCode.Should().Be(HttpStatusCode.Created);

        _factory.Clock.SetUtcNow(_factory.Clock.GetUtcNow().UtcDateTime.AddDays(8));
        var retry = await PostFullAsync(Alice, name, id);
        retry.StatusCode.Should().Be(HttpStatusCode.Conflict);
        await SaysPlainly(retry);
        (await CountAsync(Alice, name)).Should().Be(1);
    }

    [Fact]
    public async Task QuickCreateRecipe_a_request_older_than_a_week_is_refused_in_plain_words_and_saves_nothing()
    {
        var name = "Quick Week " + Guid.NewGuid().ToString("N")[..8];
        var id = NewId();
        (await PostQuickAsync(Alice, name, id)).StatusCode.Should().Be(HttpStatusCode.Created);

        _factory.Clock.SetUtcNow(_factory.Clock.GetUtcNow().UtcDateTime.AddDays(8));
        var retry = await PostQuickAsync(Alice, name, id);
        retry.StatusCode.Should().Be(HttpStatusCode.Conflict);
        await SaysPlainly(retry);
        (await CountAsync(Alice, name)).Should().Be(1);
    }
    private sealed record DraftAttempt(string requestId, string sent);
    private sealed record DraftWithAttempt(string name, DraftAttempt? addAttempt);

    private static Task<HttpResponseMessage> PutDraftAsync(HttpClient c, int? recipeId, string name, object? addAttempt) =>
        c.PutAsJsonAsync("/api/recipes/draft", new
        {
            recipeId,
            name,
            description = (string?)null,
            instructions = "Simmer.",
            imagePath = (string?)null,
            sourceUrl = (string?)null,
            servings = 2,
            prepTimeMinutes = (int?)null,
            cookTimeMinutes = (int?)null,
            ingredients = Array.Empty<object>(),
            recipeType = "main",
            addAttempt,
        }, Json);

    [Fact]
    public async Task A_new_recipe_draft_keeps_the_save_that_may_have_landed()
    {
        var attempt = new { requestId = NewId(), sent = "{\"name\":\"Draft Soup\"}" };
        (await PutDraftAsync(Alice, null, "Draft Soup", attempt)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var draft = await Alice.GetFromJsonAsync<DraftWithAttempt>("/api/recipes/draft", Json);
        draft!.addAttempt.Should().Be(new DraftAttempt(attempt.requestId, attempt.sent));
    }

    [Fact]
    public async Task An_edit_draft_keeps_no_request_id()
    {
        var created = await PostFullAsync(Alice, "Edit Draft " + Guid.NewGuid().ToString("N")[..8], null);
        var recipeId = (await created.Content.ReadFromJsonAsync<RecipeFull>(Json))!.recipeId;
        var attempt = new { requestId = NewId(), sent = "{}" };
        (await PutDraftAsync(Alice, recipeId, "Edited", attempt)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var draft = await Alice.GetFromJsonAsync<DraftWithAttempt>($"/api/recipes/draft?recipeId={recipeId}", Json);
        draft!.addAttempt.Should().BeNull();
    }
}
