using System.ComponentModel.DataAnnotations;
using FamilyCoordinationApp.Constants;
using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Entities;
using FamilyCoordinationApp.Services;
using FamilyCoordinationApp.Services.AgentAccess;
using FamilyCoordinationApp.Services.Interfaces;
using FamilyCoordinationApp.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace FamilyCoordinationApp.Endpoints;

public static class ShoppingListEndpoints
{
    public static IEndpointRouteBuilder MapShoppingListEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/shopping-lists")
            // Login: the /api gate (the FallbackPolicy in Program.cs), not a per-group RequireAuthorization().
            .RequireTenant()
            .DisableAntiforgery();

        group.MapGet("/", GetActiveLists);
        group.MapPost("/", CreateList);
        group.MapPost("/actions/generate-from-meal-plan", GenerateFromMealPlan);
        // Literal segments win over the {listId:int} template, so /archived never collides with it.
        group.MapGet("/archived", GetArchivedLists);
        group.MapGet("/archived/{listId:int}", GetArchivedList);
        group.MapGet("/{listId:int}", GetList);
        group.MapDelete("/{listId:int}", DeleteList);

        group.MapPatch("/{listId:int}/items/{itemId:int}", PatchItem);
        group.MapPost("/{listId:int}/items", AddItem);
        group.MapDelete("/{listId:int}/items/{itemId:int}", DeleteItem);
        group.MapPost("/{listId:int}/items/sort-orders", UpdateSortOrders);

        group.MapPost("/{listId:int}/actions/toggle-favorite", ToggleFavorite);
        group.MapPost("/{listId:int}/actions/archive", ArchiveList);
        group.MapPost("/{listId:int}/actions/restore", RestoreList);
        group.MapPost("/{listId:int}/actions/regenerate", RegenerateList);
        group.MapPost("/{listId:int}/actions/rename", RenameList);
        group.MapPost("/{listId:int}/actions/clear-checked", ClearChecked);

        return app;
    }

    // ─── Lists ────────────────────────────────────────────────────────────────

    private static async Task<IResult> GetActiveLists(
        CallerScope caller,
        IShoppingListService svc,
        CancellationToken ct)
    {
        var lists = await svc.GetActiveShoppingListsAsync(caller.HouseholdId, ct);
        var summaries = lists
            .OrderByDescending(l => l.IsFavorite)
            .ThenByDescending(l => l.CreatedAt)
            .Select(l => new ShoppingListSummaryDto(
                l.ShoppingListId,
                l.Name,
                l.IsFavorite,
                l.Items.Count,
                l.Items.Count(i => !i.IsChecked)))
            .ToList();

        return Results.Ok(summaries);
    }

    private static async Task<IResult> CreateList(
        CreateListRequest req,
        CallerScope caller,
        IShoppingListService svc,
        CancellationToken ct)
    {
        // Name required + length: CreateListRequest's attributes, checked by the validation filter.
        var list = await svc.CreateShoppingListAsync(caller.HouseholdId, req.Name.Trim(), null, ct);
        return Results.Created(
            $"/api/shopping-lists/{list.ShoppingListId}",
            new ShoppingListSummaryDto(list.ShoppingListId, list.Name, list.IsFavorite, 0, 0));
    }

    private static async Task<IResult> GenerateFromMealPlan(
        GenerateRequest req,
        CallerScope caller,
        IShoppingListGenerator generator,
        IMealPlanService mealPlanService,
        CancellationToken ct)
    {
        if (req.StartDate == default || req.EndDate == default || req.EndDate < req.StartDate)
        {
            return Results.BadRequest(new { message = "Valid start and end dates required" });
        }

        // Use the meal plan containing the start date (matches Blazor page behavior).
        var weekStart = mealPlanService.GetWeekStartDate(req.StartDate);
        // Compared by day number so a start in the last week of DateOnly never adds past MaxValue; once the end is
        // beyond the week, weekEnd and nextWeek both lie before it and are safe to build.
        if (req.EndDate.DayNumber - weekStart.DayNumber > 6)
        {
            var weekEnd = weekStart.AddDays(6);
            var nextWeek = weekEnd.AddDays(1);
            var firstList = req.StartDate == weekEnd
                ? $"{weekEnd:ddd yyyy-MM-dd}"
                : $"{req.StartDate:ddd yyyy-MM-dd} to {weekEnd:ddd yyyy-MM-dd}";
            return Results.BadRequest(new
            {
                message = $"A list covers one Monday–Sunday meal-plan week, so meals after {weekEnd:ddd yyyy-MM-dd} would be left out. " +
                          $"Generate {firstList} first, then a separate list " +
                          $"for each later Monday–Sunday week, starting {nextWeek:ddd yyyy-MM-dd}.",
            });
        }
        var mealPlan = await mealPlanService.GetOrCreateMealPlanAsync(caller.HouseholdId, weekStart, ct);

        var listName = string.IsNullOrWhiteSpace(req.Name)
            ? $"Shopping List {req.StartDate:MMM d}"
            : req.Name.Trim();

        var created = await generator.GenerateFromMealPlanAsync(
            caller.HouseholdId, mealPlan.MealPlanId, listName, req.StartDate, req.EndDate, ct);

        return Results.Created(
            $"/api/shopping-lists/{created.ShoppingListId}",
            new ShoppingListSummaryDto(
                created.ShoppingListId,
                created.Name,
                created.IsFavorite,
                created.Items.Count,
                created.Items.Count(i => !i.IsChecked)));
    }

    private static async Task<IResult> GetList(
        int listId,
        CallerScope caller,
        IShoppingListService svc,
        CancellationToken ct)
    {
        var list = await svc.GetShoppingListAsync(caller.HouseholdId, listId, ct);
        if (list is null || list.IsArchived) return Results.NotFound();

        return Results.Ok(ToListDto(list));
    }

    /// <summary>The past-lists browse read. Favorites-first then CreatedAt desc (service-side sort).</summary>
    private static async Task<IResult> GetArchivedLists(
        bool? favoritesOnly,
        CallerScope caller,
        IShoppingListService svc,
        CancellationToken ct)
    {
        var lists = await svc.GetArchivedShoppingListsAsync(caller.HouseholdId, favoritesOnly, ct);
        var summaries = lists
            .Select(l => new ArchivedListSummaryDto(
                l.ShoppingListId,
                l.Name,
                l.IsFavorite,
                l.Items.Count,
                l.Items.Count(i => !i.IsChecked),
                l.CreatedAt,
                l.MealPlanId != null))
            .ToList();

        return Results.Ok(summaries);
    }

    /// <summary>
    /// Read-only detail for an ARCHIVED list (the pick-items-off surface). <see cref="GetList"/> stays
    /// active-only — its archived→404 is an invariant of the active surface, not an accident.
    /// </summary>
    private static async Task<IResult> GetArchivedList(
        int listId,
        CallerScope caller,
        IShoppingListService svc,
        CancellationToken ct)
    {
        var list = await svc.GetShoppingListAsync(caller.HouseholdId, listId, ct);
        if (list is null || !list.IsArchived)
        {
            return Results.NotFound(new { message = "No archived list with that id." });
        }

        return Results.Ok(ToListDto(list));
    }

    /// <summary>Reopen. Restore only flips IsArchived — deliberately no auto-regenerate; the link is kept.</summary>
    private static async Task<IResult> RestoreList(
        int listId,
        CallerScope caller,
        IShoppingListService svc,
        CancellationToken ct)
    {
        var list = await svc.GetShoppingListAsync(caller.HouseholdId, listId, ct);
        if (list is null || !list.IsArchived)
        {
            return Results.NotFound(new { message = "No archived list with that id." });
        }

        await svc.RestoreShoppingListAsync(caller.HouseholdId, listId, ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Permanent delete, server-enforced past-only: deleting is a two-step act (archive first), so a
    /// mis-tapped delete on the active surface cannot destroy a live list.
    /// </summary>
    private static async Task<IResult> DeleteList(
        int listId,
        CallerScope caller,
        IShoppingListService svc,
        CancellationToken ct)
    {
        var list = await svc.GetShoppingListAsync(caller.HouseholdId, listId, ct);
        if (list is null) return Results.NotFound(new { message = "No list with that id." });
        if (!list.IsArchived)
        {
            return Results.Conflict(new { message = "Archive a list before deleting it." });
        }

        await svc.DeleteShoppingListAsync(caller.HouseholdId, listId, ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Rebuild the generated rows from the linked meal plan (atomic; checked-state, sort position and
    /// quantity edits carry by normalized name — see ShoppingListGenerator). Does NOT change IsArchived:
    /// regenerate and reopen are orthogonal verbs, mirroring restore's no-auto-regenerate ruling.
    /// </summary>
    private static async Task<IResult> RegenerateList(
        int listId,
        CallerScope caller,
        IShoppingListService svc,
        IShoppingListGenerator generator,
        CancellationToken ct)
    {
        var list = await svc.GetShoppingListAsync(caller.HouseholdId, listId, ct);
        if (list is null) return Results.NotFound(new { message = "No list with that id." });
        if (list.MealPlanId is null)
        {
            return Results.Conflict(new { message = "This list is not linked to a meal plan." });
        }

        // The MealPlanId pre-check passed but the plan row itself is gone (deleted since): the generator throws a
        // ConflictException ("The linked meal plan no longer exists.") → 409 at the /api exception branch.
        var updated = await generator.RegenerateShoppingListAsync(caller.HouseholdId, listId, ct);
        return Results.Ok(ToListDto(updated));
    }

    private static async Task<IResult> ToggleFavorite(
        int listId,
        CallerScope caller,
        IShoppingListService svc,
        CancellationToken ct)
    {
        // A missing list is NotFoundException → 404 at the /api exception branch.
        var updated = await svc.ToggleFavoriteAsync(caller.HouseholdId, listId, ct);
        return Results.Ok(new { id = updated.ShoppingListId, isFavorite = updated.IsFavorite });
    }

    private static async Task<IResult> ArchiveList(
        int listId,
        CallerScope caller,
        IShoppingListService svc,
        CancellationToken ct)
    {
        await svc.ArchiveShoppingListAsync(caller.HouseholdId, listId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> RenameList(
        int listId,
        RenameListRequest req,
        CallerScope caller,
        IShoppingListService svc,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        var archived = await IsListArchivedAsync(dbFactory, caller.HouseholdId, listId, ct);
        if (archived is null) return Results.NotFound();
        if (archived == true) return ArchivedListConflict;

        var updated = await svc.RenameShoppingListAsync(caller.HouseholdId, listId, req.Name.Trim(), ct);
        return Results.Ok(new { id = updated.ShoppingListId, name = updated.Name });
    }

    /// <summary>Body: the rows the caller saw checked when its confirmation opened ([] clears nothing). A body without items is
    /// 400. No body at all keeps the legacy "every row checked now" for callers that predate it.</summary>
    public sealed record ClearCheckedRequest(List<ClearCheckedItem>? Items);
    public sealed record ClearCheckedItem(int ItemId, uint Version);

    private static async Task<IResult> ClearChecked(
        int listId,
        ClearCheckedRequest? req,
        CallerScope caller,
        IShoppingListService svc,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        var archived = await IsListArchivedAsync(dbFactory, caller.HouseholdId, listId, ct);
        if (archived is null) return Results.NotFound();
        if (archived == true) return ArchivedListConflict;

        if (req is not null && (req.Items is null || req.Items.Any(i => i is null)))
            return Results.BadRequest(new { message = "items is required: the rows confirmed checked, [] for none" });

        var removed = await svc.ClearCheckedItemsAsync(caller.HouseholdId, listId, ct,
            req?.Items!.Select(i => (i.ItemId, i.Version)).ToList());
        return Results.Ok(new { removed });
    }

    // ─── Items ────────────────────────────────────────────────────────────────

    /// <summary>
    /// null = no such list; true = archived. Archived lists are READ-ONLY for ordinary mutations
    /// (council round 1 on PR #101): the past surface renders them with pick checkboxes only, and the
    /// server enforces what the UI implies. Reopen/delete/regenerate/toggle-favorite are the deliberate
    /// exceptions — they are the past surface's own verbs.
    /// </summary>
    private static async Task<bool?> IsListArchivedAsync(
        IDbContextFactory<ApplicationDbContext> dbFactory, int householdId, int listId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.ShoppingLists
            .Where(l => l.ShoppingListId == listId)
            .Select(l => (bool?)l.IsArchived)
            .FirstOrDefaultAsync(ct);
    }

    private static readonly IResult ArchivedListConflict =
        Results.Conflict(new { message = "This list is archived — reopen it first." });

    private static async Task<IResult> PatchItem(
        int listId,
        int itemId,
        PatchItemRequest req,
        CallerScope caller,
        IShoppingListService svc,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        IHouseholdClock clock,
        CancellationToken ct)
    {
        var archived = await IsListArchivedAsync(dbFactory, caller.HouseholdId, listId, ct);
        if (archived is null) return Results.NotFound();
        if (archived == true) return ArchivedListConflict;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var item = await db.ShoppingListItems
            .Include(i => i.AddedBy)
            .FirstOrDefaultAsync(
                i => i.ShoppingListId == listId
                    && i.ItemId == itemId,
                ct);

        if (item is null) return Results.NotFound();

        if (req.IsChecked is not null && req.IsChecked.Value != item.IsChecked)
        {
            item.IsChecked = req.IsChecked.Value;
            item.CheckedAt = req.IsChecked.Value ? clock.UtcNow : null;
        }
        var unitChanged = req.Unit is not null && req.Unit != item.Unit;
        if (!item.IsManuallyAdded && unitChanged)
        {
            item.QuantityDelta = null;
            item.Quantity = req.Quantity ?? item.Quantity;
        }
        else if (req.Quantity is { } quantity && quantity != item.Quantity)
        {
            // Generated rows record the user's edit as a delta over the generator's own number, so a
            // regenerate can re-apply it to the fresh consolidated quantity. Manual rows have no
            // generator baseline — their quantity IS the truth, no delta.
            if (!item.IsManuallyAdded)
            {
                item.QuantityDelta = ComputeQuantityDelta(quantity, item.UnflooredQuantity, item.QuantityDelta);
            }
            item.Quantity = quantity;
        }
        if (req.Unit is not null) item.Unit = req.Unit;
        if (req.Name is not null) item.Name = req.Name;
        if (req.Category is not null) item.Category = req.Category;

        // req.Version is the item's xmin token from the list GET (quest 8cf3c806, operator answer c). A stale or
        // missing token answers 409 through the /api exception branch, as a gone item answers 404; the SPA reloads.
        // UpdatedByUserId is the caller, stamped by the write step.
        await svc.UpdateItemAsync(item, req.Version ?? ConcurrencySave.MissingToken, ct);

        return Results.Ok(ToItemDto(item));
    }

    /// <summary>The operation name the add dialog's request ids are recorded under, distinct from the agent's tools.</summary>
    private const string UiAddItemOperation = "ui:add_shopping_item";

    /// <summary>
    /// The row a recorded add saved. An item id alone does not name it: ids are max+1 within a list, so deleting the
    /// newest item hands its id to the next one. The time it was added tells the two apart.
    /// </summary>
    private sealed record SavedAdd(int ItemId, long AddedAtMicroseconds);

    /// <summary>Whole microseconds, the precision the database keeps, so a time compares equal after a round trip.</summary>
    private static long Microseconds(DateTime time) => time.Ticks / TimeSpan.TicksPerMicrosecond;

    private static async Task<IResult> AddItem(
        int listId,
        AddItemRequest req,
        CallerScope caller,
        IShoppingListService svc,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        HttpContext http,
        CancellationToken ct)
    {
        var list = await svc.GetShoppingListAsync(caller.HouseholdId, listId, ct);
        if (list is null) return Results.NotFound();
        if (list.IsArchived) return ArchivedListConflict;

        var item = new ShoppingListItem
        {
            HouseholdId = caller.HouseholdId,
            ShoppingListId = listId,
            Name = req.Name.Trim(),
            Quantity = req.Quantity,
            Unit = string.IsNullOrWhiteSpace(req.Unit) ? null : req.Unit.Trim(),
            Category = string.IsNullOrWhiteSpace(req.Category)
                ? CategoryDefaults.DefaultCategory
                : req.Category.Trim(),
            IsManuallyAdded = true,
            AddedByUserId = caller.UserId,
        };

        int savedItemId;
        if (req.RequestId is null)
        {
            // An old open tab sends no id: unchanged behaviour, every request adds a row.
            savedItemId = (await svc.AddManualItemAsync(item, ct)).ItemId;
        }
        else
        {
            // The add dialog keeps one id for every retry of one submission. The id is recorded in the same
            // transaction as the row (AgentOperations), so a retry after a lost answer is recognised, never re-added.
            var payload = new { listId, name = item.Name, quantity = item.Quantity, unit = item.Unit, category = item.Category };
            var runner = http.RequestServices.GetRequiredService<AgentCommandRunner>();
            var outcome = await runner.RunAsync(UiAddItemOperation, req.RequestId, payload, dryRun: false,
                async token =>
                {
                    var added = await svc.AddManualItemAsync(item, token);
                    return new SavedAdd(added.ItemId, Microseconds(added.AddedAt));
                }, ct);
            savedItemId = outcome.Result.ItemId;
            if (outcome.Replayed)
            {
                // Answer with the row as it is now: someone may have checked, renamed or deleted it since.
                await using var current = await dbFactory.CreateDbContextAsync(ct);
                var now = await current.ShoppingListItems
                    .Include(i => i.AddedBy)
                    .FirstOrDefaultAsync(i => i.ShoppingListId == listId && i.ItemId == savedItemId, ct);
                if (now is null || Microseconds(now.AddedAt) != outcome.Result.AddedAtMicroseconds)
                {
                    throw new ConflictException(
                        "That item was already added, and has since been removed from the list. It was not added again.");
                }
                return Results.Ok(ToItemDto(now));
            }
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var withAuthor = await db.ShoppingListItems
            .Include(i => i.AddedBy)
            .FirstAsync(
                i => i.ShoppingListId == listId
                    && i.ItemId == savedItemId,
                ct);

        return Results.Created(
            $"/api/shopping-lists/{listId}/items/{withAuthor.ItemId}",
            ToItemDto(withAuthor));
    }

    private static async Task<IResult> DeleteItem(
        int listId,
        int itemId,
        uint? version,
        CallerScope caller,
        IShoppingListService svc,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        var archived = await IsListArchivedAsync(dbFactory, caller.HouseholdId, listId, ct);
        if (archived is null) return Results.NotFound();
        if (archived == true) return ArchivedListConflict;

        await svc.DeleteItemAsync(caller.HouseholdId, listId, itemId, version ?? ConcurrencySave.MissingToken, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> UpdateSortOrders(
        int listId,
        UpdateSortOrdersRequest req,
        CallerScope caller,
        IShoppingListService svc,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        if (req.Updates is null || req.Updates.Count == 0)
        {
            return Results.Ok(new SortOrdersResult([]));
        }

        var archived = await IsListArchivedAsync(dbFactory, caller.HouseholdId, listId, ct);
        if (archived is null) return Results.NotFound();
        if (archived == true) return ArchivedListConflict;

        var updates = req.Updates
            .Select(u => (u.ItemId, u.SortOrder, (string?)u.Category))
            .ToList();

        // Answer each listed item's token after the save (quest 8cf3c806): a moved item's version advanced, and the
        // SPA's next PATCH on it must carry the new one.
        var versions = await svc.UpdateItemSortOrdersAsync(caller.HouseholdId, listId, updates, ct);
        return Results.Ok(new SortOrdersResult([.. versions.Select(v => new ItemVersionDto(v.ItemId, v.VersionBefore, v.Version))]));
    }

    // ─── Helpers ──────────────────────────────────────────────────────────────


    /// <summary>
    /// The user's cumulative adjustment over the generator's baseline. The baseline is invariant under
    /// repeated edits: baseline = unfloored quantity − (currentDelta ?? 0), so edit → re-edit → revert all
    /// compute against the generator's own number. A delta of zero stores null (no edit to carry).
    /// </summary>
    public static decimal? ComputeQuantityDelta(decimal newQuantity, decimal? currentQuantity, decimal? currentDelta)
    {
        var baseline = (currentQuantity ?? 0) - (currentDelta ?? 0);
        var delta = newQuantity - baseline;
        return delta == 0 ? null : delta;
    }

    private static ShoppingListDto ToListDto(ShoppingList list) => new(
        list.ShoppingListId,
        list.Name,
        list.IsFavorite,
        list.IsArchived,
        list.MealPlanId != null,
        list.Items.Select(ToItemDto).ToList());

    private static ShoppingListItemDto ToItemDto(ShoppingListItem i) => new(
        i.ItemId,
        i.Name,
        i.Quantity,
        i.Unit,
        i.Category,
        i.IsChecked,
        i.CheckedAt,
        i.SortOrder,
        i.AddedBy?.DisplayName,
        i.AddedBy?.Initials,
        i.AddedBy?.PictureUrl,
        i.Version);


    public sealed record PatchItemRequest(
        bool? IsChecked,
        decimal? Quantity,
        [Display(Name = "Unit"), MaxTextLength(FieldLengths.ShoppingListItem.Unit)] string? Unit,
        [Display(Name = "Item name"), MaxTextLength(FieldLengths.ShoppingListItem.Name)] string? Name,
        [Display(Name = "Category"), MaxTextLength(FieldLengths.ShoppingListItem.Category)] string? Category,
        uint? Version = null);

    public sealed record AddItemRequest(
        [Display(Name = "Item name"), RequiredText, MaxTextLength(FieldLengths.ShoppingListItem.Name)] string Name,
        decimal? Quantity,
        [Display(Name = "Unit"), MaxTextLength(FieldLengths.ShoppingListItem.Unit)] string? Unit,
        [Display(Name = "Category"), MaxTextLength(FieldLengths.ShoppingListItem.Category)] string? Category,
        string? RequestId = null);

    public sealed record CreateListRequest(
        [Display(Name = "List name"), RequiredText, MaxTextLength(FieldLengths.ShoppingList.Name)] string Name);

    public sealed record RenameListRequest(
        [Display(Name = "List name"), RequiredText, MaxTextLength(FieldLengths.ShoppingList.Name)] string Name);

    public sealed record GenerateRequest(
        DateOnly StartDate,
        DateOnly EndDate,
        [Display(Name = "List name"), MaxTextLength(FieldLengths.ShoppingList.Name)] string? Name);

    public sealed record SortOrderUpdate(
        int ItemId,
        int SortOrder,
        [Display(Name = "Category"), MaxTextLength(FieldLengths.ShoppingListItem.Category)] string Category);
    public sealed record UpdateSortOrdersRequest(List<SortOrderUpdate> Updates);
    /// <summary>A reordered item's token as the reorder read it (<see cref="VersionBefore"/>) and after its save.</summary>
    public sealed record ItemVersionDto(int Id, uint VersionBefore, uint Version);
    public sealed record SortOrdersResult(List<ItemVersionDto> Items);

    public sealed record ShoppingListDto(
        int Id,
        string Name,
        bool IsFavorite,
        bool IsArchived,
        bool HasMealPlan,
        IReadOnlyList<ShoppingListItemDto> Items);

    public sealed record ShoppingListItemDto(
        int Id,
        string Name,
        decimal? Quantity,
        string? Unit,
        string Category,
        bool IsChecked,
        DateTime? CheckedAt,
        int SortOrder,
        string? AddedByName,
        string? AddedByInitials,
        string? AddedByPictureUrl,
        uint Version);

    public sealed record ShoppingListSummaryDto(
        int Id,
        string Name,
        bool IsFavorite,
        int ItemCount,
        int UncheckedCount);

    /// <summary>Past-lists browse row. CreatedAt is a full UTC instant; HasMealPlan gates regenerate.</summary>
    public sealed record ArchivedListSummaryDto(
        int Id,
        string Name,
        bool IsFavorite,
        int ItemCount,
        int UncheckedCount,
        DateTime CreatedAt,
        bool HasMealPlan);
}
