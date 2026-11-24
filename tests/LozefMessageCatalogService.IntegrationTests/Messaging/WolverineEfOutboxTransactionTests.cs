using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Testcontainers.PostgreSql;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.Postgresql;
using Xunit;

namespace LozefMessageCatalogService.IntegrationTests.Messaging;

// No application startup, settings, migrations or user databases are involved.
public sealed class WolverineEfOutboxTransactionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Explicit_EF_transaction_controls_receipt_and_enlisted_spool(bool commit)
    {
        await using var postgres = new PostgreSqlBuilder().WithImage("postgres:17.6-alpine").Build();
        await postgres.StartAsync();
        var cs = postgres.GetConnectionString();
        using var host = await new HostBuilder()
            .UseWolverine(o =>
            {
                o.PersistMessagesWithPostgresql(cs, "public");
                o.UseEntityFrameworkCoreTransactions();
                o.PublishMessage<EfAtomicityProbe>().ToPostgresqlQueue("atomicity-proof").UseDurableOutbox();
                o.Durability.Mode = DurabilityMode.Solo;
            })
            .ConfigureServices(s => s.AddDbContext<AtomicityDbContext>(o => o.UseNpgsql(cs)))
            .StartAsync();
        try
        {
            await using var scope = host.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AtomicityDbContext>();
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE probe_receipts (\"Id\" UUID PRIMARY KEY)");
            var outbox = scope.ServiceProvider.GetRequiredService<IDbContextOutbox>();
            var eventId = Guid.NewGuid();
            await using (var tx = await db.Database.BeginTransactionAsync())
            {
                outbox.Enroll(db);
                db.Receipts.Add(new AtomicityReceipt { Id = eventId });
                await outbox.PublishAsync(new EfAtomicityProbe(eventId));
                // Persist only: never flush delivery before the caller-owned transaction commits.
                await db.SaveChangesAsync();
                Assert.Equal(1, await db.Receipts.CountAsync());
                await using var ownCount = db.Database.GetDbConnection().CreateCommand();
                ownCount.Transaction = tx.GetDbTransaction();
                ownCount.CommandText = "select count(*) from wolverine_outgoing_envelopes";
                Assert.Equal(1L, (long)(await ownCount.ExecuteScalarAsync())!);
                Assert.Equal((0L, 0L), await Counts(cs)); // separate physical connection cannot see either row
                if (commit) await tx.CommitAsync();
                else await tx.RollbackAsync();
            }
            Assert.Equal(commit ? (1L, 1L) : (0L, 0L), await Counts(cs));
        }
        finally { await host.StopAsync(); }
    }

    private static async Task<(long, long)> Counts(string cs)
    {
        await using var connection = new NpgsqlConnection(cs);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("select (select count(*) from probe_receipts), (select count(*) from wolverine_outgoing_envelopes)", connection);
        await using var reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();
        return (reader.GetInt64(0), reader.GetInt64(1));
    }
}

public sealed record EfAtomicityProbe(Guid EventId);
