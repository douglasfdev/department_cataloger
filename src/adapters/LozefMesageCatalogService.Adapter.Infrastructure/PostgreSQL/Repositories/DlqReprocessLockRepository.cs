using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL.Repositories;

public sealed class DlqReprocessLockRepository : IDlqReprocessLockPort
{
    private readonly DlqReprocessDbContext _dbContext;
    private const int LockKey = 123456789; // Hash of "dlq_reprocess_worker"

    public DlqReprocessLockRepository(DlqReprocessDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<bool> TryAcquireLockAsync(CancellationToken ct)
    {
        // Use a raw SQL query to try acquiring the advisory lock within the current transaction
        // pg_try_advisory_xact_lock returns true if lock acquired, false if already held
        // The lock is automatically released when the transaction commits or rolls back
        var sql = "SELECT pg_try_advisory_xact_lock(@lockKey)";
        var parameter = new NpgsqlParameter("lockKey", LockKey);
        
        var result = await _dbContext.Database
            .ExecuteSqlRawAsync(sql, parameter, ct);

        // ExecuteSqlRawAsync returns number of rows affected, but for SELECT we need to use FromSqlRaw
        // Let's use a different approach with a proper query
        using var connection = _dbContext.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync(ct);

        using var command = connection.CreateCommand();
        command.CommandText = sql;
        var param = command.CreateParameter();
        param.ParameterName = "lockKey";
        param.Value = LockKey;
        command.Parameters.Add(param);

        var scalarResult = await command.ExecuteScalarAsync(ct);
        return scalarResult is bool b && b;
    }

    public Task ReleaseLockAsync(CancellationToken ct)
    {
        // Advisory transaction lock is automatically released when transaction ends
        // This method exists for interface completeness
        return Task.CompletedTask;
    }
}