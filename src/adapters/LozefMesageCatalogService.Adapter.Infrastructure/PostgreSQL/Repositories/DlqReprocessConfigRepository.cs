using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL.Repositories;

public sealed class DlqReprocessConfigRepository : IDlqReprocessConfigPort
{
    private readonly DlqReprocessDbContext _dbContext;

    public DlqReprocessConfigRepository(DlqReprocessDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<DlqReprocessConfig> GetConfigAsync(CancellationToken ct)
    {
        var config = await _dbContext.DlqReprocessConfigs
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == DlqReprocessConfig.SingletonId, ct);

        return config ?? DlqReprocessConfig.CreateDefault();
    }

    public async Task UpdateConfigAsync(Action<DlqReprocessConfig> update, CancellationToken ct)
    {
        var config = await _dbContext.DlqReprocessConfigs
            .FirstOrDefaultAsync(c => c.Id == DlqReprocessConfig.SingletonId, ct);

        if (config is null)
        {
            config = DlqReprocessConfig.CreateDefault();
            _dbContext.DlqReprocessConfigs.Add(config);
        }

        // Capture old values for logging
        var oldEnabled = config.Enabled;
        var oldBatchSize = config.BatchSize;
        var oldPollingInterval = config.PollingIntervalSeconds;
        var oldOriginalQueues = config.OriginalQueues;
        var oldMinAge = config.MinAgeMinutes;

        update(config);

        await _dbContext.SaveChangesAsync(ct);
    }
}