using System.Collections.Immutable;
using LozefMessageCatalogService.Core.Domain.Common;

namespace LozefMessageCatalogService.Core.Domain.Classification;

/// <summary>
/// Immutable catalog revision. Represents a versioned snapshot of the classification catalog.
/// Each revision is either Draft or Published. Only one revision can be Published at a time.
/// </summary>
public sealed class CatalogRevision : Entity
{
    /// <summary>Stable revision ID (UUID).</summary>
    public Guid Id { get; private set; }

    /// <summary>Semantic version string (e.g., "2.1.0").</summary>
    public string SemanticVersion { get; private set; } = string.Empty;

    /// <summary>Revision state.</summary>
    public CatalogRevisionState State { get; private set; }

    /// <summary>UTC timestamp when this revision was created.</summary>
    public DateTime CreatedAt { get; private set; }

    /// <summary>UTC timestamp when this revision was published (null if draft).</summary>
    public DateTime? PublishedAt { get; private set; }

    /// <summary>Actor who created/published this revision.</summary>
    public string CreatedBy { get; private set; } = string.Empty;

    /// <summary>Justification for this revision (audit).</summary>
    public string? Justification { get; private set; }

    /// <summary>Previous published revision ID (for audit trail).</summary>
    public Guid? PreviousPublishedRevisionId { get; private set; }

    public string? PublishedBy { get; private set; }
    public void TouchDraft()
    {
        if (State != CatalogRevisionState.Draft)
            throw new DomainException("catalog_revision_not_draft", "Only drafts are editable.");
        Version++;
    }

    public void SetPublicationJustification(string justification)
    {
        if (State != CatalogRevisionState.Draft || !Text.IsValid(justification, 1, 2000))
            throw new DomainException("catalog_revision_justification_invalid", "Draft and justification required.");
        Justification = justification;
    }
    private CatalogRevision() { }

    private CatalogRevision(Guid id, string semanticVersion, string createdBy, string? justification, Guid? previousPublishedRevisionId)
    {
        Id = id;
        SemanticVersion = semanticVersion;
        State = CatalogRevisionState.Draft;
        CreatedAt = DateTime.UtcNow;
        CreatedBy = createdBy;
        Justification = justification;
        PreviousPublishedRevisionId = previousPublishedRevisionId;
        // Version (ulong from Entity) starts at 1 for optimistic concurrency
    }

    /// <summary>
    /// Creates a new draft catalog revision.
    /// </summary>
    public static CatalogRevision CreateDraft(string semanticVersion, string createdBy, string? justification = null, Guid? previousPublishedRevisionId = null)
    {
        if (!Text.IsValid(semanticVersion, 1, 50) || !System.Text.RegularExpressions.Regex.IsMatch(
                semanticVersion, @"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?$"))
            throw new DomainException("catalog_revision_version_invalid", "Version must be semantic version 1-50 characters.");

        if (!Text.IsValid(createdBy, 1, 200))
            throw new DomainException("catalog_revision_actor_invalid", "CreatedBy must be 1-200 characters.");

        if (justification is not null && !Text.HasMaxLength(justification, 2000))
            throw new DomainException("catalog_revision_justification_invalid", "Justification must be at most 2000 characters.");

        return new CatalogRevision(Guid.NewGuid(), semanticVersion, createdBy, justification, previousPublishedRevisionId);
    }

    /// <summary>
    /// Publishes this draft revision. Can only be called once, on a Draft revision.
    /// </summary>
    public void Publish(string publishedBy)
    {
        if (State != CatalogRevisionState.Draft)
            throw new DomainException("catalog_revision_not_draft", "Only draft revisions can be published.");

        if (!Text.IsValid(publishedBy, 1, 200))
            throw new DomainException("catalog_revision_actor_invalid", "PublishedBy must be 1-200 characters.");

        State = CatalogRevisionState.Published;
        PublishedAt = DateTime.UtcNow;
        PublishedBy = publishedBy;
        Version++; // Increment optimistic concurrency version
    }

    /// <summary>
    /// Marks this revision as superseded (when a newer revision is published).
    /// </summary>
    public void Supersede()
    {
        if (State != CatalogRevisionState.Published)
            throw new DomainException("catalog_revision_not_published", "Only published revisions can be superseded.");

        State = CatalogRevisionState.Superseded;
        Version++; // Increment optimistic concurrency version
    }

    /// <summary>
    /// Archives this revision (soft delete, preserves history).
    /// </summary>
    public void Archive(string archivedBy)
    {
        if (!Text.IsValid(archivedBy, 1, 200))
            throw new DomainException("catalog_revision_actor_invalid", "ArchivedBy must be 1-200 characters.");
        if (State == CatalogRevisionState.Published)
            throw new DomainException("catalog_revision_published_archive", "Publish a successor before archiving.");

        State = CatalogRevisionState.Archived;
        Version++; // Increment optimistic concurrency version
    }
}

/// <summary>
/// State of a catalog revision.</summary>
public enum CatalogRevisionState
{
    /// <summary>Draft revision, not yet published.</summary>
    Draft = 0,

    /// <summary>Currently active published revision.</summary>
    Published = 1,

    /// <summary>Previously published, now superseded by a newer revision.</summary>
    Superseded = 2,

    /// <summary>Archived (soft delete), preserved for audit.</summary>
    Archived = 3
}