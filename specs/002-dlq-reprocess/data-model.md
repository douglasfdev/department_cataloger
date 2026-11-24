# Data Model: Sistema Inteligente de Reprocessamento de DLQ

**Feature**: 002-dlq-reprocess  
**Date**: 2026-11-24  
**Status**: Phase 1 Design Complete

---

## Entities

### 1. DlqReprocessConfig (Singleton Configuration)

**Tabela**: `dlq_reprocess_config`  
**Propósito**: Configuração única e dinâmica do worker de reprocessamento

| Campo | Tipo | Constraints | Default | Descrição |
|-------|------|-------------|---------|-----------|
| `id` | `INTEGER` | `PRIMARY KEY`, `CHECK (id = 1)` | `1` | Singleton enforcado por constraint |
| `enabled` | `BOOLEAN` | `NOT NULL` | `FALSE` | Habilita/desabilita worker (segurança: default false) |
| `batch_size` | `INTEGER` | `NOT NULL`, `CHECK (batch_size BETWEEN 1 AND 1000)` | `50` | Mensagens por iteração |
| `polling_interval_seconds` | `INTEGER` | `NOT NULL`, `CHECK (polling_interval_seconds BETWEEN 10 AND 3600)` | `30` | Intervalo entre batches |
| `original_queues` | `JSONB` | `NULL` | `NULL` | Filtro de filas originais; `null` = todas |
| `min_age_minutes` | `INTEGER` | `NOT NULL`, `CHECK (min_age_minutes BETWEEN 0 AND 10080)` | `0` | Idade mínima na DLQ (0 = sem filtro) |
| `updated_at` | `TIMESTAMPTZ` | `NOT NULL` | `NOW()` | Timestamp da última alteração |
| `updated_by` | `TEXT` | `NULL` | `NULL` | Identificador de quem alterou (user/processo) |

**Validações de Domínio**:
- `batch_size`: 1-1000 (proteção contra OOM e overload)
- `polling_interval_seconds`: 10-3600 (evita busy-loop e latência excessiva)
- `min_age_minutes`: 0-10080 (0 a 7 dias)
- `original_queues`: array de strings válidas (validar contra topologia conhecida no startup)

**Exemplo JSONB `original_queues`**:
```json
["catalog.classify", "catalog.dispatch"]
-- ou null para todas
```

---

### 2. DlqReprocessLease (Concurrency Control - Advisory Lock)

**Não é tabela física** — usa **PostgreSQL Advisory Lock** (`pg_try_advisory_xact_lock`).

**Lock Key**: `123456789` (hash fixo derivado de "dlq_reprocess_worker")

**Comportamento**:
- Adquirido no início da transação do batch
- Liberado automaticamente no commit/rollback da transação
- `pg_try_advisory_xact_lock` retorna `true` se adquiriu, `false` se outra transação detém
- Não requer tabela, cleanup, TTL, nem job de expiração

**Alternativa de Auditoria (Opcional)**: Tabela `dlq_reprocess_active_lease` para visibilidade:
```sql
CREATE TABLE dlq_reprocess_active_lease (
    worker_id UUID PRIMARY KEY,
    acquired_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    batch_id UUID NOT NULL,
    expires_at TIMESTAMPTZ NOT NULL -- acquired_at + max_batch_duration_estimate
);
-- Inserir no início, deletar no fim (best effort)
```

---

### 3. DlqReprocessAuditLog (Auditoria de Batches)

**Tabela**: `dlq_reprocess_audit_log`  
**Propósito**: Rastreabilidade completa de cada execução de batch

| Campo | Tipo | Constraints | Default | Descrição |
|-------|------|-------------|---------|-----------|
| `batch_id` | `UUID` | `PRIMARY KEY` | `gen_random_uuid()` | Identificador único do batch |
| `started_at` | `TIMESTAMPTZ` | `NOT NULL` | `NOW()` | Início do processamento |
| `completed_at` | `TIMESTAMPTZ` | `NULL` | `NULL` | Fim (null = em andamento ou falhou) |
| `total_messages` | `INTEGER` | `NOT NULL` | `0` | Total de mensagens lidas da DLQ |
| `moved_per_queue` | `JSONB` | `NOT NULL` | `'{}'` | Contagem por fila original: `{"catalog.classify": 10, "catalog.dispatch": 5}` |
| `errors` | `JSONB` | `NOT NULL` | `'[]'` | Array de erros: `[{"message_id": "...", "queue": "...", "error": "..."}]` |
| `worker_id` | `UUID` | `NOT NULL` | — | Identificador da instância do worker |
| `status` | `TEXT` | `NOT NULL`, `CHECK (status IN ('success','partial_failure','failed'))` | — | Resultado final do batch |

**Índices**:
```sql
CREATE INDEX idx_dlq_audit_started_at ON dlq_reprocess_audit_log (started_at DESC);
CREATE INDEX idx_dlq_audit_worker_id ON dlq_reprocess_audit_log (worker_id);
CREATE INDEX idx_dlq_audit_status ON dlq_reprocess_audit_log (status);
```

**Retenção**: 90 dias (alinhado com política de contatos) — job de limpeza separado.

---

## Value Objects / DTOs

### DlqMessage (Mensagem lida da DLQ)

```csharp
public sealed record DlqMessage(
    ulong DeliveryTag,           // Para ack/nack
    ReadOnlyMemory<byte> Body,   // Payload original
    IReadOnlyBasicProperties Properties, // Headers, message_id, correlation_id, content_type, etc.
    IReadOnlyDictionary<string, object> DeathHeaders // Parseado de x-death
);
```

**DeathHeaders parseados** (do header `x-death`):
```csharp
public sealed record DeathInfo(
    string Queue,        // Fila original (ex: "catalog.classify")
    string Reason,       // "rejected", "expired", "maxlen"
    DateTime Time,       // Quando foi para DLQ
    int Count            // Quantas vezes morreu
);
```

### DlqReprocessConfig (Domain Entity)

```csharp
public sealed class DlqReprocessConfig
{
    public const int SingletonId = 1;
    
    public int Id { get; private set; } = SingletonId;
    public bool Enabled { get; private set; }
    public int BatchSize { get; private set; } = 50;
    public int PollingIntervalSeconds { get; private set; } = 30;
    public IReadOnlyList<string>? OriginalQueues { get; private set; }
    public int MinAgeMinutes { get; private set; } = 0;
    public DateTime UpdatedAt { get; private set; }
    public string? UpdatedBy { get; private set; }
    
    // Factory com validação
    public static DlqReprocessConfig CreateDefault() => new();
    
    public void Update(bool? enabled, int? batchSize, int? pollingInterval, 
                       IReadOnlyList<string>? originalQueues, int? minAgeMinutes, string updatedBy)
    {
        if (enabled.HasValue) Enabled = enabled.Value;
        if (batchSize.HasValue) BatchSize = ValidateBatchSize(batchSize.Value);
        if (pollingInterval.HasValue) PollingIntervalSeconds = ValidatePollingInterval(pollingInterval.Value);
        if (originalQueues != null) OriginalQueues = originalQueues.Count == 0 ? null : originalQueues;
        if (minAgeMinutes.HasValue) MinAgeMinutes = ValidateMinAge(minAgeMinutes.Value);
        UpdatedAt = DateTime.UtcNow;
        UpdatedBy = updatedBy;
    }
    
    private static int ValidateBatchSize(int v) => v < 1 ? 1 : v > 1000 ? 1000 : v;
    private static int ValidatePollingInterval(int v) => v < 10 ? 10 : v > 3600 ? 3600 : v;
    private static int ValidateMinAge(int v) => v < 0 ? 0 : v > 10080 ? 10080 : v;
    
    public bool ShouldProcessQueue(string queueName) 
        => OriginalQueues == null || OriginalQueues.Contains(queueName, StringComparer.OrdinalIgnoreCase);
    
    public bool IsMessageOldEnough(DateTime deathTime) 
        => MinAgeMinutes == 0 || (DateTime.UtcNow - deathTime).TotalMinutes >= MinAgeMinutes;
}
```

### DlqReprocessAuditLog (Domain Entity)

```csharp
public sealed class DlqReprocessAuditLog
{
    public Guid BatchId { get; private set; }
    public DateTime StartedAt { get; private set; }
    public DateTime? CompletedAt { get; private set; }
    public int TotalMessages { get; private set; }
    public Dictionary<string, int> MovedPerQueue { get; private set; } = new();
    public List<DlqReprocessError> Errors { get; private set; } = new();
    public Guid WorkerId { get; private set; }
    public DlqBatchStatus Status { get; private set; }
    
    public static DlqReprocessAuditLog Start(Guid workerId) => new() {
        BatchId = Guid.NewGuid(),
        StartedAt = DateTime.UtcNow,
        WorkerId = workerId,
        Status = DlqBatchStatus.InProgress
    };
    
    public void RecordMessageMoved(string originalQueue) 
        => MovedPerQueue[originalQueue] = MovedPerQueue.GetValueOrDefault(originalQueue) + 1;
    
    public void RecordError(string messageId, string queue, string error)
        => Errors.Add(new DlqReprocessError(messageId, queue, error));
    
    public void Complete(bool hasErrors) {
        CompletedAt = DateTime.UtcNow;
        TotalMessages = MovedPerQueue.Values.Sum() + Errors.Count;
        Status = hasErrors ? DlqBatchStatus.PartialFailure : DlqBatchStatus.Success;
    }
    
    public void Fail(Exception ex) {
        CompletedAt = DateTime.UtcNow;
        Status = DlqBatchStatus.Failed;
        Errors.Add(new DlqReprocessError("", "", ex.ToString()));
    }
}

public enum DlqBatchStatus { InProgress, Success, PartialFailure, Failed }

public sealed record DlqReprocessError(string MessageId, string Queue, string Error);
```

---

## RabbitMQ Message Flow (Preservação de Headers)

### Headers Obrigatórios a Preservar ao Republicar

| Header | Origem | Ação |
|--------|--------|------|
| `message_id` | `BasicProperties.MessageId` | **Preservar** (idempotência consumer) |
| `correlation_id` | `BasicProperties.CorrelationId` | **Preservar** (tracing) |
| `content_type` | `BasicProperties.ContentType` | **Preservar** (geralmente `application/json`) |
| `content_encoding` | `BasicProperties.ContentEncoding` | Preservar se presente |
| `headers` | `BasicProperties.Headers` | **Preservar todos** (inclui `x-death` incrementado) |
| `delivery_mode` | `BasicProperties.DeliveryMode` | Preservar (2 = persistent) |
| `priority` | `BasicProperties.Priority` | Preservar se presente |
| `expiration` | `BasicProperties.Expiration` | **Não preservar** (resetar) |
| `timestamp` | `BasicProperties.Timestamp` | **Não preservar** (novo timestamp) |

### Incremento de `x-death`

Ao republicar, o header `x-death` deve ser **incrementado** (novo entry no array):

```json
// Original na DLQ:
[
  {"queue": "catalog.classify", "reason": "rejected", "time": 1234567890, "count": 1}
]

// Ao republicar (novo x-death adicionado):
[
  {"queue": "catalog.classify", "reason": "rejected", "time": 1234567890, "count": 1},
  {"queue": "catalog.dlq", "reason": "reprocessed", "time": 1234567999, "count": 1}
]
```

Isso permite rastrear quantas vezes a mensagem foi reprocessada.

---

## EF Core Migration

```csharp
// Migration: CreateDlqReprocessTables
protected override void Up(MigrationBuilder migrationBuilder)
{
    // Config (singleton)
    migrationBuilder.CreateTable(
        name: "dlq_reprocess_config",
        columns: table => new
        {
            id = table.Column<int>(nullable: false)
                .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
            enabled = table.Column<bool>(nullable: false, defaultValue: false),
            batch_size = table.Column<int>(nullable: false, defaultValue: 50),
            polling_interval_seconds = table.Column<int>(nullable: false, defaultValue: 30),
            original_queues = table.Column<string>(type: "jsonb", nullable: true),
            min_age_minutes = table.Column<int>(nullable: false, defaultValue: 0),
            updated_at = table.Column<DateTime>(nullable: false, defaultValueSql: "NOW()"),
            updated_by = table.Column<string>(nullable: true)
        },
        constraints: table =>
        {
            table.PrimaryKey("pk_dlq_reprocess_config", x => x.id);
            table.CheckConstraint("ck_dlq_reprocess_config_singleton", "id = 1");
            table.CheckConstraint("ck_dlq_reprocess_config_batch_size", "batch_size BETWEEN 1 AND 1000");
            table.CheckConstraint("ck_dlq_reprocess_config_polling", "polling_interval_seconds BETWEEN 10 AND 3600");
            table.CheckConstraint("ck_dlq_reprocess_config_min_age", "min_age_minutes BETWEEN 0 AND 10080");
        });
    
    // Inserir row default
    migrationBuilder.Sql(@"
        INSERT INTO dlq_reprocess_config (id, enabled, batch_size, polling_interval_seconds, min_age_minutes)
        VALUES (1, false, 50, 30, 0)
        ON CONFLICT (id) DO NOTHING;
    ");
    
    // Audit Log
    migrationBuilder.CreateTable(
        name: "dlq_reprocess_audit_log",
        columns: table => new
        {
            batch_id = table.Column<Guid>(nullable: false, defaultValueSql: "gen_random_uuid()"),
            started_at = table.Column<DateTime>(nullable: false, defaultValueSql: "NOW()"),
            completed_at = table.Column<DateTime>(nullable: true),
            total_messages = table.Column<int>(nullable: false, defaultValue: 0),
            moved_per_queue = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "{}"),
            errors = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "[]"),
            worker_id = table.Column<Guid>(nullable: false),
            status = table.Column<string>(nullable: false)
        },
        constraints: table =>
        {
            table.PrimaryKey("pk_dlq_reprocess_audit_log", x => x.batch_id);
            table.CheckConstraint("ck_dlq_audit_status", "status IN ('success','partial_failure','failed')");
        });
    
    migrationBuilder.CreateIndex("ix_dlq_audit_started_at", "dlq_reprocess_audit_log", "started_at", descending: true);
    migrationBuilder.CreateIndex("ix_dlq_audit_worker_id", "dlq_reprocess_audit_log", "worker_id");
    migrationBuilder.CreateIndex("ix_dlq_audit_status", "dlq_reprocess_audit_log", "status");
}
```

---

## Relationships Summary

```
DlqReprocessConfig (1) ──────► (Singleton, sem FK)
     │
     ├── Configura: BatchSize, PollingInterval, Filters
     └── Lida por: DlqReprocessWorker (a cada iteração)

DlqReprocessWorker (N instâncias) ──► Advisory Lock (1 ativo)
     │
     ├── Cria: DlqReprocessAuditLog (1 por batch)
     ├── Lê: DlqMessage[] da DLQ (RabbitMQ)
     ├── Republica: Mensagens nas filas originais (via Wolverine/RabbitMQ.Client)
     └── Atualiza: Métricas Prometheus + Logs estruturados
```

---

## Validation Rules (Domain Level)

1. **Config Validation** (no `Update` method):
   - `batch_size` ∈ [1, 1000]
   - `polling_interval_seconds` ∈ [10, 3600]
   - `min_age_minutes` ∈ [0, 10080]
   - `original_queues`: se vazio → null (todas); se não null → validar contra topologia conhecida no startup

2. **Message Validation** (antes de republicar):
   - `message_id` presente (obrigatório para idempotência)
   - `x-death` header presente e parseável (pelo menos 1 entry)
   - `x-death[0].queue` corresponde a fila conhecida na topologia
   - Mensagem não excede tamanho máximo da fila destino (verificar `x-max-length` se configurado)

3. **Batch Validation**:
   - Lock adquirido com sucesso (senão pular iteração)
   - Pelo menos 1 mensagem elegível no batch
   - Transação PG commitada com sucesso (audit_log persistido)