using LozefMessageCatalogService.Core.Domain.Classification;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.Core.Domain.Departments;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

public sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<CatalogRevision> CatalogRevisions => Set<CatalogRevision>();
    public DbSet<CatalogProblem> CatalogProblems => Set<CatalogProblem>();
    public DbSet<Dispatch> Dispatches => Set<Dispatch>();
    public DbSet<DepartmentWorkItem> DepartmentWorkItems => Set<DepartmentWorkItem>();
    public DbSet<ProcessingOperation> ProcessingOperations => Set<ProcessingOperation>();
    public DbSet<Review> Reviews => Set<Review>();
    public DbSet<RecoveryRequest> RecoveryRequests => Set<RecoveryRequest>();
    public DbSet<EventHandoffRow> EventHandoffs => Set<EventHandoffRow>();
    public DbSet<TransportHandoffReceiptRow> TransportHandoffReceipts => Set<TransportHandoffReceiptRow>();
    public DbSet<ConsumerReceiptRow> ConsumerReceipts => Set<ConsumerReceiptRow>();
    public DbSet<PurgeRequestRow> PurgeRequests => Set<PurgeRequestRow>();
    public DbSet<CatalogDraftContentRow> CatalogDraftContents => Set<CatalogDraftContentRow>();
    public DbSet<CatalogRevisionSnapshotRow> CatalogRevisionSnapshots => Set<CatalogRevisionSnapshotRow>();
    public DbSet<CatalogPublicationRow> CatalogPublications => Set<CatalogPublicationRow>();
    public DbSet<CatalogAuditRow> CatalogAudits => Set<CatalogAuditRow>();
    public DbSet<OperationalOccurrence> OperationalOccurrences => Set<OperationalOccurrence>();
    public DbSet<ProcessingAttempt> ProcessingAttempts => Set<ProcessingAttempt>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CatalogDbContext).Assembly);
    }
}