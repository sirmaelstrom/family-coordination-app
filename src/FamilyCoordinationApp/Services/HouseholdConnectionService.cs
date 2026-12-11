using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Entities;
using FamilyCoordinationApp.Services.Interfaces;

namespace FamilyCoordinationApp.Services;

public class HouseholdConnectionService(
    IDbContextFactory<ApplicationDbContext> dbFactory,
    ILogger<HouseholdConnectionService> logger,
    IHouseholdClock clock) : IHouseholdConnectionService
{
    public const string InvalidInviteError = "Invalid or expired invite code.";

    private const string InviteCharset = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int InviteCodeLength = 6;
    private const int MaxCodeRetries = 10;
    private static readonly TimeSpan DefaultExpiry = TimeSpan.FromHours(48);

    // Simple rate limiting: householdId -> (failCount, windowStart)
    private static readonly ConcurrentDictionary<int, (int Count, DateTime WindowStart)> FailedAttempts = new();
    private const int MaxFailedAttempts = 5;
    private static readonly TimeSpan RateLimitWindow = TimeSpan.FromHours(1);

    public async Task<HouseholdInvite> GenerateInviteAsync(
        int householdId, int userId, TimeSpan? validFor = null, CancellationToken cancellationToken = default)
    {
        var expiry = validFor ?? DefaultExpiry;

        // Invalidate any existing active invites for this household
        await InvalidateInviteAsync(householdId, cancellationToken);

        Exception? lastException = null;

        for (int attempt = 1; attempt <= MaxCodeRetries; attempt++)
        {
            try
            {
                await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);

                var code = GenerateInviteCode();
                var invite = new HouseholdInvite
                {
                    HouseholdId = householdId,
                    InviteCode = code,
                    CreatedByUserId = userId,
                    CreatedAt = clock.UtcNow,
                    ExpiresAt = clock.UtcNow.Add(expiry),
                    IsUsed = false
                };

                context.HouseholdInvites.Add(invite);
                await context.SaveChangesAsync(cancellationToken);

                logger.LogInformation(
                    "Generated invite code for household {HouseholdId} by user {UserId}, expires at {ExpiresAt}",
                    householdId, userId, invite.ExpiresAt);

                return invite;
            }
            catch (DbUpdateException ex) when (attempt < MaxCodeRetries)
            {
                lastException = ex;
                logger.LogWarning(
                    "Invite code collision for household {HouseholdId} (attempt {Attempt}/{MaxRetries}). Retrying.",
                    householdId, attempt, MaxCodeRetries);
            }
        }

        logger.LogError(lastException,
            "Failed to generate unique invite code for household {HouseholdId} after {MaxRetries} attempts",
            householdId, MaxCodeRetries);

        throw new InvalidOperationException(
            $"Failed to generate unique invite code after {MaxCodeRetries} attempts.",
            lastException);
    }

    public async Task<HouseholdInvite?> GetActiveInviteAsync(int householdId, CancellationToken cancellationToken = default)
    {
        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);

        return await context.HouseholdInvites
            .Where(i => !i.IsUsed && i.ExpiresAt > clock.UtcNow)
            .OrderByDescending(i => i.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>Attempts at invalidating before a persistent conflict is reported (409).</summary>
    private const int MaxInvalidateAttempts = 3;

    /// <summary>
    /// Mark every active invite used. Idempotent under a race (quest f1dc7a24): a conflict rolls back the WHOLE save,
    /// so it proves nothing about the other loaded rows. Each attempt therefore re-reads what is still active on a
    /// fresh context and invalidates that; the call succeeds once nothing active remains (a double-clicked cancel, or
    /// an accept consuming one of two codes), and answers 409 only if it keeps losing.
    /// </summary>
    public async Task InvalidateInviteAsync(int householdId, CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);

            var activeInvites = await context.HouseholdInvites
                .Where(i => !i.IsUsed && i.ExpiresAt > clock.UtcNow)
                .ToListAsync(cancellationToken);
            if (activeInvites.Count == 0) return;

            foreach (var invite in activeInvites)
            {
                invite.IsUsed = true;
                invite.UsedAt = clock.UtcNow;
            }

            try
            {
                await context.SaveChangesOrConflictAsync(cancellationToken);
                logger.LogInformation("Invalidated {Count} active invite(s) for household {HouseholdId}",
                    activeInvites.Count, householdId);
                return;
            }
            catch (ConcurrencyConflictException) when (attempt < MaxInvalidateAttempts)
            {
                logger.LogInformation("Invite invalidation for household {HouseholdId} raced another write (attempt {Attempt}); re-reading",
                    householdId, attempt);
            }
        }
    }

    public async Task<(bool IsValid, string? HouseholdName, string? Error)> ValidateInviteCodeAsync(
        string code, int acceptingHouseholdId, CancellationToken cancellationToken = default)
    {
        var normalizedCode = code.Trim().ToUpperInvariant();

        // Rate limiting check
        if (IsRateLimited(acceptingHouseholdId))
        {
            return (false, null, "Too many failed attempts. Please try again later.");
        }

        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);

        // TENANT-SCOPE-OK: invite redemption resolves a code issued by ANOTHER household — cross-household by design;
        // the code is the capability (exact match, then the used/expired/self checks below), rate-limited at HouseholdConnectionService.cs:116
        var invite = await context.HouseholdInvites
            .IgnoreQueryFilters(["Tenant"])
            .Include(i => i.Household)
            .FirstOrDefaultAsync(i => i.InviteCode == normalizedCode, cancellationToken);

        if (invite == null || invite.IsUsed || invite.ExpiresAt <= clock.UtcNow)
        {
            RecordFailedAttempt(acceptingHouseholdId);
            return (false, null, InvalidInviteError);
        }

        // Self-connection guard
        if (invite.HouseholdId == acceptingHouseholdId)
        {
            RecordFailedAttempt(acceptingHouseholdId);
            return (false, null, "You cannot connect to your own household.");
        }

        // Already connected check
        if (await AreHouseholdsConnectedInternalAsync(context, invite.HouseholdId, acceptingHouseholdId, cancellationToken))
        {
            RecordFailedAttempt(acceptingHouseholdId);
            return (false, null, "Your households are already connected.");
        }

        // Reset failed attempts on successful validation
        ResetFailedAttempts(acceptingHouseholdId);

        return (true, invite.Household.Name, null);
    }

    public async Task<(bool Success, string? ConnectedHouseholdName, string? Error)> AcceptInviteAsync(
        string code, int acceptingHouseholdId, int userId, CancellationToken cancellationToken = default)
    {
        var normalizedCode = code.Trim().ToUpperInvariant();

        // Rate limiting check (same 5/hour per-household gate as ValidateInviteCodeAsync)
        if (IsRateLimited(acceptingHouseholdId))
        {
            return (false, null, "Too many failed attempts. Please try again later.");
        }

        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            // Validate the invite
            // TENANT-SCOPE-OK: invite redemption resolves a code issued by ANOTHER household — cross-household by design;
            // the code is the capability (exact match, then the used/expired/self/connected checks below)
            var invite = await context.HouseholdInvites
                .IgnoreQueryFilters(["Tenant"])
                .Include(i => i.Household)
                .FirstOrDefaultAsync(i => i.InviteCode == normalizedCode, cancellationToken);

            if (invite == null || invite.IsUsed || invite.ExpiresAt <= clock.UtcNow)
            {
                RecordFailedAttempt(acceptingHouseholdId);
                return (false, null, InvalidInviteError);
            }

            if (invite.HouseholdId == acceptingHouseholdId)
            {
                RecordFailedAttempt(acceptingHouseholdId);
                return (false, null, "You cannot connect to your own household.");
            }

            if (await AreHouseholdsConnectedInternalAsync(context, invite.HouseholdId, acceptingHouseholdId, cancellationToken))
            {
                RecordFailedAttempt(acceptingHouseholdId);
                return (false, null, "Your households are already connected.");
            }

            // Mark invite as used
            invite.IsUsed = true;
            invite.UsedAt = clock.UtcNow;
            invite.UsedByHouseholdId = acceptingHouseholdId;
            invite.UsedByUserId = userId;

            // Create connection with ordered IDs
            var id1 = Math.Min(invite.HouseholdId, acceptingHouseholdId);
            var id2 = Math.Max(invite.HouseholdId, acceptingHouseholdId);

            var connection = new HouseholdConnection
            {
                HouseholdId1 = id1,
                HouseholdId2 = id2,
                ConnectedAt = clock.UtcNow,
                InitiatedByUserId = invite.CreatedByUserId,
                AcceptedByUserId = userId
            };

            context.HouseholdConnections.Add(connection);
            // The invite row belongs to the INVITING household; marking it used is the one sanctioned cross-tenant
            // write (D9). Inert until WP-03's write step.
            using (context.Tenant.AllowCrossTenantWrite("invite accept writes UsedByHouseholdId on the inviting household's row"))
            {
                // Checked against the invite's loaded xmin: a concurrent accept, cancel or regenerate of the same code
                // (or a household delete's cascade) makes this a conflict, answered below as "already used".
                await context.SaveChangesOrConflictAsync(cancellationToken);
            }
            await transaction.CommitAsync(cancellationToken);

            // Reset failed attempts on success
            ResetFailedAttempts(acceptingHouseholdId);

            logger.LogInformation(
                "Household {AcceptingHouseholdId} connected to household {InvitingHouseholdId} via invite code",
                acceptingHouseholdId, invite.HouseholdId);

            return (true, invite.Household.Name, null);
        }
        catch (ConcurrencyConflictException)
        {
            // The invite row changed between this read and the save. Its only writes mark it used (another accept,
            // or the inviter cancelling or regenerating), so answer the unified invalid/expired outcome (200 with
            // Success = false), as a sequential second accept would, instead of a 409 (quest f1dc7a24).
            await transaction.RollbackAsync(cancellationToken);
            RecordFailedAttempt(acceptingHouseholdId);
            logger.LogInformation("Invite accept for household {HouseholdId} lost a race; the code was used meanwhile",
                acceptingHouseholdId);
            return (false, null, InvalidInviteError);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException
        {
            SqlState: Npgsql.PostgresErrorCodes.UniqueViolation, ConstraintName: "PK_HouseholdConnections",
        })
        {
            // A double-clicked accept from the SAME household: the winner already inserted this pair's connection,
            // and the loser's insert hits the key before its invite update can conflict. Answer the documented
            // "already connected" outcome instead of a 500 (council round 1 on fca#140, finding 7; pre-existing).
            await transaction.RollbackAsync(cancellationToken);
            logger.LogInformation("Invite accept for household {HouseholdId} lost a race; the households are already connected",
                acceptingHouseholdId);
            return (false, null, "Your households are already connected.");
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(cancellationToken);
            if (ex is DomainException)
            {
                // An expected refusal, not a fault: no Error line.
                logger.LogInformation("Invite accept for household {HouseholdId} refused: {Reason}", acceptingHouseholdId, ex.Message);
            }
            else
            {
                logger.LogError(ex, "Failed to accept invite code for household {HouseholdId}", acceptingHouseholdId);
            }
            throw;
        }
    }

    public async Task<List<ConnectedHouseholdInfo>> GetConnectedHouseholdsAsync(
        int householdId, CancellationToken cancellationToken = default)
    {
        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);

        var connections = await context.HouseholdConnections
            .Where(c => c.HouseholdId1 == householdId || c.HouseholdId2 == householdId)
            .Include(c => c.Household1)
            .Include(c => c.Household2)
            .ToListAsync(cancellationToken);

        return connections.Select(c =>
        {
            var otherHousehold = c.HouseholdId1 == householdId ? c.Household2 : c.Household1;
            return new ConnectedHouseholdInfo(otherHousehold.Id, otherHousehold.Name, c.ConnectedAt);
        }).ToList();
    }

    public async Task<bool> AreHouseholdsConnectedAsync(int id1, int id2, CancellationToken cancellationToken = default)
    {
        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await AreHouseholdsConnectedInternalAsync(context, id1, id2, cancellationToken);
    }

    public async Task DisconnectHouseholdsAsync(int id1, int id2, CancellationToken cancellationToken = default)
    {
        var minId = Math.Min(id1, id2);
        var maxId = Math.Max(id1, id2);

        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);

        var connection = await context.HouseholdConnections
            .FirstOrDefaultAsync(c => c.HouseholdId1 == minId && c.HouseholdId2 == maxId, cancellationToken);

        if (connection != null)
        {
            context.HouseholdConnections.Remove(connection);
            await context.SaveChangesAsync(cancellationToken);

            logger.LogInformation("Disconnected households {Id1} and {Id2}", minId, maxId);
        }
    }

    private static string GenerateInviteCode()
    {
        return string.Create(InviteCodeLength, InviteCharset, (span, charset) =>
        {
            for (int i = 0; i < span.Length; i++)
            {
                span[i] = charset[RandomNumberGenerator.GetInt32(charset.Length)];
            }
        });
    }

    private static async Task<bool> AreHouseholdsConnectedInternalAsync(
        ApplicationDbContext context, int id1, int id2, CancellationToken cancellationToken)
    {
        var minId = Math.Min(id1, id2);
        var maxId = Math.Max(id1, id2);

        return await context.HouseholdConnections
            .AnyAsync(c => c.HouseholdId1 == minId && c.HouseholdId2 == maxId, cancellationToken);
    }

    private bool IsRateLimited(int householdId)
    {
        if (!FailedAttempts.TryGetValue(householdId, out var entry))
            return false;

        // Reset if window has expired
        if (clock.UtcNow - entry.WindowStart > RateLimitWindow)
        {
            FailedAttempts.TryRemove(householdId, out _);
            return false;
        }

        return entry.Count >= MaxFailedAttempts;
    }

    private void RecordFailedAttempt(int householdId)
    {
        FailedAttempts.AddOrUpdate(
            householdId,
            _ => (1, clock.UtcNow),
            (_, existing) =>
            {
                // Reset window if expired
                if (clock.UtcNow - existing.WindowStart > RateLimitWindow)
                    return (1, clock.UtcNow);

                return (existing.Count + 1, existing.WindowStart);
            });
    }

    private static void ResetFailedAttempts(int householdId)
    {
        FailedAttempts.TryRemove(householdId, out _);
    }

    /// <summary>
    /// Exposed for testing — clears rate limiting state.
    /// </summary>
    internal static void ClearRateLimitState()
    {
        FailedAttempts.Clear();
    }
}
