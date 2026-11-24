using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL.Repositories;

public sealed class DlqReprocessAuditRepository : IDlqReprocessAuditPort
{
    private readonly DlqReprocessDbContext _dbContext;

    public DlqReprocessAuditRepository(DlqReprocessDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<DlqReprocessAuditLog> StartAuditAsync(Guid workerId, CancellationToken ct)
    {
        var audit = DlqReprocessAuditLog.Start(workerId);
        _dbContext.DlqReprocessAuditLogs.Add(audit);
        await _dbContext.SaveChangesAsync(ct);
        return audit;
    }

    public async Task CompleteAuditAsync(DlqReprocessAuditLog audit, CancellationToken ct)
    {
        _dbContext.DlqReprocessAuditLogs.Update(audit);
        await _dbContext.SaveChangesAsync(ct);
    }
}