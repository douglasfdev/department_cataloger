namespace LozefMessageCatalogService.Core.Application.Policies;

/// <summary>
/// Snapshot of the operational policy captured when an operation is scheduled. Immutable so a
/// mid-flight policy change does not alter an in-progress attempt.
/// </summary>
public sealed record OperationalPolicy(
    string Version,
    TimeSpan AiTimeout,
    TimeSpan GenerationDeadline,
    IReadOnlyList<TimeSpan> RetryDelays,
    int MaxAttempts,
    int MaxConcurrency,
    TimeSpan CircuitWindow,
    int CircuitMinimumThroughput,
    double CircuitFailureRatio,
    TimeSpan CircuitOpenDuration)
{
    public static OperationalPolicy Default { get; } = new(
        Version: "1",
        AiTimeout: TimeSpan.FromSeconds(15),
        GenerationDeadline: TimeSpan.FromSeconds(120),
        RetryDelays: new[] { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30) },
        MaxAttempts: 4,
        MaxConcurrency: 4,
        CircuitWindow: TimeSpan.FromSeconds(30),
        CircuitMinimumThroughput: 10,
        CircuitFailureRatio: 0.5,
        CircuitOpenDuration: TimeSpan.FromSeconds(30));
}