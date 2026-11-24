using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using System.Transactions;
using Testcontainers.PostgreSql;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.Postgresql;
using Xunit;

namespace LozefMessageCatalogService.IntegrationTests.Messaging;

// Dedicated container/database: never uses application connection strings or migrations.
public sealed class WolverineOutboxAtomicityTests
{
    [Fact]
    public async Task Receipt_and_durable_message_commit_or_rollback_together()
    {
        await using var postgres = new PostgreSqlBuilder()
            .WithImage("postgres:17.6-alpine").Build();
        await postgres.StartAsync();
        var connectionString = postgres.GetConnectionString();
        using var host = await Host.CreateDefaultBuilder()
            .UseWolverine(options =>
            {
                // Use public schema for both Wolverine and EF Core outbox to ensure atomicity
                options.PersistMessagesWithPostgresql(connectionString, "public");
                options.UseEntityFrameworkCoreTransactions();
                // Route to a PostgreSQL-backed queue (not local) - FlushAsync will write to outbox without local delivery
                options.PublishMessage<AtomicityProbe>().ToPostgresqlQueue("probe");
                options.Durability.Mode = DurabilityMode.Solo;
            })
            .ConfigureServices(services => services.AddDbContext<AtomicityDbContext>(
                options => options.UseNpgsql(connectionString)))
            .StartAsync();
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AtomicityDbContext>();
        await db.Database.EnsureCreatedAsync();
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS probe_receipts (\"Id\" UUID PRIMARY KEY);");
        var outbox = scope.ServiceProvider.GetRequiredService<IDbContextOutbox<AtomicityDbContext>>();
        var eventId = Guid.NewGuid();
        
        // Test 1: Rollback - both receipt and outbox message should be rolled back together
        // Use TransactionScope for true atomicity across EF Core and Wolverine PostgreSQL transport
        using (var txScope = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled))
        {
            db.Receipts.Add(new AtomicityReceipt { Id = eventId });
            await outbox.PublishAsync(new AtomicityProbe(eventId));
            await outbox.SaveChangesAndFlushMessagesAsync();
            // Don't call txScope.Complete() - this will rollback
        }
        
        db.ChangeTracker.Clear();
        Assert.False(await db.Receipts.AnyAsync());
        
        // Also verify outbox message was rolled back
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var count = new NpgsqlCommand("select count(*) from public.wolverine_outgoing_envelopes", connection);
        Assert.Equal(0L, (long)(await count.ExecuteScalarAsync())!);
        
        // Test 2: Commit - both receipt and outbox message should be committed together
        var eventId2 = Guid.NewGuid();
        using (var txScope2 = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled))
        {
            db.Receipts.Add(new AtomicityReceipt { Id = eventId2 });
            await outbox.PublishAsync(new AtomicityProbe(eventId2));
            await outbox.SaveChangesAndFlushMessagesAsync();
            txScope2.Complete();
        }
        
        db.ChangeTracker.Clear();
        Assert.True(await db.Receipts.AnyAsync(r => r.Id == eventId2));
        await using var connection2 = new NpgsqlConnection(connectionString);
        await connection2.OpenAsync();
        await using var count2 = new NpgsqlCommand("select count(*) from public.wolverine_outgoing_envelopes", connection2);
        Assert.Equal(1L, (long)(await count2.ExecuteScalarAsync())!);
        await host.StopAsync();
    }
}

public sealed record AtomicityProbe(Guid EventId);
public sealed class AtomicityReceipt { public Guid Id { get; set; } }
public sealed class AtomicityDbContext(DbContextOptions<AtomicityDbContext> options) : DbContext(options)
{
    public DbSet<AtomicityReceipt> Receipts => Set<AtomicityReceipt>();
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AtomicityReceipt>().ToTable("probe_receipts").HasKey(x => x.Id);
        modelBuilder.MapWolverineEnvelopeStorage();
    }
}
