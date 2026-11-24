using LozefMessageCatalogService.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

public sealed class DlqReprocessDbContext(DbContextOptions<DlqReprocessDbContext> options) : DbContext(options)
{
    public DbSet<DlqReprocessConfig> DlqReprocessConfigs => Set<DlqReprocessConfig>();
    public DbSet<DlqReprocessAuditLog> DlqReprocessAuditLogs => Set<DlqReprocessAuditLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // DlqReprocessConfig - singleton table
        modelBuilder.Entity<DlqReprocessConfig>(entity =>
        {
            entity.ToTable("dlq_reprocess_config");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever(); // Singleton, manual ID = 1
            entity.Property(e => e.Enabled).IsRequired().HasDefaultValue(false);
            entity.Property(e => e.BatchSize).IsRequired().HasDefaultValue(50);
            entity.Property(e => e.PollingIntervalSeconds).IsRequired().HasDefaultValue(30);
            entity.Property(e => e.OriginalQueues).HasColumnType("jsonb");
            entity.Property(e => e.MinAgeMinutes).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.UpdatedAt).IsRequired().HasDefaultValueSql("NOW()");
            entity.Property(e => e.UpdatedBy).IsRequired(false);
            
            // Check constraints
            entity.HasCheckConstraint("ck_dlq_reprocess_config_singleton", "id = 1");
            entity.HasCheckConstraint("ck_dlq_reprocess_config_batch_size", "batch_size BETWEEN 1 AND 1000");
            entity.HasCheckConstraint("ck_dlq_reprocess_config_polling", "polling_interval_seconds BETWEEN 10 AND 3600");
            entity.HasCheckConstraint("ck_dlq_reprocess_config_min_age", "min_age_minutes BETWEEN 0 AND 10080");
        });

        // DlqReprocessAuditLog
        modelBuilder.Entity<DlqReprocessAuditLog>(entity =>
        {
            entity.ToTable("dlq_reprocess_audit_log");
            entity.HasKey(e => e.BatchId);
            entity.Property(e => e.BatchId).HasDefaultValueSql("gen_random_uuid()");
            entity.Property(e => e.StartedAt).IsRequired().HasDefaultValueSql("NOW()");
            entity.Property(e => e.CompletedAt).IsRequired(false);
            entity.Property(e => e.TotalMessages).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.MovedPerQueue).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.Errors).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.WorkerId).IsRequired();
            entity.Property(e => e.Status).IsRequired().HasMaxLength(20);
            
            entity.HasCheckConstraint("ck_dlq_audit_status", "\"Status\" IN (0,1,2)");
            
            // Indexes
            entity.HasIndex(e => e.StartedAt).HasDatabaseName("ix_dlq_audit_started_at").IsDescending();
            entity.HasIndex(e => e.WorkerId).HasDatabaseName("ix_dlq_audit_worker_id");
            entity.HasIndex(e => e.Status).HasDatabaseName("ix_dlq_audit_status");
        });
    }
}