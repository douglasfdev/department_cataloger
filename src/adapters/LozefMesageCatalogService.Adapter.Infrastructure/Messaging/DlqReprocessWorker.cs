using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.UseCases;
using LozefMessageCatalogService.Core.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Messaging;

public sealed class DlqReprocessWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IDlqReprocessMetrics _metrics;
    private readonly ILogger<DlqReprocessWorker> _logger;
    private PeriodicTimer? _timer;
    private int _lastPollingInterval = 30;
    private DlqReprocessConfig? _lastConfig;

    public DlqReprocessWorker(
        IServiceScopeFactory scopeFactory,
        IDlqReprocessMetrics metrics,
        ILogger<DlqReprocessWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _metrics = metrics;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("DlqReprocessWorker starting");
        
        // Initial config load
        using (var scope = _scopeFactory.CreateScope())
        {
            var configPort = scope.ServiceProvider.GetRequiredService<IDlqReprocessConfigPort>();
            var config = await configPort.GetConfigAsync(stoppingToken);
            _lastConfig = config;
            _lastPollingInterval = config.PollingIntervalSeconds;
            _timer = new PeriodicTimer(TimeSpan.FromSeconds(_lastPollingInterval));

            _logger.LogInformation("DlqReprocessWorker initialized: enabled={Enabled}, batchSize={BatchSize}, pollingInterval={PollingInterval}s, minAgeMinutes={MinAgeMinutes}, originalQueues={OriginalQueues}",
                config.Enabled, config.BatchSize, config.PollingIntervalSeconds, config.MinAgeMinutes, 
                config.OriginalQueues?.Count > 0 ? string.Join(",", config.OriginalQueues) : "<all>");
        }

        try
        {
            while (await _timer.WaitForNextTickAsync(stoppingToken) && !stoppingToken.IsCancellationRequested)
            {
                await ProcessIterationAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("DlqReprocessWorker stopped");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DlqReprocessWorker encountered an error");
            throw;
        }
    }

    private async Task ProcessIterationAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var configPort = scope.ServiceProvider.GetRequiredService<IDlqReprocessConfigPort>();
        var useCase = scope.ServiceProvider.GetRequiredService<ReprocessDlqBatchUseCase>();
        
        var config = await configPort.GetConfigAsync(ct);
        
        // Check if config changed
        var configChanged = _lastConfig == null || ConfigChanged(_lastConfig, config);
        if (configChanged)
        {
            _logger.LogInformation("DLQ reprocess config reloaded: changed={Changed}, old={{batchSize={OldBatchSize}, pollingInterval={OldPolling}, minAge={OldMinAge}, queues={OldQueues}}}, new={{batchSize={NewBatchSize}, pollingInterval={NewPolling}, minAge={NewMinAge}, queues={NewQueues}}}",
                true,
                _lastConfig?.BatchSize, _lastConfig?.PollingIntervalSeconds, _lastConfig?.MinAgeMinutes, 
                _lastConfig?.OriginalQueues?.Count > 0 ? string.Join(",", _lastConfig.OriginalQueues) : "<all>",
                config.BatchSize, config.PollingIntervalSeconds, config.MinAgeMinutes,
                config.OriginalQueues?.Count > 0 ? string.Join(",", config.OriginalQueues) : "<all>");
            
            _metrics.RecordConfigReload(true);
            _lastConfig = config;
        }
        else
        {
            _metrics.RecordConfigReload(false);
        }

        // Update timer if polling interval changed
        if (config.PollingIntervalSeconds != _lastPollingInterval)
        {
            _lastPollingInterval = config.PollingIntervalSeconds;
            _timer = new PeriodicTimer(TimeSpan.FromSeconds(_lastPollingInterval));
            _logger.LogDebug("Updated polling interval to {Interval}s", _lastPollingInterval);
        }

        if (!config.Enabled)
        {
            _logger.LogDebug("DLQ reprocess worker is disabled, skipping iteration");
            return;
        }

        await useCase.ExecuteAsync(ct);
    }

    private static bool ConfigChanged(DlqReprocessConfig oldConfig, DlqReprocessConfig newConfig)
    {
        return oldConfig.Enabled != newConfig.Enabled
            || oldConfig.BatchSize != newConfig.BatchSize
            || oldConfig.PollingIntervalSeconds != newConfig.PollingIntervalSeconds
            || oldConfig.MinAgeMinutes != newConfig.MinAgeMinutes
            || !OriginalQueuesEqual(oldConfig.OriginalQueues, newConfig.OriginalQueues);
    }

    private static bool OriginalQueuesEqual(IReadOnlyList<string>? a, IReadOnlyList<string>? b)
    {
        if (a == null && b == null) return true;
        if (a == null || b == null) return false;
        if (a.Count != b.Count) return false;
        return a.SequenceEqual(b, StringComparer.OrdinalIgnoreCase);
    }
}