using LozefMessageCatalogService.Adapter.Workers.Workers;
using LozefMesageCatalogService.Adapter.Infrastructure.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LozefMessageCatalogService.Adapter.Workers;

public static class DependencyInjection
{
    /// <summary>
    /// Registers all background workers (hosted services) for the message catalog system.
    /// </summary>
    /// <param name="services">Service collection.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddCatalogWorkers(this IServiceCollection services)
    {
        services.AddHostedService<EventHandoffRelay>();
        services.AddHostedService<MongoOutboxDispatcher>();
        services.AddHostedService<ProcessingScheduler>();
        services.AddHostedService<RetentionWorker>();
        services.AddHostedService<DlqReprocessWorker>();
        return services;
    }
}