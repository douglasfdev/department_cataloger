using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LozefMessageCatalogService.Adapter.Workers.Workers;

/// <summary>
/// Coordinated retention. Transferred handoffs are purged after the configured window; pending
/// handoffs are never expired by a blind TTL. Mongo purge respects delivery status.
/// </summary>
public sealed class RetentionWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<RetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var handoffs = scope.ServiceProvider.GetRequiredService<IEventHandoffStore>();
                var mongoOutbox = scope.ServiceProvider.GetRequiredService<IMongoEventOutbox>();

                var transferredBefore = DateTime.UtcNow.AddHours(-24);
                var purgedHandoffs = await handoffs.PurgeTransferredBeforeAsync(transferredBefore, stoppingToken);

                var mongoBefore = DateTime.UtcNow.AddDays(-90);
                var purgedEvents = await mongoOutbox.PurgeBeforeAsync(mongoBefore, stoppingToken);

                if (purgedHandoffs > 0 || purgedEvents > 0)
                    logger.LogInformation("Retention purged {Handoffs} handoffs and {Events} Mongo events.",
                        purgedHandoffs, purgedEvents);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Retention iteration failed.");
            }

            try { await Task.Delay(TimeSpan.FromMinutes(30), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}