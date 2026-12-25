using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Entities;

namespace FamilyCoordinationApp.Services;

/// <summary>
/// One autosaved draft. <see cref="BaseVersion"/> is the recipe's xmin token the draft's edits were based on (quest
/// 0c97a292): the SPA restores it and saves with it, so a draft begun before someone else's save answers 409 instead
/// of overwriting that save. <c>null</c> for a new-recipe draft, and for a draft stored before the field existed
/// (the JSON simply lacks the key).
/// </summary>
public record RecipeDraftData(
    string Name,
    string? Description,
    string? Instructions,
    string? ImagePath,
    string? SourceUrl,
    int? Servings,
    int? PrepTimeMinutes,
    int? CookTimeMinutes,
    List<IngredientDraftData> Ingredients,
    uint? BaseVersion = null,
    // null: a draft stored before this field existed.
    RecipeType? RecipeType = null,
    // A new recipe's save that may have landed: null when there is none, and for an edit draft.
    DraftAddAttempt? AddAttempt = null
);

/// <summary>
/// A new recipe's save whose answer was lost, kept with its draft: the request id it was sent with and the exact body
/// sent (<see cref="Sent"/>, as the SPA serialized it). A restored draft that would send that same body sends that same
/// id, so the server answers with the recipe already saved; any edit since is a new id.
/// </summary>
public record DraftAddAttempt(string RequestId, string Sent);

public record IngredientDraftData(
    string Name,
    decimal? Quantity,
    string? Unit,
    string Category,
    string? Notes,
    string? GroupName,
    int SortOrder
);

public interface IDraftService
{
    Task SaveDraftAsync(int householdId, int userId, int? recipeId, RecipeDraftData draft, CancellationToken cancellationToken = default);
    Task<RecipeDraftData?> GetDraftAsync(int householdId, int userId, int? recipeId, CancellationToken cancellationToken = default);
    Task DeleteDraftAsync(int householdId, int userId, int? recipeId, CancellationToken cancellationToken = default);
}

public class DraftService(
    IDbContextFactory<ApplicationDbContext> dbFactory,
    ILogger<DraftService> logger,
    IHouseholdClock clock) : IDraftService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public async Task SaveDraftAsync(int householdId, int userId, int? recipeId, RecipeDraftData draft, CancellationToken cancellationToken = default)
    {
        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);

        var existing = await context.RecipeDrafts
            .FirstOrDefaultAsync(d =>
                d.UserId == userId &&
                d.RecipeId == recipeId,
                cancellationToken);

        var json = JsonSerializer.Serialize(draft, JsonOptions);

        if (existing != null)
        {
            existing.DraftJson = json;
            existing.UpdatedAt = clock.UtcNow;
        }
        else
        {
            context.RecipeDrafts.Add(new RecipeDraft
            {
                UserId = userId,
                RecipeId = recipeId,
                DraftJson = json,
                UpdatedAt = clock.UtcNow
            });
        }

        await context.SaveChangesAsync(cancellationToken);
        logger.LogDebug("Saved draft for recipe {RecipeId} by user {UserId}", recipeId, userId);
    }

    public async Task<RecipeDraftData?> GetDraftAsync(int householdId, int userId, int? recipeId, CancellationToken cancellationToken = default)
    {
        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);

        var draft = await context.RecipeDrafts
            .FirstOrDefaultAsync(d =>
                d.UserId == userId &&
                d.RecipeId == recipeId,
                cancellationToken);

        if (draft == null)
            return null;

        try
        {
            return JsonSerializer.Deserialize<RecipeDraftData>(draft.DraftJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Failed to deserialize draft for recipe {RecipeId}", recipeId);
            return null;
        }
    }

    public async Task DeleteDraftAsync(int householdId, int userId, int? recipeId, CancellationToken cancellationToken = default)
    {
        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);

        var draft = await context.RecipeDrafts
            .FirstOrDefaultAsync(d =>
                d.UserId == userId &&
                d.RecipeId == recipeId,
                cancellationToken);

        if (draft != null)
        {
            context.RecipeDrafts.Remove(draft);
            await context.SaveChangesAsync(cancellationToken);
            logger.LogDebug("Deleted draft for recipe {RecipeId} by user {UserId}", recipeId, userId);
        }
    }
}
