# Research Findings: Sistema Inteligente de Reprocessamento de DLQ

**Feature**: 002-dlq-reprocess  
**Date**: 2026-11-24  
**Status**: Complete - All NEEDS CLARIFICATION resolved

---

## 1. RabbitMQ DLQ Batch Consumption Pattern

### Decision
Usar **`RabbitMQ.Client` direto** com `BasicGet` em loop dentro de uma transação/escopo controlado, em vez de consumer assíncrono com `EventingBasicConsumer`.

### Rationale
- Wolverine abstrai consumers mas não expõe API para consumir da DLQ em batch controlado com lock distribuído
- `BasicGet` permite controle preciso: pegar N mensagens, processar, ack/nack individual
- Quorum queues suportam `BasicGet` normalmente
- Evita complexidade de gerenciar consumer tags, cancelamento, prefetch em BackgroundService

### Alternatives Considered
| Approach | Pros | Cons | Rejected Because |
|----------|------|------|------------------|
| `EventingBasicConsumer` + `BasicConsume` | Assíncrono, nativo | Difícil controlar batch size exato, ack manual em lote, concorrência com lock | Controle de batch e atomicidade são requisitos P1 |
| Wolverine `IMessageBus.InvokeAsync` | Integrado ao Wolverine | Não permite consumir da DLQ diretamente; DLQ não tem handler registrado | DLQ é fila técnica, não de negócio |
| `Channel.BasicGet` em loop | Síncrono, controle total, simples | Bloqueia thread durante get | Aceitável: BackgroundService roda em thread pool, batch pequeno (≤1000), polling interval ≥10s |

### Implementation Pattern
```csharp
using var channel = _connection.CreateModel();
channel.BasicQos(0, batchSize, false); // prefetch = batchSize

var messages = new List<BasicGetResult>();
for (int i = 0; i < batchSize; i++) {
    var result = channel.BasicGet("catalog.dlq", autoAck: false);
    if (result == null) break;
    messages.Add(result);
}
// Processar batch...
// Ack/Nack individual após republicar
```

---

## 2. Atomicidade: Publicar na Fila Original + Remover da DLQ

### Decision
**Publisher Confirms + Manual Ack da DLQ** com tratamento de falhas:
1. Publicar na fila original com `WaitForConfirms()` (publisher confirms)
2. Se confirmado: `BasicAck` na DLQ (remove)
3. Se falha publish: `BasicNack(requeue: true)` na DLQ (mantém para retry)
4. Se ack falha após publish sucesso: Log warning, aceita duplicata potencial (idempotência no consumer original via `message_id` + inbox Wolverine)

### Rationale
- RabbitMQ transactions (`txSelect`) **não funcionam** com quorum queues (deprecated)
- Publisher confirms é o padrão recomendado para quorum queues
- Duplicata ocasional é aceitável: consumers originais usam Wolverine durable inbox + `message_id` deduplication
- Simplicidade operacional: sem saga, sem outbox customizado para reprocessamento

### Alternatives Considered
| Approach | Pros | Cons | Rejected Because |
|----------|------|------|------------------|
| RabbitMQ TX (txSelect/txCommit) | Atômico nativo | Não suportado em quorum queues (RabbitMQ 3.8+) | Incompatível com infra existente |
| Wolverine Outbox + DLQ consumer | Integrado, durável | Requer registrar handler na DLQ, complexificar topologia | Over-engineering para feature operacional |
| Saga/Compensação (publish → ack → compensate) | Consistência eventual | Complexidade alta, estado extra | YAGNI: duplicata rara e tratada no consumer |

### Failure Scenarios Handling
| Scenario | Behavior |
|----------|----------|
| Publish falha (RMQ down) | Nack com requeue=true → mensagem volta para DLQ, retry no próximo batch |
| Publish sucesso, Ack falha (rede cai) | Log warning + métrica `dlq_reprocess_ack_failed`; mensagem pode ser reprocessada (dup) → consumer original deduplica via inbox |
| Publish parcial no batch (algumas OK, outras falham) | Processar individualmente: cada mensagem tem seu próprio publish+ack; falhas ficam na DLQ |

---

## 3. Distributed Lock: PostgreSQL Advisory Lock vs Lease Table

### Decision
**PostgreSQL Advisory Lock (`pg_try_advisory_xact_lock`)** para simplicidade e atomicidade + **Tabela `dlq_reprocess_lease` opcional** apenas para auditoria/visibilidade (não para lock).

### Rationale
- Advisory lock: atômico com transação, auto-libera no commit/rollback, sem cleanup, performance excelente
- Lease tabela: exige TTL, cleanup job, race condition no insert, mais complexo
- Auditoria de quem está processando pode ser logada via `application_name` ou coluna na audit_log

### Implementation
```csharp
// No início do batch, dentro da transação PG:
var lockAcquired = await _dbContext.Database
    .ExecuteSqlRawAsync("SELECT pg_try_advisory_xact_lock(123456789)") > 0;
// 123456789 = hash fixo "dlq_reprocess_worker"

if (!lockAcquired) {
    // Outra instância está processando; pular esta iteração
    return;
}
// ... processar batch ...
await _dbContext.SaveChangesAsync(); // Commit libera lock automaticamente
```

### Alternatives Considered
| Approach | Pros | Cons | Rejected Because |
|----------|------|------|------------------|
| Tabela lease com `FOR UPDATE SKIP LOCKED` | Visível, queryável | Mais código, TTL, cleanup, race no insert | Advisory lock é mais simples e robusto |
| Redis Redlock | Distribuído real | Dependência extra (Redis não existe no stack) | Overhead desnecessário |
| Wolverine leader election | Integrado | Não exposto para workers customizados | Não disponível na API pública |

---

## 4. Prometheus Metrics Integration com WolverineFx + OpenTelemetry

### Decision
Usar **`System.Diagnostics.Metrics` (Meter/ObservableCounter/Histogram)** nativo do .NET 8+ + **OpenTelemetry Prometheus Exporter** já configurado no projeto. Não adicionar `prometheus-net` separado.

### Rationale
- .NET 10 tem `System.Diagnostics.Metrics` built-in (since .NET 8)
- Wolverine 6.65+ usa `System.Diagnostics.Metrics` internamente
- OpenTelemetry collector já configurado no `Program.cs`/`WebApiConfiguration.cs`
- Métricas customizadas integram-se ao mesmo pipeline

### Metrics to Expose
| Name | Type | Labels | Description |
|------|------|--------|-------------|
| `dlq_reprocess_batch_total` | Counter | `status` (success/partial/failed) | Total de batches executados |
| `dlq_reprocess_messages_moved_total` | Counter | `original_queue`, `status` (moved/failed/skipped) | Mensagens movidas por fila original |
| `dlq_reprocess_duration_seconds` | Histogram | — | Duração do batch em segundos |
| `dlq_reprocess_batch_size` | Gauge | — | Tamanho do batch processado |
| `dlq_reprocess_lock_contention_total` | Counter | — | Tentativas de lock falhadas (outra instância processando) |
| `dlq_reprocess_config_reload_total` | Counter | `changed` (true/false) | Recargas de configuração |

### Integration Code
```csharp
// Em DlqReprocessMetrics.cs
private static readonly Meter _meter = new("LozefMessageCatalogService.DlqReprocess");

public static readonly Counter<long> BatchTotal = _meter.CreateCounter<long>("dlq_reprocess_batch_total");
public static readonly Counter<long> MessagesMoved = _meter.CreateCounter<long>("dlq_reprocess_messages_moved_total");
public static readonly Histogram<double> Duration = _meter.CreateHistogram<double>("dlq_reprocess_duration_seconds");
// ...

// No Program.cs / WebApiConfiguration.cs - já existe AddOpenTelemetry()
services.AddOpenTelemetry()
    .WithMetrics(builder => builder
        .AddMeter("LozefMessageCatalogService.DlqReprocess")
        .AddPrometheusExporter());
```

---

## 5. Dynamic Configuration Polling para BackgroundService

### Decision
**`PeriodicTimer` (NET 6+)** com leitura de configuração a cada iteração do loop principal. Configuração lida via `IDlqReprocessConfigPort` (EF Core) no início de cada batch.

### Rationale
- `PeriodicTimer` é assíncrono, cancelável via `CancellationToken`, não bloqueia thread pool
- Leitura a cada iteração = config dinâmica sem restart (latência ≤ polling_interval)
- Simples: sem file watchers, sem IOptionsMonitor, sem complexidade de change tokens

### Configuration Table Schema
```sql
CREATE TABLE dlq_reprocess_config (
    id INTEGER PRIMARY KEY DEFAULT 1 CHECK (id = 1), -- singleton
    enabled BOOLEAN NOT NULL DEFAULT FALSE,
    batch_size INTEGER NOT NULL DEFAULT 50 CHECK (batch_size BETWEEN 1 AND 1000),
    polling_interval_seconds INTEGER NOT NULL DEFAULT 30 CHECK (polling_interval_seconds BETWEEN 10 AND 3600),
    original_queues JSONB, -- null = todas; ex: '["catalog.classify", "catalog.dispatch"]'
    min_age_minutes INTEGER NOT NULL DEFAULT 0 CHECK (min_age_minutes BETWEEN 0 AND 10080),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_by TEXT
);

-- Índice para auditoria
CREATE TABLE dlq_reprocess_audit_log (
    batch_id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    started_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    completed_at TIMESTAMPTZ,
    total_messages INTEGER NOT NULL DEFAULT 0,
    moved_per_queue JSONB NOT NULL DEFAULT '{}',
    errors JSONB NOT NULL DEFAULT '[]',
    worker_id UUID NOT NULL,
    status TEXT NOT NULL CHECK (status IN ('success','partial_failure','failed'))
);
```

### Polling Loop Pattern
```csharp
protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
    var timer = new PeriodicTimer(TimeSpan.FromSeconds(30)); // default, atualizado dinamicamente
    
    while (await timer.WaitForNextTickAsync(stoppingToken) && !stoppingToken.IsCancellationRequested) {
        var config = await _configPort.GetConfigAsync(stoppingToken);
        if (!config.Enabled) continue;
        
        // Atualizar intervalo se mudou
        if (timer.Period != TimeSpan.FromSeconds(config.PollingIntervalSeconds)) {
            timer = new PeriodicTimer(TimeSpan.FromSeconds(config.PollingIntervalSeconds));
        }
        
        await ProcessBatchAsync(config, stoppingToken);
    }
}
```

---

## 6. Integração com Arquitetura Existente (Feature 001)

### Pontos de Integração
1. **Topologia RabbitMQ**: Filas `catalog.classify`, `catalog.dispatch`, `catalog.failures`, `catalog.dlq`, `catalog.unroutable` já existem e são declaradas pelo `RabbitMqTransportConfiguration.Configure()`
2. **Wolverine**: Já configurado com `UseDurableInbox()` nas filas → consumers deduplicam por `message_id`
3. **PostgreSQL**: `CatalogDbContext` existe; nova `DlqReprocessDbContext` ou estender existente (preferível estender para transação única)
4. **DI**: `DependencyInjection.cs` no Infrastructure já registra Wolverine, repositórios, workers
5. **BackgroundServices**: `App:RunWorkers: true` já habilita workers no processo da API

### DependencyInjection Registrations Necessárias
```csharp
// Em DependencyInjection.cs (Infrastructure)
services.AddScoped<IDlqReprocessConfigPort, DlqReprocessConfigRepository>();
services.AddScoped<IDlqReprocessAuditPort, DlqReprocessAuditRepository>();
services.AddSingleton<DlqReprocessMetrics>(); // Prometheus metrics
services.AddHostedService<DlqReprocessWorker>(); // BackgroundService
// RabbitMQ ConnectionFactory já registrado pelo Wolverine; injetar IConnection
```

---

## Summary: All NEEDS CLARIFICATION Resolved

| # | Unknown | Decision |
|---|---------|----------|
| 1 | DLQ consumption pattern | `BasicGet` loop com `RabbitMQ.Client` direto |
| 2 | Atomic publish + ack | Publisher Confirms + manual ack; aceita dup rara |
| 3 | Distributed lock | PostgreSQL advisory lock (`pg_try_advisory_xact_lock`) |
| 4 | Prometheus metrics | `System.Diagnostics.Metrics` + OpenTelemetry exporter |
| 5 | Dynamic config polling | `PeriodicTimer` + leitura EF Core a cada iteração |
| 6 | Integration with feature 001 | Reusar filas, Wolverine, DI, DbContext existentes |

---

## Next Steps (Phase 1)

1. **data-model.md**: Definir entidades, validações, migração EF Core
2. **contracts/configuration.md**: Schema SQL completo, defaults, exemplos
3. **contracts/metrics.md**: Lista métricas, labels, queries Grafana
4. **quickstart.md**: Como habilitar, monitorar, testar local, troubleshooting