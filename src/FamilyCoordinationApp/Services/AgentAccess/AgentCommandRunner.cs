using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Configurations;
using FamilyCoordinationApp.Data.Entities;
using FamilyCoordinationApp.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace FamilyCoordinationApp.Services.AgentAccess;

/// <summary>How an agent write ended: the result, and whether it was only previewed or replayed from a retry.</summary>
public sealed record AgentWriteOutcome<T>(T Result, bool DryRun, bool Replayed);

/// <summary>
/// Who reads a refused request id. An agent is told about the requestId it chose and what to do with it; a person
/// using one of the app's own forms never chose one, so the refusal says what happened in plain words.
/// </summary>
public enum RequestIdReader
{
    Agent,
    Person,
}

/// <summary>
/// Runs one agent write (quest 8bfa42cf) in one database transaction shared by every service context it opens
/// (<see cref="AgentUnitOfWork"/>), together with its <see cref="AgentOperation"/> record:
/// <list type="bullet">
/// <item><b>Dry run</b>: the write runs through the same domain code and is rolled back. Nothing persists, not even
/// an empty meal plan, and no operation record is kept.</item>
/// <item><b>Commit</b>: the record is claimed FIRST, then the write runs, then the record stores the result, then one
/// commit. A concurrent request with the same key blocks on the record's unique index until this one commits, and is
/// then answered from the record. A failed write rolls back record and rows alike. A commit that was sent and not
/// confirmed is the one unknown outcome, thrown as <see cref="AgentCommitOutcomeUnknownException"/>; a retry with the
/// same request id settles it (a replay if it was saved, one run if it was not).</item>
/// <item><b>Retry</b>: the same member, request id and payload replays the stored result without running again; the
/// same id with a different payload is a <see cref="ConflictException"/>; an id older than
/// <see cref="RetentionWindow"/> is refused rather than run a second time.</item>
/// </list>
/// </summary>
public sealed partial class AgentCommandRunner(
    IDbContextFactory<ApplicationDbContext> dbFactory,
    AgentUnitOfWork unitOfWork,
    ITenantContext tenant,
    IHouseholdClock clock,
    ILogger<AgentCommandRunner> logger)
{
    /// <summary>How long a request id stays answerable. Older ids are refused, never run again.</summary>
    public static readonly TimeSpan RetentionWindow = TimeSpan.FromDays(7);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The advisory-lock class for "agent writes of household N" (household ids are positive; -1 is never one).</summary>
    private const int WriteLockClass = -1;

    [GeneratedRegex("^[A-Za-z0-9._:-]{8,100}$")]
    private static partial Regex RequestIdPattern();

    public async Task<AgentWriteOutcome<T>> RunAsync<T>(
        string tool,
        string? requestId,
        object payload,
        bool dryRun,
        Func<CancellationToken, Task<T>> write,
        CancellationToken ct = default,
        RequestIdReader reader = RequestIdReader.Agent)
    {
        var (userId, householdId) = CheckCaller(requestId);
        var payloadHash = Hash(tool, payload);

        // The owner context opens and owns the connection; every context the services create while the unit of work
        // is active borrows it and enlists in the transaction.
        await using var owner = await dbFactory.CreateDbContextAsync(ct);
        await owner.Database.OpenConnectionAsync(ct);
        await using var transaction = await owner.Database.BeginTransactionAsync(ct);
        // Hands the owner context's open connection to TenantDbContextFactory so the services' contexts enlist in this
        // TENANT-SCOPE-OK: transaction; no SQL runs through it here, and every context built on it carries this scope's tenant.
        unitOfWork.Begin(owner.Database.GetDbConnection(), transaction.GetDbTransaction());
        try
        {
            // One agent write per household at a time. Each write holds its new rows uncommitted until the end, so
            // concurrent writes would keep colliding on IKeyAllocator's max+1 ids for longer than its retries last.
            // Agent writes are few. Of the UI's own writes only the add-once creates take this lock.
            // TENANT-SCOPE-OK: the advisory lock is keyed by the caller tenant's own household id.
            await owner.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({WriteLockClass}, {householdId})", ct);

            if (dryRun)
            {
                var preview = await write(ct);
                await transaction.RollbackAsync(ct);
                return new AgentWriteOutcome<T>(preview, DryRun: true, Replayed: false);
            }

            if (await ReplayAsync<T>(owner, userId, requestId, tool, payloadHash, reader, ct) is { } replayed)
            {
                await transaction.RollbackAsync(ct);
                return replayed;
            }

            var record = new AgentOperation
            {
                UserId = userId,
                RequestId = requestId,
                Tool = tool,
                PayloadHash = payloadHash,
                ResultJson = "null",
                CreatedAt = clock.UtcNow,
            };
            owner.AgentOperations.Add(record);
            try
            {
                // Claim the key. A concurrent identical request's uncommitted claim makes this wait; once it commits,
                // this is a unique violation and the committed record answers below.
                await owner.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (UniqueViolation.Of(ex)?.ConstraintName == AgentOperationConfiguration.RequestIndexName)
            {
                owner.Entry(record).State = EntityState.Detached;
                var winner = await ReplayAsync<T>(owner, userId, requestId, tool, payloadHash, reader, ct)
                    ?? throw new ConflictException(reader == RequestIdReader.Person
                        ? NotSavedAsSent
                        : "That requestId is in use by another change. Use a new requestId.");
                await transaction.RollbackAsync(ct);
                return winner;
            }

            var result = await write(ct);
            record.ResultJson = JsonSerializer.Serialize(result, Json);
            await owner.SaveChangesAsync(ct);
            try
            {
                await transaction.CommitAsync(ct);
            }
            catch (Exception ex)
            {
                // Everything above failed before COMMIT was sent, so it rolled back for certain. From here the
                // database may have committed and only the answer was lost. Say so by type: a caller that made
                // something outside the transaction must not undo it on this failure.
                logger.LogError(ex, "Agent write {Tool} for user {UserId} (request {RequestId}): the commit was not confirmed, outcome unknown",
                    tool, userId, requestId);
                throw new AgentCommitOutcomeUnknownException(tool, ex);
            }

            logger.LogInformation("Agent write {Tool} committed for user {UserId} (request {RequestId})", tool, userId, requestId);
            return new AgentWriteOutcome<T>(result, DryRun: false, Replayed: false);
        }
        finally
        {
            unitOfWork.End();
        }
    }

    /// <summary>
    /// Before slow outside work a write needs first (fetching an image), answer a retry from its record without
    /// doing that work again: the stored result when this member already committed the same change under
    /// <paramref name="requestId"/>, else null. A reused id with another payload or an expired id throws, as in
    /// <see cref="RunAsync{T}"/>. Read-only and outside any transaction; <see cref="RunAsync{T}"/> checks again under
    /// its lock, so a request that commits in between is still answered once.
    /// </summary>
    public async Task<AgentWriteOutcome<T>?> TryReplayAsync<T>(
        string tool, string? requestId, object payload, bool dryRun, CancellationToken ct = default, RequestIdReader reader = RequestIdReader.Agent)
    {
        var (userId, _) = CheckCaller(requestId);
        if (dryRun) return null;
        await using var context = await dbFactory.CreateDbContextAsync(ct);
        return await ReplayAsync<T>(context, userId, requestId, tool, Hash(tool, payload), reader, ct);
    }

    /// <summary>A person's form reused an id for other values: the form starts a new submission on this answer.</summary>
    private const string NotSavedAsSent = "That could not be saved as it was sent. Nothing was changed. Please try again.";

    private (int UserId, int HouseholdId) CheckCaller([System.Diagnostics.CodeAnalysis.NotNull] string? requestId)
    {
        if (tenant.State != TenantState.Caller || tenant.UserId is not { } userId || tenant.HouseholdId is not { } householdId)
        {
            throw new InvalidOperationException("An agent write needs the caller tenant.");
        }
        if (requestId is null || !RequestIdPattern().IsMatch(requestId))
        {
            throw new DomainValidationException(
                "requestId must be 8 to 100 characters of letters, digits, '.', '_', ':' or '-'. " +
                "Generate a new one for each distinct change, and reuse it only to retry the same change.");
        }
        return (userId, householdId);
    }

    private async Task<AgentWriteOutcome<T>?> ReplayAsync<T>(
        ApplicationDbContext owner, int userId, string requestId, string tool, string payloadHash, RequestIdReader reader, CancellationToken ct)
    {
        var existing = await owner.AgentOperations
            .AsNoTracking()
            .Where(operation => operation.UserId == userId && operation.RequestId == requestId)
            .Select(operation => new { operation.Tool, operation.PayloadHash, operation.ResultJson, operation.CreatedAt })
            .FirstOrDefaultAsync(ct);
        if (existing is null) return null;

        if (existing.CreatedAt < clock.UtcNow - RetentionWindow)
        {
            throw new ConflictException(reader == RequestIdReader.Person
                ? "This was first sent more than a week ago, so it was not saved again. Check whether it is already " +
                  "there, and add it again if it is still needed."
                : $"requestId {requestId} was used more than {RetentionWindow.TotalDays:0} days ago and has expired. " +
                  "Read the current state, and use a new requestId if the change is still needed.");
        }
        if (existing.Tool != tool || existing.PayloadHash != payloadHash)
        {
            throw new ConflictException(reader == RequestIdReader.Person
                ? NotSavedAsSent
                : $"requestId {requestId} was already used for a different change ({existing.Tool}). Nothing was changed. " +
                  "Use a new requestId for a new change.");
        }

        logger.LogInformation("Agent write {Tool} replayed for user {UserId} (request {RequestId})", tool, userId, requestId);
        return new AgentWriteOutcome<T>(JsonSerializer.Deserialize<T>(existing.ResultJson, Json)!, DryRun: false, Replayed: true);
    }

    private static string Hash(string tool, object payload) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(tool + "\n" + JsonSerializer.Serialize(payload, Json))));
}
