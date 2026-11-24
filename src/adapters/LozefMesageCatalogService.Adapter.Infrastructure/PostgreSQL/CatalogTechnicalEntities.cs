using LozefMessageCatalogService.Core.Domain.Classification;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

/// <summary>Immutable published content, frozen at publication time.</summary>
public sealed class CatalogRevisionSnapshotRow
{
    public Guid RevisionId { get; set; }
    public string PayloadJson { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

/// <summary>Editable draft content. Replaced atomically after full validation.</summary>
public sealed class CatalogDraftContentRow
{
    public Guid RevisionId { get; set; }
    public string PayloadJson { get; set; } = string.Empty;
    public ulong Version { get; set; }
}

/// <summary>Singleton pointer to the active published revision.</summary>
public sealed class CatalogPublicationRow
{
    public int Id { get; set; }
    public Guid? RevisionId { get; set; }
    public ulong Version { get; set; }
}

/// <summary>Append-only administrative audit. Actor comes from trusted identity.</summary>
public sealed class CatalogAuditRow
{
    public Guid Id { get; set; }
    public Guid RevisionId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string Actor { get; set; } = string.Empty;
    public DateTime OccurredAt { get; set; }
    public string? Justification { get; set; }
    public string? BeforeJson { get; set; }
    public string? AfterJson { get; set; }
    public long RevisionVersion { get; set; }
}
