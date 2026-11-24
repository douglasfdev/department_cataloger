# Metrics Contract: DLQ Reprocess Worker

**Feature**: 002-dlq-reprocess  
**Version**: 1.0  
**Date**: 2026-11-24

---

## Prometheus Metrics Exported

All metrics use the namespace `lozef_catalog_` (prefix configurado no OpenTelemetry) or no prefix if using raw `System.Diagnostics.Metrics`.

### 1. `dlq_reprocess_batch_total`
**Type**: Counter  
**Labels**: `status` (`success`, `partial_failure`, `failed`)  
**Description**: Total number of batch executions completed.

```promql
# Total batches executados
increase(lozef_catalog_dlq_reprocess_batch_total[5m])

# Taxa de sucesso
sum(rate(lozef_catalog_dlq_reprocess_batch_total{status="success"}[5m])) 
/ sum(rate(lozef_catalog_dlq_reprocess_batch_total[5m]))
```

---

### 2. `dlq_reprocess_messages_moved_total`
**Type**: Counter  
**Labels**: 
- `original_queue` (`catalog.classify`, `catalog.dispatch`, `catalog.failures`, `catalog.unroutable`, `unknown`)
- `status` (`moved`, `failed`, `skipped_filter`, `skipped_age`, `skipped_no_death`, `skipped_unroutable`)  
**Description**: Messages processed per original queue and outcome.

```promql
# Mensagens movidas com sucesso por fila (últimos 5m)
increase(lozef_catalog_dlq_reprocess_messages_moved_total{status="moved"}[5m])

# Mensagens que falharam ao republicar
increase(lozef_catalog_dlq_reprocess_messages_moved_total{status="failed"}[5m])

# Mensagens ignoradas por filtro de fila
increase(lozef_catalog_dlq_reprocess_messages_moved_total{status="skipped_filter"}[5m])

# Mensagens ignoradas por idade mínima
increase(lozef_catalog_dlq_reprocess_messages_moved_total{status="skipped_age"}[5m])
```

---

### 3. `dlq_reprocess_duration_seconds`
**Type**: Histogram  
**Buckets**: `[0.1, 0.5, 1, 2, 5, 10, 30, 60]` (segundos)  
**Description**: Batch execution duration in seconds.

```promql
# p50, p95, p99 latência do batch
histogram_quantile(0.50, rate(lozef_catalog_dlq_reprocess_duration_seconds_bucket[5m]))
histogram_quantile(0.95, rate(lozef_catalog_dlq_reprocess_duration_seconds_bucket[5m]))
histogram_quantile(0.99, rate(lozef_catalog_dlq_reprocess_duration_seconds_bucket[5m]))

# Duração média
rate(lozef_catalog_dlq_reprocess_duration_seconds_sum[5m]) / rate(lozef_catalog_dlq_reprocess_duration_seconds_count[5m])
```

---

### 4. `dlq_reprocess_batch_size`
**Type**: Gauge  
**Description**: Number of messages processed in the last batch (including skipped).

```promql
# Tamanho do último batch
lozef_catalog_dlq_reprocess_batch_size
```

---

### 5. `dlq_reprocess_lock_contention_total`
**Type**: Counter  
**Description**: Number of times the worker tried to acquire the advisory lock but another instance was already processing.

```promql
# Contenção de lock (indica múltiplas instâncias rodando)
increase(lozef_catalog_dlq_reprocess_lock_contention_total[5m])

# Se > 0 consistentemente, verificar se há mais instâncias que o esperado
```

---

### 6. `dlq_reprocess_config_reload_total`
**Type**: Counter  
**Labels**: `changed` (`true`, `false`)  
**Description**: Configuration reload attempts and whether values actually changed.

```promql
# Quantas vezes config foi recarregada
increase(lozef_catalog_dlq_reprocess_config_reload_total[5m])

# Quantas vezes config realmente mudou
increase(lozef_catalog_dlq_reprocess_config_reload_total{changed="true"}[5m])
```

---

### 7. `dlq_reprocess_dlq_depth` (Opcional - Gauge)
**Type**: Gauge  
**Description**: Current message count in `catalog.dlq` (via RabbitMQ management API ou `queue_declare` passive).

```promql
# Profundidade atual da DLQ
lozef_catalog_dlq_reprocess_dlq_depth

# Alerta: DLQ crescendo
lozef_catalog_dlq_reprocess_dlq_depth > 1000
```

> **Implementação**: Requer query periódica ao RabbitMQ Management API (`/api/queues/%2f/catalog.dlq`) ou `channel.MessageCount("catalog.dlq")`. Não incluso no MVP; adicionar se necessário.

---

## Grafana Dashboard Queries

### Painel Principal: Visão Geral do Reprocessamento

```promql
# Row 1: Batch Rate & Success Rate
sum(rate(lozef_catalog_dlq_reprocess_batch_total[1m])) by (status)

# Row 2: Messages Moved per Queue
sum(rate(lozef_catalog_dlq_reprocess_messages_moved_total{status="moved"}[1m])) by (original_queue)

# Row 3: Batch Duration (p50, p95, p99)
histogram_quantile(0.50, sum(rate(lozef_catalog_dlq_reprocess_duration_seconds_bucket[1m])) by (le))
histogram_quantile(0.95, sum(rate(lozef_catalog_dlq_reprocess_duration_seconds_bucket[1m])) by (le))
histogram_quantile(0.99, sum(rate(lozef_catalog_dlq_reprocess_duration_seconds_bucket[1m])) by (le))

# Row 4: Lock Contention & Config Reloads
increase(lozef_catalog_dlq_reprocess_lock_contention_total[1m])
increase(lozef_catalog_dlq_reprocess_config_reload_total{changed="true"}[1m])

# Row 5: Batch Size Trend
lozef_catalog_dlq_reprocess_batch_size
```

### Alertas Recomendados

| Alert | Expression | Severity | Description |
|-------|------------|----------|-------------|
| `DlqReprocessHighFailureRate` | `sum(rate(dlq_reprocess_messages_moved_total{status="failed"}[5m])) / sum(rate(dlq_reprocess_messages_moved_total[5m])) > 0.1` | warning | >10% das mensagens falhando ao republicar |
| `DlqReprocessLockContention` | `increase(dlq_reprocess_lock_contention_total[5m]) > 5` | warning | Muitas contenções de lock (muitas instâncias ou batch muito lento) |
| `DlqReprocessBatchDurationHigh` | `histogram_quantile(0.95, rate(dlq_reprocess_duration_seconds_bucket[5m])) > 60` | warning | Batch p95 > 60s (pode indicar RMQ lento ou batch grande) |
| `DlqReprocessWorkerDown` | `absent(increase(dlq_reprocess_batch_total[10m])) == 1` | critical | Worker não executou nenhum batch nos últimos 10min (pode estar disabled ou crashado) |
| `DlqDepthGrowing` | `dlq_reprocess_dlq_depth > 1000` | warning | DLQ acumulando mensagens (se metric `dlq_depth` implementada) |

---

## Structured Logging (JSON)

Além de métricas, o worker emite logs JSON estruturados (via `ILogger<T>` com `LogInformation`/`LogWarning`/`LogError` com `LogProperties`).

### Log: Batch Started
```json
{
  "timestamp": "2026-11-24T10:30:00.123Z",
  "level": "Information",
  "event": "DlqReprocessBatchStarted",
  "batch_id": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
  "worker_id": "w1x2y3z4-5678-90ab-cdef-1234567890ab",
  "config": {
    "batch_size": 50,
    "polling_interval_seconds": 30,
    "original_queues": ["catalog.classify", "catalog.dispatch"],
    "min_age_minutes": 0
  }
}
```

### Log: Batch Completed
```json
{
  "timestamp": "2026-11-24T10:30:02.456Z",
  "level": "Information",
  "event": "DlqReprocessBatchCompleted",
  "batch_id": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
  "worker_id": "w1x2y3z4-5678-90ab-cdef-1234567890ab",
  "duration_ms": 2333,
  "total_read": 45,
  "moved_per_queue": {
    "catalog.classify": 30,
    "catalog.dispatch": 10
  },
  "skipped": {
    "filter": 3,
    "age": 2
  },
  "errors": 0,
  "status": "success"
}
```

### Log: Batch Partial Failure
```json
{
  "timestamp": "2026-11-24T10:35:00.789Z",
  "level": "Warning",
  "event": "DlqReprocessBatchCompleted",
  "batch_id": "b2c3d4e5-f6a7-8901-bcde-f23456789012",
  "worker_id": "w1x2y3z4-5678-90ab-cdef-1234567890ab",
  "duration_ms": 5123,
  "total_read": 50,
  "moved_per_queue": {
    "catalog.classify": 45
  },
  "skipped": {},
  "errors": [
    {
      "message_id": "msg-123",
      "queue": "catalog.classify",
      "error": "Publisher confirm timeout after 30s"
    },
    {
      "message_id": "msg-456",
      "queue": "catalog.dispatch", 
      "error": "Channel closed: connection reset"
    }
  ],
  "status": "partial_failure"
}
```

### Log: Lock Contention (Outra instância processando)
```json
{
  "timestamp": "2026-11-24T10:30:30.000Z",
  "level": "Debug",
  "event": "DlqReprocessLockContention",
  "worker_id": "w1x2y3z4-5678-90ab-cdef-1234567890ab",
  "message": "Another instance is processing; skipping this iteration"
}
```

### Log: Config Reloaded
```json
{
  "timestamp": "2026-11-24T10:31:00.000Z",
  "level": "Information",
  "event": "DlqReprocessConfigReloaded",
  "worker_id": "w1x2y3z4-5678-90ab-cdef-1234567890ab",
  "changed": true,
  "old_config": {"batch_size": 50, "enabled": true},
  "new_config": {"batch_size": 100, "enabled": true}
}
```

---

## Integration with Existing Metrics

O projeto já usa OpenTelemetry + Prometheus. Adicionar no `Program.cs` / `WebApiConfiguration.cs`:

```csharp
// Em AddOpenTelemetry() existente:
services.AddOpenTelemetry()
    .WithMetrics(builder => builder
        .AddMeter("LozefMessageCatalogService.DlqReprocess")  // Novo meter
        .AddPrometheusExporter()
        // ... meters existentes
    );
```

O meter `LozefMessageCatalogService.DlqReprocess` é criado em `DlqReprocessMetrics.cs` (Infrastructure.Messaging).