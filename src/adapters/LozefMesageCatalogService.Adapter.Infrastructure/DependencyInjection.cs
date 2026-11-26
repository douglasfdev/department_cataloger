using LozefMesageCatalogService.Adapter.Infrastructure.AI;
using LozefMesageCatalogService.Adapter.Infrastructure.Configuration;
using LozefMesageCatalogService.Adapter.Infrastructure.Messaging;
using LozefMesageCatalogService.Adapter.Infrastructure.MongoDB;
using LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;
using LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL.Repositories;
using LozefMesageCatalogService.Adapter.Infrastructure.Security;
using LozefMessageCatalogService.Core.Application.Policies;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.Queries;
using LozefMessageCatalogService.Core.Application.UseCases;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.Postgresql;
using Wolverine.RabbitMQ;

namespace LozefMesageCatalogService.Adapter.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers all infrastructure services: PostgreSQL, MongoDB, repositories, AI, messaging, security, policies, and use cases.
    /// Does NOT register background workers — those are in the separate Workers adapter.
    /// </summary>
    /// <param name="services">Service collection.</param>
    /// <param name="configuration">Application configuration.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddCatalogInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<AiOptions>(configuration.GetSection("AI"));
        services.Configure<MessagingOptions>(configuration.GetSection("Messaging"));
        services.Configure<MessagingTopologyOptions>(configuration.GetSection("Messaging:Topology"));
        services.AddSingleton<MessagingTopologyResolver>(sp =>
            new MessagingTopologyResolver(sp.GetRequiredService<IOptions<MessagingTopologyOptions>>().Value));
        services.Configure<CatalogOptions>(configuration.GetSection("Catalog"));
        services.Configure<RetentionOptions>(configuration.GetSection("Retention"));
        services.Configure<SecurityOptions>(configuration.GetSection("Security"));
        services.Configure<LozefMessageCatalogService.Core.Application.Policies.CatalogNormalizationOptions>(configuration.GetSection("Catalog:Normalization"));

        // PostgreSQL
        var connectionString = configuration.GetConnectionString("PostgreSQL")
            ?? "Host=localhost;Port=5432;Database=catalog;Username=catalog;Password=catalog";
        services.AddDbContext<CatalogDbContext>(o => o.UseNpgsql(connectionString));
        services.AddScoped<IUnitOfWork, CatalogUnitOfWork>();

        // MongoDB
        var mongoConnection = configuration.GetConnectionString("MongoDB") ?? "mongodb://localhost:27017";
        var mongoDatabase = configuration["Mongo:Database"] ?? "catalog";
        services.AddSingleton<IMongoClient>(_ => new MongoClient(mongoConnection));
        services.AddSingleton(sp => sp.GetRequiredService<IMongoClient>().GetDatabase(mongoDatabase));
        services.AddScoped<IMongoEventOutbox, MongoEventOutbox>();
        services.AddScoped<IEventHistory, MongoEventHistory>();
        services.AddScoped<IEventDocumentStore, MongoEventDocumentStore>();

        // Repositories
        services.AddScoped<IContactRepository, ContactRepository>();
        services.AddScoped<IDepartmentRepository>(sp =>
            new DepartmentRepository(
                sp.GetRequiredService<CatalogDbContext>(),
                sp.GetRequiredService<ICatalogSnapshotPort>(),
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<DepartmentRepository>>()));
        services.AddScoped<IDispatchRepository, DispatchRepository>();
        services.AddScoped<IDepartmentInbox, DepartmentInbox>();
        services.AddScoped<IProcessingOperationRepository, ProcessingOperationRepository>();
        services.AddScoped<IReviewRepository, ReviewRepository>();
        services.AddScoped<IRecoveryRepository, RecoveryRepository>();
        services.AddScoped<IContactQueryRepository, ContactQueryRepository>();
        services.AddScoped<IContactDetailsRepository, ContactDetailsRepository>();
        services.AddScoped<IContactReviewQuery, ContactReviewQuery>();
        services.AddScoped<IEventHandoffStore, EventHandoffStore>();
        services.AddScoped<ITransportOutbox, TransportReceiptStore>();
        services.AddScoped<IConsumerReceiptRepository, ConsumerReceiptRepository>();
        services.AddScoped<IOperationalOccurrenceStore, OperationalOccurrenceRepository>();
        services.AddScoped<IProcessingAttemptStore, ProcessingAttemptRepository>();
        services.AddScoped<IContactObservationQuery, ContactObservationQueryRepository>();
        services.AddScoped<IOperationalIndicatorsQuery, OperationalIndicatorsQueryRepository>();
        services.AddScoped<IAiMetricsQuery, AiMetricsQueryRepository>();

        // DLQ Reprocess Infrastructure
        services.AddDbContext<DlqReprocessDbContext>(o => o.UseNpgsql(connectionString));
        services.AddScoped<IDlqReprocessConfigPort, DlqReprocessConfigRepository>();
        services.AddScoped<IDlqReprocessAuditPort, DlqReprocessAuditRepository>();
        services.AddScoped<IDlqReprocessLockPort, DlqReprocessLockRepository>();
        services.AddSingleton<IRabbitMqConnectionFactory, RabbitMqConnectionFactory>();
        services.AddScoped<IDlqMessageReaderPort, DlqMessageReader>();
        services.AddScoped<IDlqMessageRepublisherPort, DlqMessageRepublisher>();
        services.AddSingleton<IDlqReprocessMetrics, DlqReprocessMetrics>();
        services.AddScoped<ReprocessDlqBatchUseCase>();

        // Core services
        services.AddSingleton<IClock, SystemClock>();

        // Security
        var cursorSecret = configuration["Security:CursorSigningSecret"] ?? "dev-cursor-secret-change-me";
        services.AddSingleton(new CursorCodec(cursorSecret));
        services.AddScoped<IIdentityProvider, HttpContextIdentityProvider>();

        // AI
        services.AddScoped<FixtureMessageClassifier>();
        services.AddHttpClient<OpenAiCompatibleMessageClassifier>();
        services.AddScoped<ResilientMessageClassifier>();
        services.AddScoped<IMessageClassifier>(sp =>
        {
            var mode = configuration["AI:Mode"] ?? "Fixture";
            if (string.Equals(mode, "Fixture", StringComparison.OrdinalIgnoreCase))
                return sp.GetRequiredService<FixtureMessageClassifier>();

            return new ResilientMessageClassifier(
                sp.GetRequiredService<OpenAiCompatibleMessageClassifier>(),
                sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiOptions>>(),
                sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<CatalogOptions>>(),
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ResilientMessageClassifier>>());
        });

        // Register OpenAiCompatibleMessageClassifier with its new dependencies
        services.AddScoped<OpenAiCompatibleMessageClassifier>(sp =>
            new OpenAiCompatibleMessageClassifier(
                sp.GetRequiredService<HttpClient>(),
                sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiOptions>>(),
                sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<CatalogOptions>>(),
                sp.GetRequiredService<ICatalogSnapshotPort>(),
                sp.GetRequiredService<ITextNormalizer>(),
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<OpenAiCompatibleMessageClassifier>>()));

        // Policies and use cases
        services.AddSingleton<IClassificationPolicy>(sp =>
        {
            var opts = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<CatalogOptions>>().Value;
            return new AutomaticClassificationPolicy(opts.MinConfidence);
        });
        services.AddSingleton<HumanReviewPolicy>();
        services.AddSingleton(OperationalPolicy.Default);
        services.AddScoped<ReceiveContact>();
        services.AddScoped<ClassifyContact>();
        services.AddScoped<ReviewContact>();
        services.AddScoped<ReprocessContact>();
        services.AddScoped<GetCatalog>();
        services.AddScoped<GetContactHistory>();

        // Catalog services
        services.AddSingleton<NormalizationPolicy>(sp =>
        {
            var options = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<LozefMessageCatalogService.Core.Application.Policies.CatalogNormalizationOptions>>().Value;
            options.Validate();
            return options.ToPolicy();
        });
        services.AddSingleton<ITextNormalizer, CatalogTextNormalizer>();
        services.AddScoped<CatalogCandidateRepository>();
        services.AddScoped<ICatalogSnapshotPort, CatalogCandidateRepository>();
        services.AddScoped<ICatalogAdministrationPort>(sp =>
            new CatalogAdministrationRepository(
                sp.GetRequiredService<CatalogDbContext>(),
                sp.GetRequiredService<CatalogCandidateRepository>()));

        // Messaging — Wolverine + RabbitMQ transport
        services.AddWolverine(opts =>
        {
            var messaging = configuration.GetSection("Messaging").Get<MessagingOptions>() ?? new MessagingOptions();
            
            // PostgreSQL-backed durable outbox (Wolverine spool)
            var pgConnString = configuration.GetConnectionString("PostgreSQL")
                ?? "Host=localhost;Port=5432;Database=catalog;Username=catalog;Password=catalog";
            opts.PersistMessagesWithPostgresql(pgConnString, "public");
            
            // EF Core transactional outbox: enlist DbContext in Wolverine message context
            opts.UseEntityFrameworkCoreTransactions();
            
            // RabbitMQ transport
            var rmq = messaging.RabbitMQ;
            var rmqUri = new Uri($"amqp://{rmq.Username}:{rmq.Password}@{rmq.Host}:{rmq.Port}/{rmq.VirtualHost}");
            opts.UseRabbitMq(rmqUri);
            
            // Apply topology-driven configuration (exchanges, queues, bindings, listeners, dynamic routing)
            var topology = configuration.GetSection("Messaging:Topology").Get<MessagingTopologyOptions>()
                ?? new MessagingTopologyOptions();
            RabbitMqTransportConfiguration.Configure(opts, Options.Create(topology));
        });

        // Ensure Wolverine is built before registering scoped services that depend on IMessageBus
        // (AddWolverine above registers IMessageBus and Wolverine runtime)

        // Wolverine services
        services.AddScoped<IEventReferencePublisher, WolverineEventReferencePublisher>();
        services.AddScoped<IEventDocumentReferenceHandler, EventDocumentReferenceHandler>();
        services.AddScoped<CatalogEventHandlers>();

        // Legacy InProcessEventBus for tests only (not in production)
        if (string.Equals(configuration["AI:Mode"], "Fixture", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(configuration["Workers:Enabled"], "false", StringComparison.OrdinalIgnoreCase))
        {
            services.AddScoped<IIntegrationEventBus, InProcessEventBus>();
        }

        // Fail-closed option validation
        services.AddSingleton<IValidateOptions<MessagingTopologyOptions>, MessagingTopologyValidator>();
        services.AddSingleton<IValidateOptions<CatalogOptions>, CatalogOptionsValidator>();

        return services;
    }
}