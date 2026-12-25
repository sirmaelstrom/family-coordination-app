using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using FamilyCoordinationApp.Authorization;
using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Entities;
using FamilyCoordinationApp.Services;
using FamilyCoordinationApp.Services.AgentAccess;
using FamilyCoordinationApp.Services.Dtos;
using FamilyCoordinationApp.Services.Interfaces;
using FamilyCoordinationApp.Tenancy;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FamilyCoordinationApp.Endpoints;

/// <summary>
/// Minimal-API surface for the recipes island (strangler — mirrors <see cref="MealPlanEndpoints"/>): a
/// <c>/api/recipes</c> group behind the /api login gate and <c>.DisableAntiforgery()</c>, every handler taking
/// the HouseholdId/UserId of the authenticated caller (M1, never client-supplied) as the <see cref="CallerScope"/>
/// that <see cref="CallerTenantMiddleware"/> resolved. Writes delegate to <see cref="IRecipeService"/> / <see cref="IImageService"/>
/// / <see cref="IDraftService"/> / <see cref="IRecipeImportService"/>; recipe→DTO shaping goes through the ONE
/// <see cref="IRecipeProjectionService"/> (no card/detail drift, M9). Kept SEPARATE from the meal-plan picker's
/// <c>/api/meal-plan/recipes/*</c> (spec D11).
///
/// <para>Full-form edits are optimistic-concurrency guarded: GET carries the xmin token (<c>version</c>),
/// PUT echoes it back, and a stale token → 409 with a non-empty body (<see cref="ConcurrencyConflictException"/>).
/// A PUT with no token answers 409 too (fail-safe; quest 8cf3c806). Not-found responses carry a NON-EMPTY body so callers
/// receive specific detail instead of the generic /api backfill. <c>Recipe</c> has an EF global query filter on <c>IsDeleted</c>
/// (<c>RecipeConfiguration</c>), so soft-deleted recipes are auto-excluded — no explicit filter here. The two routes
/// that do see them, <c>GET /deleted</c> and <c>POST /{id}/restore</c>, read past that filter in
/// <see cref="IRecipeService"/> and stay under the <c>Tenant</c> filter.</para>
/// </summary>
public static class RecipesEndpoints
{
    public static IEndpointRouteBuilder MapRecipesEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/recipes")
            // Login: the /api gate (the FallbackPolicy in Program.cs), not a per-group RequireAuthorization().
            .RequireTenant()
            // Same rationale as the other island groups: same-origin credentialed fetch + JSON/multipart bodies,
            // SameSite auth cookie — the antiforgery token the SPA can't readily supply is not the CSRF control.
            .DisableAntiforgery();

        // ⚠ Register all LITERAL-segment routes BEFORE the parameterized /{recipeId:int} routes. A non-GET
        // literal (PUT/DELETE /draft) that shares the root level with PUT/DELETE /{recipeId:int} was being
        // shadowed by the parameterized route at match time (→ generic JSON 404); registering literals
        // first makes the matcher prefer them deterministically. (GET literals happened to resolve regardless.)

        // List (root)
        group.MapGet("/", ListRecipes);
        group.MapPost("/", CreateRecipe);

        // Ingredient entry helpers (literal)
        group.MapGet("/ingredient-suggestions", IngredientSuggestions);
        group.MapPost("/parse-ingredient", ParseIngredient);
        group.MapPost("/parse-ingredients", ParseIngredients);
        group.MapGet("/categories", GetCategories);

        // Images (literal)
        group.MapPost("/images", UploadImage).RequireRateLimiting(RateLimitPolicies.Upload);
        group.MapGet("/images", ListImages);

        // Import (literal). Scrapes + parses WITHOUT persisting; the SPA previews the result and confirms
        // via the plain create endpoint.
        group.MapPost("/import/preview", PreviewImport).RequireRateLimiting(RateLimitPolicies.RecipeImport);

        // Connected households (literal prefix)
        group.MapGet("/connections", GetConnections);
        group.MapGet("/connected/{chId:int}", ListConnectedRecipes);
        group.MapGet("/connected/{chId:int}/{recipeId:int}", GetConnectedRecipe);
        group.MapPost("/connected/{chId:int}/{recipeId:int}/copy", CopyConnectedRecipe);

        // Drafts (autosave). recipeId omitted ⇒ a "new recipe" draft (the endpoints use a 0 sentinel — the
        // RecipeDraft composite PK includes RecipeId, which can't be null; there's no FK on it, so 0 is safe).
        group.MapGet("/draft", GetDraft);
        group.MapPut("/draft", SaveDraft);
        group.MapDelete("/draft", DeleteDraft);

        // Deleted recipes (literal): the household's soft-deleted recipes, for Settings → Deleted Recipes.
        group.MapGet("/deleted", ListDeletedRecipes);

        // Single-recipe by id (parameterized — registered last)
        group.MapGet("/{recipeId:int}", GetRecipe);
        group.MapPut("/{recipeId:int}", UpdateRecipe);
        group.MapDelete("/{recipeId:int}", DeleteRecipe);
        group.MapPost("/{recipeId:int}/favorite", ToggleFavorite);
        group.MapPost("/{recipeId:int}/restore", RestoreRecipe);

        return app;
    }

    // ─── List + detail ───────────────────────────────────────────────────────────

    private static async Task<IResult> ListRecipes(
        [FromQuery] string? q,
        CallerScope caller,
        IRecipeService recipeService,
        IRecipeProjectionService projection,
        CancellationToken ct)
    {
        var recipes = await recipeService.GetRecipesAsync(caller.HouseholdId, q, ct);
        var favorites = await recipeService.GetFavoriteRecipeIdsAsync(caller.UserId, caller.HouseholdId, ct);

        var items = recipes.Select(projection.ToListItem).ToList();
        return Results.Ok(new RecipeListDto(items, favorites.ToList()));
    }

    private static async Task<IResult> GetRecipe(
        int recipeId,
        CallerScope caller,
        IRecipeService recipeService,
        IRecipeProjectionService projection,
        CancellationToken ct)
    {
        var recipe = await recipeService.GetRecipeAsync(caller.HouseholdId, recipeId, ct);
        if (recipe is null) return Results.NotFound(new { message = "Recipe not found." });

        return Results.Ok(projection.ToFull(recipe));
    }

    /// <summary>The operation name the recipe create/import forms' request ids are recorded under.</summary>
    private const string UiCreateRecipeOperation = "ui:create_recipe";

    /// <summary>The recipe a recorded create saved; CreatedAt prevents answering with any other row that reused the id.</summary>
    private sealed record SavedRecipe(int RecipeId, long CreatedAtMicroseconds);

    /// <summary>Whole microseconds, the precision the database keeps, so a time compares equal after a round trip.</summary>
    private static long Microseconds(DateTime time) => time.Ticks / TimeSpan.TicksPerMicrosecond;

    private static async Task<IResult> CreateRecipe(
        RecipeWriteRequest req,
        CallerScope caller,
        IRecipeService recipeService,
        IRecipeProjectionService projection,
        HttpContext http,
        CancellationToken ct)
    {
        // Name required + every string's length: RecipeWriteRequest's attributes, checked by the validation filter.
        if (!ImagePathPolicy.TryNormalize(req.ImagePath, caller.HouseholdId, out var imagePath))
        {
            return Results.BadRequest(new { message = "Image path is not valid." });
        }

        // CreatedAt and CreatedByUserId (the caller) are stamped by the write step (quest e8bf9e1d).
        var recipe = MapToRecipe(req, caller.HouseholdId, recipeId: 0, imagePath);

        int savedRecipeId;
        if (req.RequestId is null)
        {
            savedRecipeId = (await recipeService.CreateRecipeAsync(recipe, ct)).RecipeId;
        }
        else
        {
            var payload = new
            {
                name = recipe.Name,
                description = recipe.Description,
                instructions = recipe.Instructions,
                sourceUrl = recipe.SourceUrl,
                servings = recipe.Servings,
                prepTimeMinutes = recipe.PrepTimeMinutes,
                cookTimeMinutes = recipe.CookTimeMinutes,
                recipeType = recipe.RecipeType,
                imagePath = recipe.ImagePath,
                ingredients = recipe.Ingredients.Select(i => new
                {
                    name = i.Name,
                    quantity = i.Quantity,
                    unit = i.Unit,
                    category = i.Category,
                    notes = i.Notes,
                    groupName = i.GroupName,
                    sortOrder = i.SortOrder,
                }).ToList(),
            };
            var runner = http.RequestServices.GetRequiredService<AgentCommandRunner>();
            var outcome = await runner.RunAsync(UiCreateRecipeOperation, req.RequestId, payload, dryRun: false,
                async token =>
                {
                    var created = await recipeService.CreateRecipeAsync(recipe, token);
                    return new SavedRecipe(created.RecipeId, Microseconds(created.CreatedAt));
                }, ct);
            savedRecipeId = outcome.Result.RecipeId;
            if (outcome.Replayed)
            {
                var now = await recipeService.GetRecipeAsync(caller.HouseholdId, savedRecipeId, ct);
                if (now is null || Microseconds(now.CreatedAt) != outcome.Result.CreatedAtMicroseconds)
                {
                    throw new ConflictException(
                        "That recipe was already saved, and has since been deleted. It was not saved again.");
                }
                return Results.Ok(projection.ToFull(now));
            }
        }

        // Re-fetch so the response projection has the CreatedBy nav (CreateRecipeAsync doesn't load it).
        var full = await recipeService.GetRecipeAsync(caller.HouseholdId, savedRecipeId, ct);
        return Results.Created($"/api/recipes/{savedRecipeId}", projection.ToFull(full!));
    }

    private static async Task<IResult> UpdateRecipe(
        int recipeId,
        RecipeWriteRequest req,
        CallerScope caller,
        IRecipeService recipeService,
        IRecipeProjectionService projection,
        CancellationToken ct)
    {
        if (!ImagePathPolicy.TryNormalize(req.ImagePath, caller.HouseholdId, out var imagePath))
        {
            return Results.BadRequest(new { message = "Image path is not valid." });
        }

        // UpdatedByUserId (the caller) is stamped by the write step (quest e8bf9e1d).
        var recipe = MapToRecipe(req, caller.HouseholdId, recipeId, imagePath);

        // req.Version is the xmin token echoed from GET. A missing token is checked as MissingToken, which matches no
        // row, so it answers 409 like a stale one (the SPA's restore of a base-less legacy draft sends null when its version fetch failed; a draft with a
        // base version saves with that, quest 0c97a292).
        // A missing / cross-household id (404) and a stale token (409) are answered by the /api exception branch.
        await recipeService.UpdateRecipeAsync(recipe, req.Version ?? ConcurrencySave.MissingToken, ct);

        // Project from a FRESH load, NOT the UpdateRecipeAsync return — its Ingredients nav is stale after the
        // RemoveRange/Add (spec §11.11 / council).
        var full = await recipeService.GetRecipeAsync(caller.HouseholdId, recipeId, ct);
        return Results.Ok(projection.ToFull(full!));
    }

    private static async Task<IResult> DeleteRecipe(
        int recipeId,
        CallerScope caller,
        IRecipeService recipeService,
        CancellationToken ct)
    {
        await recipeService.DeleteRecipeAsync(caller.HouseholdId, recipeId, ct);
        return Results.NoContent();
    }

    /// <summary>The caller's household's deleted recipes, most recently deleted first.</summary>
    private static async Task<IResult> ListDeletedRecipes(
        IRecipeService recipeService,
        IRecipeProjectionService projection,
        CancellationToken ct)
    {
        // No CallerScope: the group's RequireTenant() set the tenant, and the Tenant filter scopes the read.
        var deleted = await recipeService.GetDeletedRecipesAsync(ct);
        return Results.Ok(new DeletedRecipeListDto(deleted.Select(projection.ToDeleted).ToList()));
    }

    /// <summary>
    /// Bring a deleted recipe back → 204. Idempotent: an already-active recipe answers 204 too. A missing id, or
    /// another household's, is a <see cref="NotFoundException"/> (404) answered by the /api exception branch.
    /// </summary>
    private static async Task<IResult> RestoreRecipe(
        int recipeId,
        IRecipeService recipeService,
        CancellationToken ct)
    {
        await recipeService.RestoreRecipeAsync(recipeId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ToggleFavorite(
        int recipeId,
        CallerScope caller,
        IRecipeService recipeService,
        CancellationToken ct)
    {
        // Existence pre-check FIRST — a bare ToggleFavorite inserts a UserFavorite directly, so a missing or
        // cross-household recipe id would FK-violation/500. The household-scoped lookup makes it a clean 404 (M1).
        var recipe = await recipeService.GetRecipeAsync(caller.HouseholdId, recipeId, ct);
        if (recipe is null) return Results.NotFound(new { message = "Recipe not found." });

        await recipeService.ToggleFavoriteAsync(caller.UserId, caller.HouseholdId, recipeId, ct);
        var isFavorite = await recipeService.IsFavoriteAsync(caller.UserId, caller.HouseholdId, recipeId, ct);
        return Results.Ok(new { isFavorite });
    }

    // ─── Ingredient entry helpers ──────────────────────────────────────────────────

    private static async Task<IResult> IngredientSuggestions(
        [FromQuery] string? prefix,
        CallerScope caller,
        IRecipeService recipeService,
        CancellationToken ct)
    {
        // The service guards <2 chars ⇒ []; pass through.
        var suggestions = await recipeService.GetIngredientSuggestionsAsync(caller.HouseholdId, prefix ?? string.Empty, ct);
        return Results.Ok(suggestions);
    }

    // No CallerScope on the two parse endpoints: they never use the caller. The group's RequireTenant() still
    // guarantees an authenticated, resolvable one.
    private static IResult ParseIngredient(
        ParseIngredientRequest req,
        IIngredientParser parser,
        ICategoryInferenceService categoryInference,
        IRecipeProjectionService projection)
    {
        // ParseIngredient THROWS on empty input — guard BEFORE calling (a 400, not a 500).
        if (string.IsNullOrWhiteSpace(req.Text))
        {
            return Results.BadRequest(new { message = "Ingredient text is required." });
        }

        var parsed = parser.ParseIngredient(req.Text);
        var category = categoryInference.InferCategory(parsed.Name);
        return Results.Ok(projection.ToParsed(parsed, category));
    }

    private static IResult ParseIngredients(
        ParseIngredientsRequest req,
        IIngredientParser parser,
        ICategoryInferenceService categoryInference,
        IRecipeProjectionService projection)
    {
        var parsed = (req.Lines ?? new List<string>())
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l =>
            {
                var p = parser.ParseIngredient(l);
                return projection.ToParsed(p, categoryInference.InferCategory(p.Name));
            })
            .ToList();
        return Results.Ok(parsed);
    }

    private static async Task<IResult> GetCategories(
        CallerScope caller,
        ICategoryService categoryService,
        CancellationToken ct)
    {
        var categories = await categoryService.GetCategoriesAsync(caller.HouseholdId, cancellationToken: ct);
        return Results.Ok(categories.Select(c => new CategoryDto(c.Name)).ToList());
    }

    // ─── Images ────────────────────────────────────────────────────────────────────

    private static async Task<IResult> UploadImage(
        IFormFile? file,
        CallerScope caller,
        IImageService imageService,
        CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            return Results.BadRequest(new { message = "No file uploaded." });
        }

        // Size / extension / content-type refusals are DomainValidationException → 400 at the /api branch.
        var path = await imageService.SaveImageAsync(file, caller.HouseholdId, ct);
        return Results.Created(path, new { imagePath = path });
    }

    private static async Task<IResult> ListImages(
        CallerScope caller,
        IImageService imageService,
        CancellationToken ct)
    {
        var images = await imageService.ListImagesAsync(caller.HouseholdId, ct);
        return Results.Ok(images.ToArray());
    }

    // ─── Import ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Scrape + parse a URL and return the result WITHOUT persisting anything (the preview step of the
    /// scrape → preview → confirm flow; confirm is the plain create endpoint). A scrape failure is a
    /// 200-envelope <c>success:false</c> + errorMessage (+ partialData when extraction got that far), so the
    /// SPA can still preview a partial parse.
    /// </summary>
    private static async Task<IResult> PreviewImport(
        ImportRequest req,
        CallerScope caller,
        IRecipeImportService importService,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Url))
        {
            return Results.BadRequest(new { message = "A recipe URL is required." });
        }

        if (!req.Force)
        {
            var existing = await FindExistingBySourceUrlAsync(dbFactory, caller.HouseholdId, req.Url, ct);
            if (existing is not null)
            {
                return Results.Ok(new RecipeImportPreviewDto(
                    Success: false,
                    Recipe: null,
                    ErrorMessage: $"This recipe has already been imported as \"{existing.Value.Name}\".",
                    ErrorType: null,
                    ExistingRecipeId: existing.Value.RecipeId,
                    ExistingRecipeName: existing.Value.Name,
                    PartialData: null));
            }
        }

        // ImportFromUrlAsync returns an UNSAVED entity — here it is mapped to the preview DTO and
        // deliberately NEVER persisted (that is the whole point of this endpoint).
        var result = await importService.ImportFromUrlAsync(req.Url, caller.HouseholdId, caller.UserId, ct);

        if (result.Success && result.Recipe is not null)
        {
            return Results.Ok(new RecipeImportPreviewDto(
                Success: true,
                Recipe: MapPreview(result.Recipe),
                ErrorMessage: null,
                ErrorType: null,
                ExistingRecipeId: null,
                ExistingRecipeName: null,
                PartialData: null));
        }

        return Results.Ok(new RecipeImportPreviewDto(
            Success: false,
            Recipe: null,
            ErrorMessage: result.ErrorMessage,
            ErrorType: result.ErrorType.ToString(),
            ExistingRecipeId: null,
            ExistingRecipeName: null,
            PartialData: MapPartial(result.PartialData)));
    }

    // ─── Connected households ──────────────────────────────────────────────────────

    private static async Task<IResult> GetConnections(
        CallerScope caller,
        IHouseholdConnectionService connectionService,
        CancellationToken ct)
    {
        var connections = await connectionService.GetConnectedHouseholdsAsync(caller.HouseholdId, ct);
        return Results.Ok(connections.Select(c => new ConnectedHouseholdDto(c.HouseholdId, c.HouseholdName)).ToList());
    }

    private static async Task<IResult> ListConnectedRecipes(
        int chId,
        [FromQuery] string? q,
        CallerScope caller,
        IRecipeService recipeService,
        IRecipeProjectionService projection,
        IHouseholdConnectionService connectionService,
        CancellationToken ct)
    {
        if (!await connectionService.AreHouseholdsConnectedAsync(caller.HouseholdId, chId, ct))
        {
            return Forbidden();
        }

        var recipes = await recipeService.GetRecipesFromConnectedHouseholdAsync(caller.HouseholdId, chId, q, ct);
        var items = recipes.Select(projection.ToListItem).ToList();
        // Same shape as the own list (favorites always empty for a connected household).
        return Results.Ok(new RecipeListDto(items, Array.Empty<int>()));
    }

    private static async Task<IResult> GetConnectedRecipe(
        int chId,
        int recipeId,
        CallerScope caller,
        IRecipeService recipeService,
        IRecipeProjectionService projection,
        IHouseholdConnectionService connectionService,
        CancellationToken ct)
    {
        if (!await connectionService.AreHouseholdsConnectedAsync(caller.HouseholdId, chId, ct))
        {
            return Forbidden();
        }

        // The connected-household fetch (a Tenant bypass, connection-gated above) — the only single-fetch.
        var recipe = await recipeService.GetConnectedRecipeAsync(chId, recipeId, ct);
        if (recipe is null) return Results.NotFound(new { message = "Recipe not found." });

        // Strip author for connected reads (privacy — mirrors GetRecipesFromConnectedHouseholdAsync excluding CreatedBy).
        return Results.Ok(projection.ToFull(recipe, includeAuthor: false));
    }

    private static async Task<IResult> CopyConnectedRecipe(
        int chId,
        int recipeId,
        CallerScope caller,
        IRecipeService recipeService,
        IHouseholdConnectionService connectionService,
        CancellationToken ct)
    {
        if (!await connectionService.AreHouseholdsConnectedAsync(caller.HouseholdId, chId, ct))
        {
            return Forbidden();
        }

        // Validate the source exists in the connected household before copying (clean 404, no NRE in the service).
        var source = await recipeService.GetConnectedRecipeAsync(chId, recipeId, ct);
        if (source is null) return Results.NotFound(new { message = "Recipe not found." });

        var copy = await recipeService.CopyRecipeFromConnectedHouseholdAsync(chId, recipeId, caller.HouseholdId, caller.UserId, ct);
        return Results.Created($"/api/recipes/{copy.RecipeId}", new { recipeId = copy.RecipeId });
    }

    // ─── Drafts ────────────────────────────────────────────────────────────────────

    private static async Task<IResult> GetDraft(
        [FromQuery] int? recipeId,
        CallerScope caller,
        IDraftService draftService,
        CancellationToken ct)
    {
        // recipeId omitted ⇒ "new recipe" draft ⇒ 0 sentinel (matches SaveDraft).
        var draft = await draftService.GetDraftAsync(caller.HouseholdId, caller.UserId, recipeId ?? 0, ct);
        // 204 when there's no draft (the island's request<T> treats No-Content as null); 200 + body otherwise.
        return draft is null ? Results.NoContent() : Results.Ok(draft);
    }

    private static async Task<IResult> SaveDraft(
        SaveDraftRequest req,
        CallerScope caller,
        IDraftService draftService,
        CancellationToken ct)
    {
        if (!ImagePathPolicy.TryNormalize(req.ImagePath, caller.HouseholdId, out var imagePath))
        {
            return Results.BadRequest(new { message = "Image path is not valid." });
        }

        // Map the flat request to DraftService's RecipeDraftData (which it serializes to the draft row).
        var draft = new RecipeDraftData(
            req.Name, req.Description, req.Instructions, imagePath, req.SourceUrl,
            req.Servings, req.PrepTimeMinutes, req.CookTimeMinutes,
            (req.Ingredients ?? new List<DraftIngredientBody>())
                .Select(i => new IngredientDraftData(i.Name, i.Quantity, i.Unit, i.Category, i.Notes, i.GroupName, i.SortOrder))
                .ToList(),
            // A base version means nothing without a recipe to be based on, so a new-recipe draft stores none.
            req.RecipeId is null or 0 ? null : req.BaseVersion,
            req.RecipeType);

        // recipeId null ⇒ "new recipe" draft ⇒ 0 sentinel (RecipeDraft's composite PK can't take null).
        await draftService.SaveDraftAsync(caller.HouseholdId, caller.UserId, req.RecipeId ?? 0, draft, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteDraft(
        [FromQuery] int? recipeId,
        CallerScope caller,
        IDraftService draftService,
        CancellationToken ct)
    {
        await draftService.DeleteDraftAsync(caller.HouseholdId, caller.UserId, recipeId ?? 0, ct);
        return Results.NoContent();
    }

    // ─── Helpers ───────────────────────────────────────────────────────────────────

    /// <summary>A 403 with a non-empty body, giving callers specific detail instead of the generic /api backfill.</summary>
    private static IResult Forbidden() =>
        Results.Json(new { message = "Households are not connected." }, statusCode: StatusCodes.Status403Forbidden);

    /// <summary>Map a write request to a <see cref="Recipe"/>. RecipeId 0 ⇒ create (service assigns the id).</summary>
    private static Recipe MapToRecipe(RecipeWriteRequest req, int householdId, int recipeId, string? imagePath) => new()
    {
        HouseholdId = householdId,
        RecipeId = recipeId,
        Name = req.Name.Trim(),
        Description = NullIfBlank(req.Description),
        Instructions = NullIfBlank(req.Instructions),
        SourceUrl = NullIfBlank(req.SourceUrl),
        Servings = req.Servings,
        PrepTimeMinutes = req.PrepTimeMinutes,
        CookTimeMinutes = req.CookTimeMinutes,
        RecipeType = req.RecipeType,
        ImagePath = imagePath, // validated by ImagePathPolicy in the handler
        Ingredients = (req.Ingredients ?? new List<RecipeIngredientWrite>())
            .Where(ing => ing is not null) // a JSON null element is no ingredient, not an NRE 500 (quest 9b750f8c)
            .Select((ing, i) => new RecipeIngredient
            {
                // An explicit JSON null name binds despite the non-nullable annotation; treat it as the empty name it
                // already allows, instead of an NRE 500 (quest 9b750f8c).
                Name = (ing.Name ?? string.Empty).Trim(),
                Quantity = ing.Quantity,
                Unit = NullIfBlank(ing.Unit),
                Category = string.IsNullOrWhiteSpace(ing.Category) ? "Pantry" : ing.Category.Trim(),
                Notes = NullIfBlank(ing.Notes),
                GroupName = NullIfBlank(ing.GroupName),
                SortOrder = i, // recompute 0..n in list order
            })
            .ToList(),
    };

    private static PartialRecipeDataDto? MapPartial(PartialRecipeData? p) => p is null ? null : new(
        p.Name, p.Description, p.Instructions, p.IngredientStrings, p.ImageUrl,
        p.PrepTimeMinutes, p.CookTimeMinutes, p.Servings);

    /// <summary>Map the import service's unsaved <see cref="Recipe"/> to the create-compatible preview shape.</summary>
    private static RecipePreviewDto MapPreview(Recipe recipe) => new(
        recipe.Name,
        recipe.Description,
        recipe.Instructions,
        recipe.SourceUrl,
        recipe.Servings,
        recipe.PrepTimeMinutes,
        recipe.CookTimeMinutes,
        recipe.RecipeType,
        recipe.ImagePath,
        recipe.Ingredients
            .OrderBy(i => i.SortOrder)
            .Select(i => new RecipePreviewIngredientDto(
                i.Name, i.Quantity, i.Unit, i.Category, i.Notes, i.GroupName, i.SortOrder))
            .ToList());

    /// <summary>
    /// Household-scoped exact-SourceUrl duplicate lookup behind import/preview (the EF global filter
    /// excludes soft-deleted rows).
    /// </summary>
    private static async Task<(int RecipeId, string Name)?> FindExistingBySourceUrlAsync(
        IDbContextFactory<ApplicationDbContext> dbFactory, int householdId, string url, CancellationToken ct)
    {
        await using var ctx = await dbFactory.CreateDbContextAsync(ct);
        var existing = await ctx.Recipes
            .Where(r => r.SourceUrl == url)
            .Select(r => new { r.RecipeId, r.Name })
            .FirstOrDefaultAsync(ct);
        return existing is null ? null : (existing.RecipeId, existing.Name);
    }

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // ─── Request DTOs ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Create/update body. <see cref="ImagePath"/> is a path already returned by POST /images.
    /// <see cref="Version"/> is the xmin token from GET, enforced on PUT (stale or missing ⇒ 409); ignored on POST.
    /// </summary>
    public sealed record RecipeWriteRequest(
        [Display(Name = "Recipe name"), RequiredText, MaxTextLength(FieldLengths.Recipe.Name)] string Name,
        [Display(Name = "Description"), MaxTextLength(FieldLengths.Recipe.Description)] string? Description,
        [Display(Name = "Instructions"), MaxTextLength(FieldLengths.Recipe.Instructions)] string? Instructions,
        [Display(Name = "Source URL"), MaxTextLength(FieldLengths.Recipe.SourceUrl)] string? SourceUrl,
        int? Servings,
        int? PrepTimeMinutes,
        int? CookTimeMinutes,
        RecipeType RecipeType,
        string? ImagePath,
        IReadOnlyList<RecipeIngredientWrite> Ingredients,
        uint? Version = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RequestId = null);

    public sealed record RecipeIngredientWrite(
        [Display(Name = "Ingredient name"), MaxTextLength(FieldLengths.RecipeIngredient.Name)] string Name,
        decimal? Quantity,
        [Display(Name = "Ingredient unit"), MaxTextLength(FieldLengths.RecipeIngredient.Unit)] string? Unit,
        [Display(Name = "Ingredient category"), MaxTextLength(FieldLengths.RecipeIngredient.Category)] string Category,
        string? Notes,
        string? GroupName,
        int SortOrder);

    public sealed record ParseIngredientRequest(string Text);

    public sealed record ParseIngredientsRequest(IReadOnlyList<string> Lines);

    public sealed record ImportRequest(string Url, bool Force = false);

    /// <summary>
    /// Draft autosave body — FLAT (recipeId + the draft fields), mapped to DraftService's
    /// <see cref="RecipeDraftData"/> in the handler. The island sends <c>{ recipeId, ...draftFields }</c>
    /// (recipeId omitted/null for a new-recipe draft → 0 sentinel server-side); GET /draft returns the draft
    /// fields (RecipeDraftData). <c>BaseVersion</c> is the xmin token of the recipe the edits started from (null
    /// for a new recipe, or when the editor holds no token); GET /draft returns it as <c>baseVersion</c> so the
    /// restored draft saves with its own base and a stale one answers 409 (quest 0c97a292).
    /// </summary>
    public sealed record SaveDraftRequest(
        int? RecipeId,
        [Display(Name = "Draft name"), RequiredText] string Name,
        string? Description,
        string? Instructions,
        string? ImagePath,
        string? SourceUrl,
        int? Servings,
        int? PrepTimeMinutes,
        int? CookTimeMinutes,
        IReadOnlyList<DraftIngredientBody> Ingredients,
        uint? BaseVersion = null,
        RecipeType? RecipeType = null);

    public sealed record DraftIngredientBody(
        string Name,
        decimal? Quantity,
        string? Unit,
        string Category,
        string? Notes,
        string? GroupName,
        int SortOrder);
}
