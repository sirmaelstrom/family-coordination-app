using System.ComponentModel.DataAnnotations;
using System.Globalization;
using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Entities;
using FamilyCoordinationApp.Services;
using FamilyCoordinationApp.Services.AgentAccess;
using FamilyCoordinationApp.Services.Dtos;
using FamilyCoordinationApp.Services.Interfaces;
using FamilyCoordinationApp.Tenancy;
using Microsoft.AspNetCore.Mvc;

namespace FamilyCoordinationApp.Endpoints;

/// <summary>
/// Minimal-API surface for the meal-plan island (strangler — mirrors <see cref="ChoresEndpoints"/>): a
/// <c>/api/meal-plan</c> group behind the /api login gate and <c>.DisableAntiforgery()</c>, every handler
/// taking the HouseholdId/UserId of the authenticated caller (M1, never client-supplied) as a
/// <see cref="CallerScope"/>. Writes delegate to <see cref="IMealPlanService"/> / <see cref="IRecipeService"/>;
/// the board read + per-entry projection delegate to <see cref="IMealPlanBoardService"/> (ONE projection — no
/// card/response drift, M9).
///
/// <para>Entry mutations carry the row's xmin token and answer <b>409</b> on a stale one (PR #95, the house
/// pattern — see <see cref="FamilyCoordinationApp.Services.ConcurrencyConflictException"/>): move, set-servings
/// and remove all take a <c>version</c>, remove carrying it in the DELETE body as the chores DELETE does.
/// <b>Add is the exception</b>, and only because it creates the row — there is no prior version to be stale.
/// A remove of a missing entry → 404 (the island treats any 4xx as a non-retryable refetch).</para>
/// </summary>
public static class MealPlanEndpoints
{
    public static IEndpointRouteBuilder MapMealPlanEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/meal-plan")
            // Login: the /api gate (the FallbackPolicy in Program.cs), not a per-group RequireAuthorization().
            .RequireTenant()
            // Mirrors the shopping-list/chores island groups: the island calls these with same-origin
            // credentialed fetch + JSON bodies (never HTML form posts) and the auth cookie is SameSite, so the
            // antiforgery token — which the SPA island can't readily supply — is not the CSRF control here.
            // Kept consistent with the other island endpoint groups.
            .DisableAntiforgery();

        group.MapGet("/board", GetBoard);
        group.MapPost("/entries", AddEntry);
        group.MapPatch("/entries/{mealPlanId:int}/{entryId:int}", MoveEntry);
        group.MapPatch("/entries/{mealPlanId:int}/{entryId:int}/servings", SetEntryServings);
        group.MapDelete("/entries/{mealPlanId:int}/{entryId:int}", RemoveEntry);

        group.MapGet("/recipes", SearchRecipes);
        group.MapPost("/recipes", QuickCreateRecipe);
        group.MapGet("/recipes/{recipeId:int}", GetRecipeDetail);

        return app;
    }

    // ─── Board ──────────────────────────────────────────────────────────────────

    private static async Task<IResult> GetBoard(
        [FromQuery] string? weekStart,
        CallerScope caller,
        IMealPlanService mealPlanService,
        IMealPlanBoardService boardService,
        IHouseholdClock clock,
        CancellationToken ct)
    {
        // Snap to the week's Monday SERVER-side (the client may send any date in the week; this is the only
        // authority on the week boundary). Missing/unparseable ⇒ the week of the household's today. The island
        // always sends a "YYYY-MM-DD", so the fallback is rarely hit.
        var baseDate = DateOnly.TryParseExact(weekStart, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : clock.Today(caller.HouseholdId);
        var monday = mealPlanService.GetWeekStartDate(baseDate);

        var board = await boardService.GetBoardAsync(caller.HouseholdId, monday, ct);
        return Results.Ok(board);
    }

    // ─── Entries (add is versionless; move / servings / remove carry the xmin token) ──────────────

    private static async Task<IResult> AddEntry(
        AddEntryRequest req,
        CallerScope caller,
        IMealPlanService mealPlanService,
        IMealPlanBoardService boardService,
        IRecipeService recipeService,
        CancellationToken ct)
    {
        // XOR: exactly one of recipeId / customMealName. The service also guards (DomainValidationException → 400);
        // validating here keeps the message specific to this request's field names.
        var hasRecipe = req.RecipeId.HasValue;
        var hasCustom = !string.IsNullOrWhiteSpace(req.CustomMealName);
        if (hasRecipe == hasCustom)
        {
            return Results.BadRequest(new { message = "Provide exactly one of recipeId or customMealName." });
        }

        // Validate recipe ownership BEFORE creating anything (council R1). The household-scoped lookup makes a
        // cross-household recipe id a clean not-found (M1, no leak) instead of an FK-violation 500. The loaded
        // recipe is reused for the response projection (AddMealAsync doesn't load the nav). (It no longer guards
        // an orphan MealPlan row: AddMealAsync stages a new week's plan in the entry's own SaveChanges, b942b943.)
        Recipe? recipe = null;
        if (req.RecipeId.HasValue)
        {
            recipe = await recipeService.GetRecipeAsync(caller.HouseholdId, req.RecipeId.Value, ct);
            if (recipe is null)
            {
                return Results.NotFound(new { message = "Recipe not found." });
            }
        }

        var entry = await mealPlanService.AddMealAsync(
            caller.HouseholdId,
            req.Date,
            req.MealType,
            req.RecipeId,
            hasCustom ? req.CustomMealName!.Trim() : null,
            string.IsNullOrWhiteSpace(req.Notes) ? null : req.Notes.Trim(),
            caller.UserId,
            ct);

        var dto = boardService.ProjectEntry(entry, recipe);
        return Results.Created($"/api/meal-plan/entries/{entry.MealPlanId}/{entry.EntryId}", dto);
    }

    private static async Task<IResult> MoveEntry(
        int mealPlanId,
        int entryId,
        MoveEntryRequest req,
        CallerScope caller,
        IMealPlanService mealPlanService,
        IMealPlanBoardService boardService,
        CancellationToken ct)
    {
        // Household-scoped move to another same-week slot (drag-to-assign). The service loads the
        // Recipe nav, so the response reuses the ONE board projection (M9) with no extra query. Missing entry (404),
        // cross-week target / duplicate-in-slot (400) and a stale version (409) are answered by the /api exception branch.
        var entry = await mealPlanService.MoveMealAsync(
            caller.HouseholdId, mealPlanId, entryId, req.Date, req.MealType, req.Version, ct);
        return Results.Ok(boardService.ProjectEntry(entry, entry.Recipe));
    }

    private static async Task<IResult> SetEntryServings(
        int mealPlanId,
        int entryId,
        SetEntryServingsRequest req,
        CallerScope caller,
        IMealPlanService mealPlanService,
        IMealPlanBoardService boardService,
        CancellationToken ct)
    {
        // The service loads the Recipe nav, so the response reuses the ONE board projection (M9).
        var entry = await mealPlanService.SetMealServingsAsync(
            caller.HouseholdId, mealPlanId, entryId, req.Servings, req.Version, ct);
        return Results.Ok(boardService.ProjectEntry(entry, entry.Recipe));
    }

    private static async Task<IResult> RemoveEntry(
        int mealPlanId,
        int entryId,
        [FromBody] EntryVersionRequest req,
        CallerScope caller,
        IMealPlanService mealPlanService,
        CancellationToken ct)
    {
        // Household-scoped — a cross-household id finds nothing ⇒ NotFoundException ⇒ 404 (M1).
        await mealPlanService.RemoveMealAsync(caller.HouseholdId, mealPlanId, entryId, req.Version, ct);
        return Results.NoContent();
    }

    // ─── Recipes (picker search / quick-create / detail) ─────────────────────────

    private static async Task<IResult> SearchRecipes(
        [FromQuery] string? q,
        CallerScope caller,
        IRecipeService recipeService,
        IMealPlanBoardService boardService,
        CancellationToken ct)
    {
        var recipes = await recipeService.GetRecipesAsync(caller.HouseholdId, q, ct);
        var summaries = recipes.Select(boardService.ToRecipeSummary).ToList();
        return Results.Ok(summaries);
    }

    /// <summary>The operation name the meal-plan picker's quick-create request ids are recorded under.</summary>
    private const string UiQuickCreateRecipeOperation = "ui:quick_create_recipe";

    private sealed record SavedQuickRecipe(int RecipeId, long CreatedAtMicroseconds);

    private static long Microseconds(DateTime time) => time.Ticks / TimeSpan.TicksPerMicrosecond;

    private static async Task<IResult> QuickCreateRecipe(
        QuickCreateRecipeRequest req,
        CallerScope caller,
        IRecipeService recipeService,
        IMealPlanBoardService boardService,
        HttpContext http,
        CancellationToken ct)
    {
        // Name required + length: QuickCreateRecipeRequest's attributes, checked by the validation filter.
        // CreatedAt and CreatedByUserId (the caller) are stamped by the write step (quest e8bf9e1d).
        var recipe = new Recipe
        {
            HouseholdId = caller.HouseholdId,
            Name = req.Name.Trim(),
            RecipeType = req.RecipeType,
        };

        if (req.RequestId is null)
        {
            var created = await recipeService.CreateRecipeAsync(recipe, ct);
            return Results.Created($"/api/meal-plan/recipes/{created.RecipeId}", boardService.ToRecipeSummary(created));
        }

        Recipe? createdRecipe = null;
        var payload = new { name = recipe.Name, recipeType = recipe.RecipeType };
        var runner = http.RequestServices.GetRequiredService<AgentCommandRunner>();
        var outcome = await runner.RunAsync(UiQuickCreateRecipeOperation, req.RequestId, payload, dryRun: false,
            async token =>
            {
                createdRecipe = await recipeService.CreateRecipeAsync(recipe, token);
                return new SavedQuickRecipe(createdRecipe.RecipeId, Microseconds(createdRecipe.CreatedAt));
            }, ct);

        if (outcome.Replayed)
        {
            var now = await recipeService.GetRecipeAsync(caller.HouseholdId, outcome.Result.RecipeId, ct);
            if (now is null || Microseconds(now.CreatedAt) != outcome.Result.CreatedAtMicroseconds)
            {
                throw new ConflictException(
                    "That recipe was already saved, and has since been deleted. It was not saved again.");
            }
            return Results.Ok(boardService.ToRecipeSummary(now));
        }

        return Results.Created($"/api/meal-plan/recipes/{createdRecipe!.RecipeId}", boardService.ToRecipeSummary(createdRecipe));
    }

    private static async Task<IResult> GetRecipeDetail(
        int recipeId,
        CallerScope caller,
        IRecipeService recipeService,
        IMealPlanBoardService boardService,
        CancellationToken ct)
    {
        var recipe = await recipeService.GetRecipeAsync(caller.HouseholdId, recipeId, ct);
        // Non-empty body so callers receive a specific 404 message instead of the generic /api backfill.
        if (recipe is null) return Results.NotFound(new { message = "Recipe not found." });

        return Results.Ok(boardService.ToRecipeDetail(recipe));
    }

    // ─── Request DTOs ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Add a meal to a slot. <see cref="Date"/> is the slot's calendar position ("YYYY-MM-DD"); the server
    /// derives the week from it. Supply EXACTLY one of <see cref="RecipeId"/> / <see cref="CustomMealName"/>.
    /// No concurrency token: this CREATES the entry, so there is no prior version to be stale. Every
    /// other entry mutation carries one.
    /// </summary>
    public sealed record AddEntryRequest(
        DateOnly Date,
        MealType MealType,
        int? RecipeId,
        [Display(Name = "Meal name"), MaxTextLength(FieldLengths.MealPlanEntry.CustomMealName)] string? CustomMealName,
        [Display(Name = "Notes"), MaxTextLength(FieldLengths.MealPlanEntry.Notes)] string? Notes);

    /// <summary>
    /// Move an entry to another slot in the SAME week (drag-to-assign). <see cref="Date"/> must fall inside
    /// the entry's plan week — a cross-week target is a 400 (a plan owns exactly one week).
    /// <see cref="Version"/> is the entry's xmin token from the board; a stale one is a 409.
    /// </summary>
    public sealed record MoveEntryRequest(DateOnly Date, MealType MealType, uint Version);

    /// <summary>The entry's xmin token, for a mutation that carries no other payload (remove).</summary>
    public sealed record EntryVersionRequest(uint Version);

    /// <summary>
    /// How many people this meal is being cooked for. <c>null</c> clears the override, putting the meal back to
    /// the recipe as written; a non-positive number is a 400. Shopping-list generation scales this entry's
    /// ingredients by <c>Servings / Recipe.Servings</c>, and by nothing when either side is missing.
    /// <see cref="Version"/> is the entry's xmin token from the board; a stale one is a 409.
    /// </summary>
    public sealed record SetEntryServingsRequest(int? Servings, uint Version);

    /// <summary>Quick-create a bare recipe from the picker's "New Recipe" tab (details added later).</summary>
    public sealed record QuickCreateRecipeRequest(
        [Display(Name = "Recipe name"), RequiredText, MaxTextLength(FieldLengths.Recipe.Name)] string Name,
        RecipeType RecipeType,
        string? RequestId = null);
}
