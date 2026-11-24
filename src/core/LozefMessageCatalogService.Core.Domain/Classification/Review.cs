using LozefMessageCatalogService.Core.Domain.Common;
using LozefMessageCatalogService.Core.Domain.Contacts;

namespace LozefMessageCatalogService.Core.Domain.Classification;

public sealed class Review : Entity
{
    public Guid Id { get; private set; }
    public Guid ContactId { get; private set; }
    public string ActorId { get; private set; } = string.Empty;
    public string Justification { get; private set; } = string.Empty;
    public string? OldCategoryCode { get; private set; }
    public Priority? OldPriority { get; private set; }
    public string? OldSubject { get; private set; }
    public string NewCategoryCode { get; private set; } = string.Empty;
    public Priority NewPriority { get; private set; }
    public string NewSubject { get; private set; } = string.Empty;
    public DateTime CreatedAt { get; private set; }

    // Idempotency receipt
    public Guid OperationId { get; private set; }
    public string RequestHash { get; private set; } = string.Empty;
    public string? StoredResultJson { get; private set; }

    private Review() { }

    public static Review Create(
        Guid id,
        Guid contactId,
        string actorId,
        string justification,
        string? oldCategoryCode,
        Priority? oldPriority,
        string? oldSubject,
        string newCategoryCode,
        Priority newPriority,
        string newSubject,
        Guid operationId,
        string requestHash,
        DateTime createdAtUtc)
    {
        if (contactId == Guid.Empty) throw new DomainException("review_contact_required", "ContactId is required.");
        if (string.IsNullOrWhiteSpace(actorId)) throw new DomainException("review_actor_required", "Actor is required.");
        string? trimmed = Text.TrimOrNull(justification);
        if (trimmed is null || trimmed.Length < 1 || trimmed.Length > 1000)
            throw new DomainException("review_justification_invalid", "Justification must be 1-1000 characters.");
        if (operationId == Guid.Empty) throw new DomainException("review_operation_required", "OperationId is required.");
        if (!Text.IsValid(newCategoryCode, 1, 50))
            throw new DomainException("review_category_invalid", "Category must be 1-50 characters.");
        if (!Enum.IsDefined(newPriority))
            throw new DomainException("review_priority_invalid", "Invalid priority.");
        string? subject = Text.TrimOrNull(newSubject);
        if (subject is null || subject.Length > 200)
            throw new DomainException("review_subject_invalid", "Subject must be 1-200 characters.");

        return new Review
        {
            Id = id,
            ContactId = contactId,
            ActorId = actorId,
            Justification = trimmed,
            OldCategoryCode = oldCategoryCode,
            OldPriority = oldPriority,
            OldSubject = oldSubject,
            NewCategoryCode = newCategoryCode,
            NewPriority = newPriority,
            NewSubject = subject,
            OperationId = operationId,
            RequestHash = requestHash,
            CreatedAt = DateTime.SpecifyKind(createdAtUtc, DateTimeKind.Utc),
            Version = 1
        };
    }

    public void StoreResult(string resultJson) => StoredResultJson = resultJson;
}

public sealed class RecoveryRequest : Entity
{
    public Guid OperationId { get; private set; }
    public Guid ContactId { get; private set; }
    public string ActorId { get; private set; } = string.Empty;
    public string Justification { get; private set; } = string.Empty;
    public ulong ExpectedVersion { get; private set; }
    public int Generation { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public string? StoredResultJson { get; private set; }

    private RecoveryRequest() { }

    public static RecoveryRequest Create(
        Guid operationId,
        Guid contactId,
        string actorId,
        string justification,
        ulong expectedVersion,
        int generation,
        DateTime createdAtUtc)
    {
        if (operationId == Guid.Empty) throw new DomainException("recovery_operation_required", "OperationId is required.");
        if (contactId == Guid.Empty) throw new DomainException("recovery_contact_required", "ContactId is required.");
        if (string.IsNullOrWhiteSpace(actorId)) throw new DomainException("recovery_actor_required", "Actor is required.");
        string? trimmed = Text.TrimOrNull(justification);
        if (trimmed is null || trimmed.Length < 1 || trimmed.Length > 1000)
            throw new DomainException("recovery_justification_invalid", "Justification must be 1-1000 characters.");
        if (generation < 1) throw new DomainException("recovery_generation_invalid", "Generation must be >= 1.");

        return new RecoveryRequest
        {
            OperationId = operationId,
            ContactId = contactId,
            ActorId = actorId,
            Justification = trimmed,
            ExpectedVersion = expectedVersion,
            Generation = generation,
            CreatedAt = DateTime.SpecifyKind(createdAtUtc, DateTimeKind.Utc),
            Version = 1
        };
    }

    public void StoreResult(string resultJson) => StoredResultJson = resultJson;
}