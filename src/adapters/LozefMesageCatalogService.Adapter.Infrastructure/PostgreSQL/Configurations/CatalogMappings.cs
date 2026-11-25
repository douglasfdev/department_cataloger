using LozefMessageCatalogService.Core.Domain.Classification;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.Core.Domain.Departments;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL.Configurations;

internal static class UlongConversion
{
    public static PropertyBuilder<ulong> AsBigint(this PropertyBuilder<ulong> b)
        => b.HasConversion(v => unchecked((long)v), v => unchecked((ulong)v));
}

public sealed class ContactConfiguration : IEntityTypeConfiguration<Contact>
{
    public void Configure(EntityTypeBuilder<Contact> b)
    {
        b.ToTable("contacts");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.CustomerId).HasColumnName("customer_id").HasMaxLength(200).IsRequired();
        b.Property(x => x.Channel).HasColumnName("channel").HasMaxLength(50).IsRequired();
        b.Property(x => x.SourceMessageId).HasColumnName("source_message_id").HasMaxLength(200).IsRequired();
        b.Property(x => x.Content).HasColumnName("content").IsRequired();
        b.Property(x => x.ContentHash).HasColumnName("content_hash").HasMaxLength(64).IsRequired();
        b.Property(x => x.ReceivedAt).HasColumnName("received_at");
        b.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        b.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(30);
        b.Property(x => x.CategoryCode).HasColumnName("category_code").HasMaxLength(50);
        b.Property(x => x.Priority).HasColumnName("priority").HasConversion<string?>().HasMaxLength(20);
        b.Property(x => x.Subject).HasColumnName("subject").HasMaxLength(200);
        b.Property(x => x.ClassifiedAt).HasColumnName("classified_at");
        b.Property(x => x.ClassificationSource).HasColumnName("classification_source").HasMaxLength(20);
        b.Property(x => x.DepartmentId).HasColumnName("department_id");
        b.Property(x => x.CatalogVersion).HasColumnName("catalog_version").HasMaxLength(50);
        b.Property(x => x.ProblemId).HasColumnName("problem_id");
        b.Property(x => x.Version).HasColumnName("version").AsBigint().IsConcurrencyToken();

        b.HasIndex(x => new { x.CustomerId, x.Channel, x.SourceMessageId }).IsUnique();
        b.HasIndex(x => new { x.CustomerId, x.ReceivedAt });
        b.HasIndex(x => new { x.DepartmentId, x.Status, x.ReceivedAt });
    }
}

public sealed class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> b)
    {
        b.ToTable("departments");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.Code).HasColumnName("code").HasMaxLength(50).IsRequired();
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(120).IsRequired();
        b.Property(x => x.Active).HasColumnName("active");
        b.Property(x => x.Version).HasColumnName("version").AsBigint().IsConcurrencyToken();
        b.HasIndex(x => x.Code).IsUnique();
    }
}

public sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> b)
    {
        b.ToTable("categories");
        b.HasKey(x => x.Code);
        b.Property(x => x.Code).HasColumnName("code").HasMaxLength(50);
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(120).IsRequired();
        b.Property(x => x.Description).HasColumnName("description").HasMaxLength(1000);
        b.Property(x => x.Enabled).HasColumnName("enabled");
        b.Property(x => x.DepartmentId).HasColumnName("department_id");
        b.Property(x => x.Version).HasColumnName("version").AsBigint().IsConcurrencyToken();
        b.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class CatalogRevisionConfiguration : IEntityTypeConfiguration<CatalogRevision>
{
    public void Configure(EntityTypeBuilder<CatalogRevision> b)
    {
        b.ToTable("catalog_revisions");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.SemanticVersion).HasColumnName("semantic_version").HasMaxLength(50).IsRequired();
        b.Property(x => x.State).HasColumnName("state").HasConversion<int>().IsRequired();
        b.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
        b.Property(x => x.PublishedAt).HasColumnName("published_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by").HasMaxLength(200).IsRequired();
        b.Property(x => x.Justification).HasColumnName("justification").HasMaxLength(2000);
        b.Property(x => x.PublishedBy).HasColumnName("published_by").HasMaxLength(200);
        b.Property(x => x.PreviousPublishedRevisionId).HasColumnName("previous_published_revision_id");
        b.Property(x => x.Version).HasColumnName("version").AsBigint().IsConcurrencyToken();

        b.HasIndex(x => x.State).IsUnique().HasFilter("state = 1"); // At most one Published revision
        b.HasIndex(x => x.SemanticVersion).IsUnique();
        b.HasOne<CatalogRevision>()
            .WithMany()
            .HasForeignKey(x => x.PreviousPublishedRevisionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class CatalogProblemConfiguration : IEntityTypeConfiguration<CatalogProblem>
{
    public void Configure(EntityTypeBuilder<CatalogProblem> b)
    {
        b.ToTable("catalog_problems");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.CategoryCode).HasColumnName("category_code").HasMaxLength(50).IsRequired();
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
        b.Property(x => x.Description).HasColumnName("description").HasMaxLength(2000);
        b.Property(x => x.Synonyms).HasColumnName("synonyms").HasColumnType("text[]");
        b.Property(x => x.PositiveExamples).HasColumnName("positive_examples").HasColumnType("text[]");
        b.Property(x => x.NegativeExamples).HasColumnName("negative_examples").HasColumnType("text[]");
        b.Property(x => x.Inclusions).HasColumnName("inclusions").HasColumnType("text[]");
        b.Property(x => x.Exclusions).HasColumnName("exclusions").HasColumnType("text[]");
        b.Property(x => x.ProductScopes).HasColumnName("product_scopes").HasColumnType("text[]");
        b.Property(x => x.Enabled).HasColumnName("enabled").IsRequired();
        b.Property(x => x.DisplayOrder).HasColumnName("display_order").IsRequired();
        b.Property(x => x.Version).HasColumnName("version").AsBigint().IsConcurrencyToken();

        b.HasIndex(x => new { x.CategoryCode, x.Enabled, x.DisplayOrder });
        b.HasIndex(x => x.Enabled);
        b.HasOne<Category>()
            .WithMany()
            .HasForeignKey(x => x.CategoryCode)
            .HasPrincipalKey(c => c.Code)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class CatalogDraftContentConfiguration : IEntityTypeConfiguration<CatalogDraftContentRow>
{
    public void Configure(EntityTypeBuilder<CatalogDraftContentRow> b)
    {
        b.ToTable("catalog_draft_contents");
        b.HasKey(x => x.RevisionId);
        b.Property(x => x.RevisionId).HasColumnName("revision_id");
        b.Property(x => x.PayloadJson).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
        b.Property(x => x.Version).HasColumnName("version").AsBigint().IsConcurrencyToken();
        b.HasOne<CatalogRevision>().WithMany().HasForeignKey(x => x.RevisionId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class CatalogRevisionSnapshotConfiguration : IEntityTypeConfiguration<CatalogRevisionSnapshotRow>
{
    public void Configure(EntityTypeBuilder<CatalogRevisionSnapshotRow> b)
    {
        b.ToTable("catalog_revision_snapshots");
        b.HasKey(x => x.RevisionId);
        b.Property(x => x.RevisionId).HasColumnName("revision_id");
        b.Property(x => x.PayloadJson).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
        b.Property(x => x.PayloadHash).HasColumnName("payload_hash").HasMaxLength(64).IsRequired();
        b.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
        b.HasOne<CatalogRevision>().WithMany().HasForeignKey(x => x.RevisionId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class CatalogPublicationConfiguration : IEntityTypeConfiguration<CatalogPublicationRow>
{
    public void Configure(EntityTypeBuilder<CatalogPublicationRow> b)
    {
        b.ToTable("catalog_publication");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.RevisionId).HasColumnName("revision_id");
        b.Property(x => x.Version).HasColumnName("version").AsBigint().IsConcurrencyToken();
        b.HasOne<CatalogRevision>().WithMany().HasForeignKey(x => x.RevisionId).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("CK_catalog_publication_singleton", "id = 1"));
    }
}

public sealed class CatalogAuditConfiguration : IEntityTypeConfiguration<CatalogAuditRow>
{
    public void Configure(EntityTypeBuilder<CatalogAuditRow> b)
    {
        b.ToTable("catalog_audits");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.RevisionId).HasColumnName("revision_id");
        b.Property(x => x.Action).HasColumnName("action").HasMaxLength(50).IsRequired();
        b.Property(x => x.Actor).HasColumnName("actor").HasMaxLength(200).IsRequired();
        b.Property(x => x.OccurredAt).HasColumnName("occurred_at").IsRequired();
        b.Property(x => x.Justification).HasColumnName("justification").HasMaxLength(2000);
        b.Property(x => x.BeforeJson).HasColumnName("before").HasColumnType("jsonb");
        b.Property(x => x.AfterJson).HasColumnName("after").HasColumnType("jsonb");
        b.Property(x => x.RevisionVersion).HasColumnName("revision_version");
        b.HasIndex(x => new { x.RevisionId, x.OccurredAt });
        b.HasOne<CatalogRevision>().WithMany().HasForeignKey(x => x.RevisionId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class DispatchConfiguration : IEntityTypeConfiguration<Dispatch>
{
    public void Configure(EntityTypeBuilder<Dispatch> b)
    {
        b.ToTable("dispatches");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.ContactId).HasColumnName("contact_id");
        b.Property(x => x.DepartmentId).HasColumnName("department_id");
        b.Property(x => x.ExpectedContactVersion).HasColumnName("expected_contact_version").AsBigint();
        b.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.ConfirmedAt).HasColumnName("confirmed_at");
        b.Property(x => x.SafeFailureCode).HasColumnName("safe_failure_code").HasMaxLength(50);
        b.Property(x => x.Version).HasColumnName("version").AsBigint().IsConcurrencyToken();
        b.HasIndex(x => x.ContactId).IsUnique();
        b.HasOne<Contact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class DepartmentWorkItemConfiguration : IEntityTypeConfiguration<DepartmentWorkItem>
{
    public void Configure(EntityTypeBuilder<DepartmentWorkItem> b)
    {
        b.ToTable("department_work_items");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.DispatchId).HasColumnName("dispatch_id");
        b.Property(x => x.ContactId).HasColumnName("contact_id");
        b.Property(x => x.DepartmentId).HasColumnName("department_id");
        b.Property(x => x.AvailableAt).HasColumnName("available_at");
        b.Property(x => x.CategoryCode).HasColumnName("category_code").HasMaxLength(50);
        b.Property(x => x.Priority).HasColumnName("priority").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Subject).HasColumnName("subject").HasMaxLength(200);
        b.Property(x => x.Read).HasColumnName("read");
        b.Property(x => x.Version).HasColumnName("version").AsBigint().IsConcurrencyToken();
        b.HasIndex(x => x.DispatchId).IsUnique();
        b.HasIndex(x => x.ContactId).IsUnique();
        b.HasIndex(x => new { x.DepartmentId, x.AvailableAt });
    }
}

public sealed class ProcessingOperationConfiguration : IEntityTypeConfiguration<ProcessingOperation>
{
    public void Configure(EntityTypeBuilder<ProcessingOperation> b)
    {
        b.ToTable("processing_operations");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.ContactId).HasColumnName("contact_id");
        b.Property(x => x.Stage).HasColumnName("stage").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Generation).HasColumnName("generation");
        b.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.AttemptCount).HasColumnName("attempt_count");
        b.Property(x => x.NextAttemptAt).HasColumnName("next_attempt_at");
        b.Property(x => x.StartedAt).HasColumnName("started_at");
        b.Property(x => x.DeadlineAt).HasColumnName("deadline_at");
        b.Property(x => x.LeaseOwner).HasColumnName("lease_owner").HasMaxLength(200);
        b.Property(x => x.LeaseUntil).HasColumnName("lease_until");
        b.Property(x => x.FencingToken).HasColumnName("fencing_token");
        b.Property(x => x.LastErrorCode).HasColumnName("last_error_code").HasMaxLength(100);
        b.Property(x => x.SanitizedReason).HasColumnName("sanitized_reason").HasMaxLength(500);
        b.Property(x => x.PolicyVersion).HasColumnName("policy_version").HasMaxLength(50);
        b.Property(x => x.Version).HasColumnName("version").AsBigint().IsConcurrencyToken();
        b.HasIndex(x => new { x.ContactId, x.Stage, x.Generation }).IsUnique();
    }
}

public sealed class ReviewConfiguration : IEntityTypeConfiguration<Review>
{
    public void Configure(EntityTypeBuilder<Review> b)
    {
        b.ToTable("reviews");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.ContactId).HasColumnName("contact_id");
        b.Property(x => x.ActorId).HasColumnName("actor_id").HasMaxLength(200);
        b.Property(x => x.Justification).HasColumnName("justification").HasMaxLength(1000);
        b.Property(x => x.OldCategoryCode).HasColumnName("old_category_code").HasMaxLength(50);
        b.Property(x => x.OldPriority).HasColumnName("old_priority").HasConversion<string?>().HasMaxLength(20);
        b.Property(x => x.OldSubject).HasColumnName("old_subject").HasMaxLength(200);
        b.Property(x => x.NewCategoryCode).HasColumnName("new_category_code").HasMaxLength(50);
        b.Property(x => x.NewPriority).HasColumnName("new_priority").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.NewSubject).HasColumnName("new_subject").HasMaxLength(200);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.OperationId).HasColumnName("operation_id");
        b.Property(x => x.RequestHash).HasColumnName("request_hash").HasMaxLength(64);
        b.Property(x => x.StoredResultJson).HasColumnName("stored_result_json");
        b.Property(x => x.Version).HasColumnName("version").AsBigint().IsConcurrencyToken();
        b.HasIndex(x => x.OperationId).IsUnique();
    }
}

public sealed class RecoveryRequestConfiguration : IEntityTypeConfiguration<RecoveryRequest>
{
    public void Configure(EntityTypeBuilder<RecoveryRequest> b)
    {
        b.ToTable("recovery_requests");
        b.HasKey(x => x.OperationId);
        b.Property(x => x.OperationId).HasColumnName("operation_id");
        b.Property(x => x.ContactId).HasColumnName("contact_id");
        b.Property(x => x.ActorId).HasColumnName("actor_id").HasMaxLength(200);
        b.Property(x => x.Justification).HasColumnName("justification").HasMaxLength(1000);
        b.Property(x => x.ExpectedVersion).HasColumnName("expected_version").AsBigint();
        b.Property(x => x.Generation).HasColumnName("generation");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.StoredResultJson).HasColumnName("stored_result_json");
        b.Property(x => x.Version).HasColumnName("version").AsBigint();
    }
}

public sealed class TechnicalConfiguration : IEntityTypeConfiguration<EventHandoffRow>
{
    public void Configure(EntityTypeBuilder<EventHandoffRow> b)
    {
        b.ToTable("event_handoffs");
        b.HasKey(x => x.EventId);
        b.Property(x => x.EventId).HasColumnName("event_id");
        b.Property(x => x.ContactId).HasColumnName("contact_id");
        b.Property(x => x.Sequence).HasColumnName("sequence");
        b.Property(x => x.EventType).HasColumnName("event_type").HasMaxLength(80);
        b.Property(x => x.SchemaVersion).HasColumnName("schema_version");
        b.Property(x => x.OccurredAt).HasColumnName("occurred_at");
        b.Property(x => x.CorrelationId).HasColumnName("correlation_id");
        b.Property(x => x.CausationId).HasColumnName("causation_id");
        b.Property(x => x.PayloadJson).HasColumnName("payload").HasColumnType("jsonb");
        b.Property(x => x.PayloadHash).HasColumnName("payload_hash").HasMaxLength(64);
        b.Property(x => x.DeliveryRoute).HasColumnName("delivery_route").HasMaxLength(100);
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20);
        b.Property(x => x.Attempts).HasColumnName("attempts");
        b.Property(x => x.NextAttemptAt).HasColumnName("next_attempt_at");
        b.Property(x => x.LeaseUntil).HasColumnName("lease_until");
        b.Property(x => x.LeaseOwner).HasColumnName("lease_owner").HasMaxLength(200);
        b.Property(x => x.TransferredAt).HasColumnName("transferred_at");
        b.HasIndex(x => new { x.ContactId, x.Sequence }).IsUnique();
        b.HasIndex(x => new { x.Status, x.NextAttemptAt });
    }
}

public sealed class ReceiptConfiguration : IEntityTypeConfiguration<TransportHandoffReceiptRow>
{
    public void Configure(EntityTypeBuilder<TransportHandoffReceiptRow> b)
    {
        b.ToTable("transport_handoff_receipts");
        b.HasKey(x => x.EventId);
        b.Property(x => x.EventId).HasColumnName("event_id");
        b.Property(x => x.HandedOffAt).HasColumnName("handed_off_at");
        b.Property(x => x.PayloadHash).HasColumnName("payload_hash").HasMaxLength(64);
    }
}

public sealed class ConsumerReceiptConfiguration : IEntityTypeConfiguration<ConsumerReceiptRow>
{
    public void Configure(EntityTypeBuilder<ConsumerReceiptRow> b)
    {
        b.ToTable("consumer_receipts");
        b.HasKey(x => new { x.ConsumerName, x.EventId });
        b.Property(x => x.ConsumerName).HasColumnName("consumer_name").HasMaxLength(100);
        b.Property(x => x.EventId).HasColumnName("event_id");
        b.Property(x => x.ContactId).HasColumnName("contact_id");
        b.Property(x => x.AppliedAt).HasColumnName("applied_at");
        b.Property(x => x.Result).HasColumnName("result").HasMaxLength(200);
    }
}

public sealed class PurgeRequestConfiguration : IEntityTypeConfiguration<PurgeRequestRow>
{
    public void Configure(EntityTypeBuilder<PurgeRequestRow> b)
    {
        b.ToTable("purge_requests");
        b.HasKey(x => x.ContactId);
        b.Property(x => x.ContactId).HasColumnName("contact_id");
        b.Property(x => x.RequestedAt).HasColumnName("requested_at");
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20);
    }
}

public sealed class OperationalOccurrenceConfiguration : IEntityTypeConfiguration<OperationalOccurrence>
{
    public void Configure(EntityTypeBuilder<OperationalOccurrence> b)
    {
        b.ToTable("operational_occurrences");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.ContactId).HasColumnName("contact_id");
        b.Property(x => x.Sequence).HasColumnName("sequence");
        b.Property(x => x.Stage).HasColumnName("stage").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(30);
        b.Property(x => x.OccurredAt).HasColumnName("occurred_at");
        b.Property(x => x.OperationId).HasColumnName("operation_id");
        b.Property(x => x.AttemptId).HasColumnName("attempt_id");
        b.Property(x => x.DurationSeconds).HasColumnName("duration_seconds");
        b.Property(x => x.SafeReasonCode).HasColumnName("safe_reason_code").HasMaxLength(50);
        b.Property(x => x.TraceId).HasColumnName("trace_id").HasMaxLength(32);
        b.Property(x => x.SpanId).HasColumnName("span_id").HasMaxLength(16);
        b.HasIndex(x => new { x.ContactId, x.Sequence }).IsUnique();
        b.HasIndex(x => new { x.ContactId, x.OccurredAt });
        b.HasIndex(x => x.OperationId);
    }
}

public sealed class ProcessingAttemptConfiguration : IEntityTypeConfiguration<ProcessingAttempt>
{
    public void Configure(EntityTypeBuilder<ProcessingAttempt> b)
    {
        b.ToTable("processing_attempts");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.OperationId).HasColumnName("operation_id");
        b.Property(x => x.AttemptNumber).HasColumnName("attempt_number");
        b.Property(x => x.FencingToken).HasColumnName("fencing_token");
        b.Property(x => x.StartedAt).HasColumnName("started_at");
        b.Property(x => x.EndedAt).HasColumnName("ended_at");
        b.Property(x => x.Outcome).HasColumnName("outcome").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.ErrorCode).HasColumnName("error_code").HasMaxLength(100);
        b.Property(x => x.DurationSeconds).HasColumnName("duration_seconds");
        b.Property(x => x.TraceId).HasColumnName("trace_id").HasMaxLength(32);
        b.Property(x => x.SpanId).HasColumnName("span_id").HasMaxLength(16);
        b.HasIndex(x => new { x.OperationId, x.AttemptNumber }).IsUnique();
        b.HasIndex(x => x.OperationId);
    }
}