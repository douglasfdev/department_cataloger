using LozefMessageCatalogService.Core.Domain.Common;

namespace LozefMessageCatalogService.Core.Domain.Contacts;

public sealed class ProcessingOperation : Entity
{
    public Guid Id { get; private set; }
    public Guid ContactId { get; private set; }
    public ProcessingStage Stage { get; private set; }
    public int Generation { get; private set; }
    public ProcessingStatus Status { get; private set; }
    public int AttemptCount { get; private set; }
    public DateTime? NextAttemptAt { get; private set; }
    public DateTime? StartedAt { get; private set; }
    public DateTime? DeadlineAt { get; private set; }
    public string? LeaseOwner { get; private set; }
    public DateTime? LeaseUntil { get; private set; }
    public long FencingToken { get; private set; }
    public string? LastErrorCode { get; private set; }
    public string? SanitizedReason { get; private set; }
    public string PolicyVersion { get; private set; } = string.Empty;

    private ProcessingOperation() { }

    private ProcessingOperation(
        Guid id,
        Guid contactId,
        ProcessingStage stage,
        int generation,
        string policyVersion,
        DateTime createdAtUtc)
    {
        Id = id;
        ContactId = contactId;
        Stage = stage;
        Generation = generation;
        Status = ProcessingStatus.Pending;
        AttemptCount = 0;
        PolicyVersion = policyVersion;
        NextAttemptAt = createdAtUtc;
        Version = 1;
    }

    public static ProcessingOperation Create(
        Guid id,
        Guid contactId,
        ProcessingStage stage,
        int generation,
        string policyVersion,
        DateTime createdAtUtc)
    {
        if (contactId == Guid.Empty) throw new DomainException("operation_contact_required", "ContactId is required.");
        if (generation < 1) throw new DomainException("operation_generation_invalid", "Generation must be >= 1.");
        return new ProcessingOperation(
            id, contactId, stage, generation, policyVersion, DateTime.SpecifyKind(createdAtUtc, DateTimeKind.Utc));
    }

    /// <summary>Claims the operation for execution. Returns the fencing token to present on completion.</summary>
    public long Claim(string leaseOwner, DateTime leaseUntilUtc, DateTime startedAtUtc, TimeSpan deadline)
    {
        if (Status is ProcessingStatus.Completed or ProcessingStatus.Failed)
            throw new DomainException("operation_not_claimable", $"Operation is {Status}.");
        if (Status == ProcessingStatus.Running && LeaseUntil is not null && LeaseUntil > startedAtUtc)
            throw new DomainException("operation_lease_active", "Operation lease is still active.");

        FencingToken++;
        Status = ProcessingStatus.Running;
        LeaseOwner = leaseOwner;
        LeaseUntil = DateTime.SpecifyKind(leaseUntilUtc, DateTimeKind.Utc);
        StartedAt = DateTime.SpecifyKind(startedAtUtc, DateTimeKind.Utc);
        DeadlineAt = startedAtUtc.Add(deadline);
        Version++;
        return FencingToken;
    }

    public void RenewLease(DateTime leaseUntilUtc)
    {
        if (Status != ProcessingStatus.Running)
            throw new DomainException("operation_not_running", "Cannot renew lease of a non-running operation.");
        LeaseUntil = DateTime.SpecifyKind(leaseUntilUtc, DateTimeKind.Utc);
        Version++;
    }

    public void RecordAttempt(int attemptCount, DateTime? nextAttemptAtUtc, string? errorCode, string? reason)
    {
        AttemptCount = attemptCount;
        NextAttemptAt = nextAttemptAtUtc is null ? null : DateTime.SpecifyKind(nextAttemptAtUtc.Value, DateTimeKind.Utc);
        LastErrorCode = errorCode;
        SanitizedReason = reason;
        Status = ProcessingStatus.Pending;
        LeaseOwner = null;
        LeaseUntil = null;
        Version++;
    }

    /// <summary>Final write requires the same owner, fencing token and version.</summary>
    public void Complete(string leaseOwner, long fencingToken, ulong expectedVersion)
    {
        EnsureFencing(leaseOwner, fencingToken, expectedVersion);
        Status = ProcessingStatus.Completed;
        LeaseOwner = null;
        LeaseUntil = null;
        Version++;
    }

    public void Suspend(string leaseOwner, long fencingToken, ulong expectedVersion, string reason)
    {
        EnsureFencing(leaseOwner, fencingToken, expectedVersion);
        Status = ProcessingStatus.Suspended;
        SanitizedReason = reason;
        LeaseOwner = null;
        LeaseUntil = null;
        Version++;
    }

    public void Fail(string leaseOwner, long fencingToken, ulong expectedVersion, string errorCode, string reason)
    {
        EnsureFencing(leaseOwner, fencingToken, expectedVersion);
        Status = ProcessingStatus.Failed;
        LastErrorCode = errorCode;
        SanitizedReason = reason;
        LeaseOwner = null;
        LeaseUntil = null;
        Version++;
    }

    private void EnsureFencing(string leaseOwner, long fencingToken, ulong expectedVersion)
    {
        if (Status != ProcessingStatus.Running)
            throw new DomainException("operation_not_running", "Operation is not running.");
        if (!string.Equals(LeaseOwner, leaseOwner, StringComparison.Ordinal))
            throw new DomainException("operation_lease_lost", "Lease owner does not match.");
        if (FencingToken != fencingToken)
            throw new DomainException("operation_fencing_mismatch", "Fencing token is stale.");
        if (Version != expectedVersion)
            throw new DomainException("operation_version_mismatch", "Version mismatch.");
    }

    public bool IsLeaseExpired(DateTime nowUtc) => Status == ProcessingStatus.Running && LeaseUntil is not null && LeaseUntil <= nowUtc;

    public bool IsDeadlineExceeded(DateTime nowUtc) => DeadlineAt is not null && nowUtc > DeadlineAt;
}

public enum ProcessingStage
{
    Classify,
    Dispatch
}

public enum ProcessingStatus
{
    Pending,
    Running,
    Completed,
    Suspended,
    Failed
}