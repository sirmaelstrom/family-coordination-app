namespace FamilyCoordinationApp.Services.AgentAccess;

/// <summary>
/// The app's own add-once forms (the shopping item, the chore quick-add, the recipe form and import, the meal
/// picker's new recipe). Each sends one request id per submission and keeps it for every retry; the id is recorded
/// through <see cref="AgentCommandRunner"/> in the same transaction as the new row, so a retry whose first answer was
/// lost is answered with the saved row. A refused id is worded for a person, who never chose it.
/// </summary>
public static class UiAddOnce
{
    /// <summary>Whole microseconds, the precision the database keeps, so a time compares equal after a round trip.</summary>
    public static long Microseconds(DateTime time) => time.Ticks / TimeSpan.TicksPerMicrosecond;

    public static Task<AgentWriteOutcome<T>> RunUiAddAsync<T>(
        this AgentCommandRunner runner,
        string operation,
        string requestId,
        object payload,
        Func<CancellationToken, Task<T>> write,
        CancellationToken ct) =>
        runner.RunAsync(operation, requestId, payload, dryRun: false, write, ct, RequestIdReader.Person);

    /// <summary>The saved result of this exact submission, or null when it was never saved. See <see cref="AgentCommandRunner.TryReplayAsync{T}"/>.</summary>
    public static Task<AgentWriteOutcome<T>?> TryReplayUiAddAsync<T>(
        this AgentCommandRunner runner,
        string operation,
        string requestId,
        object payload,
        CancellationToken ct) =>
        runner.TryReplayAsync<T>(operation, requestId, payload, dryRun: false, ct, RequestIdReader.Person);
}
