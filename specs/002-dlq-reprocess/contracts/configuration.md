# Configuration Contract: DLQ Reprocess Worker

**Feature**: 002-dlq-reprocess  
**Version**: 1.0  
**Date**: 2026-11-24

---

## Database Schema (PostgreSQL)

### Table: `dlq_reprocess_config` (Singleton)

```sql
CREATE TABLE dlq_reprocess_config (
    id INTEGER PRIMARY KEY DEFAULT 1 CHECK (id = 1),
    enabled BOOLEAN NOT NULL DEFAULT FALSE,
    batch_size INTEGER NOT NULL DEFAULT 50 CHECK (batch_size BETWEEN 1 AND 1000),
    polling_interval_seconds INTEGER NOT NULL DEFAULT 30 CHECK (polling_interval_seconds BETWEEN 10 AND 3600),
    original_queues JSONB, -- null = todas as filas conhecidas
    min_age_minutes INTEGER NOT NULL DEFAULT 0 CHECK (min_age_minutes BETWEEN 0 AND 10080),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_by TEXT
);

-- Row default (executar uma vez)
INSERT INTO dlq_reprocess_config (id, enabled, batch_size, polling_interval_seconds, min_age_minutes)
VALUES (1, false, 50, 30, 0)
ON CONFLICT (id) DO NOTHING;
```

### Table: `dlq_reprocess_audit_log`

```sql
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

CREATE INDEX idx_dlq_audit_started_at ON dlq_reprocess_audit_log (started_at DESC);
CREATE INDEX idx_dlq_audit_worker_id ON dlq_reprocess_audit_log (worker_id);
CREATE INDEX idx_dlq_audit_status ON dlq_reprocess_audit_log (status);
```

---

## Configuration Parameters

| Parameter | Type | Range | Default | Description |
|-----------|------|-------|---------|-------------|
| `enabled` | `boolean` | `true` \| `false` | `false` | **Master switch**. Worker só roda se `true`. Default `false` por segurança (opt-in). |
| `batch_size` | `integer` | `1` - `1000` | `50` | Quantas mensagens processar por iteração. Valores altos = throughput maior, mas maior latência por batch e mais memória. |
| `polling_interval_seconds` | `integer` | `10` - `3600` | `30` | Intervalo entre fim de um batch e início do próximo. Afeta latência de config dinâmica e rapidez de esvaziar DLQ. |
| `original_queues` | `string[]` (JSONB) | Nomes de filas válidas | `null` (todas) | Filtro: só reprocessa mensagens cuja fila original (`x-death[0].queue`) está nesta lista. `null` ou array vazio = sem filtro. |
| `min_age_minutes` | `integer` | `0` - `10080` (7 dias) | `0` | Idade mínima da mensagem na DLQ para ser elegível. `0` = sem filtro. Evita reprocessar falhas recentes que podem ser transitórias. |

---

## Validação de `original_queues`

Valores aceitos (devem corresponder a filas declaradas no `RabbitMqTransportConfiguration`):

```json
-- Exemplos válidos:
["catalog.classify"]
["catalog.classify", "catalog.dispatch"]
["catalog.classify", "catalog.dispatch", "catalog.failures"]
null  -- todas (default)
[]    -- vazio = tratado como null (todas)
```

Filas conhecidas no sistema (feature 001):
- `catalog.classify` — classificação de contatos
- `catalog.dispatch` — encaminhamento para departamentos  
- `catalog.failures` — tratamento de falhas
- `catalog.unroutable` — mensagens não roteadas (geralmente não vão para DLQ)

---

## Dynamic Configuration (Sem Restart)

O worker lê a configuração **a cada iteração** do loop principal via `PeriodicTimer`.

### Como Alterar em Produção

```sql
-- Habilitar worker com batch de 100, polling 60s
UPDATE dlq_reprocess_config 
SET enabled = true, 
    batch_size = 100, 
    polling_interval_seconds = 60,
    updated_at = NOW(),
    updated_by = 'ops-team@empresa.com'
WHERE id = 1;

-- Filtrar só classify e dispatch, idade mínima 30 min
UPDATE dlq_reprocess_config 
SET original_queues = '["catalog.classify", "catalog.dispatch"]'::jsonb,
    min_age_minutes = 30,
    updated_at = NOW(),
    updated_by = 'ops-team@empresa.com'
WHERE id = 1;

-- Desabilitar (para manutenção)
UPDATE dlq_reprocess_config 
SET enabled = false,
    updated_at = NOW(),
    updated_by = 'ops-team@empresa.com'
WHERE id = 1;
```

**Latência de aplicação**: ≤ `polling_interval_seconds` (máximo 30s com default).

---

## Auditoria Query Examples

```sql
-- Últimos 10 batches
SELECT batch_id, started_at, completed_at, total_messages, 
       moved_per_queue, status, worker_id
FROM dlq_reprocess_audit_log
ORDER BY started_at DESC
LIMIT 10;

-- Total movido por fila nas últimas 24h
SELECT 
    (moved_per_queue->>'catalog.classify')::int as classify,
    (moved_per_queue->>'catalog.dispatch')::int as dispatch,
    (moved_per_queue->>'catalog.failures')::int as failures
FROM dlq_reprocess_audit_log
WHERE started_at > NOW() - INTERVAL '24 hours'
AND status IN ('success', 'partial_failure');

-- Batches com erros
SELECT batch_id, started_at, errors, status
FROM dlq_reprocess_audit_log
WHERE status = 'partial_failure' OR status = 'failed'
ORDER BY started_at DESC;

-- Taxa de sucesso por worker
SELECT worker_id, 
       COUNT(*) as total_batches,
       COUNT(*) FILTER (WHERE status = 'success') as success,
       COUNT(*) FILTER (WHERE status = 'partial_failure') as partial,
       COUNT(*) FILTER (WHERE status = 'failed') as failed
FROM dlq_reprocess_audit_log
GROUP BY worker_id;
```

---

## Startup Validation

No startup da aplicação (ou primeiro run do worker), validar:

1. Tabela `dlq_reprocess_config` existe e tem row `id=1`
2. `original_queues` (se não null) contém apenas filas declaradas na topologia RabbitMQ
3. `batch_size`, `polling_interval_seconds`, `min_age_minutes` dentro dos ranges

```csharp
// Em DlqReprocessConfigValidator (IValidateOptions<DlqReprocessOptions>)
public ValidateOptionsResult Validate(string? name, DlqReprocessOptions options)
{
    var failures = new List<string>();
    
    if (options.BatchSize < 1 || options.BatchSize > 1000)
        failures.Add($"batch_size deve ser 1-1000, recebido {options.BatchSize}");
    
    if (options.PollingIntervalSeconds < 10 || options.PollingIntervalSeconds > 3600)
        failures.Add($"polling_interval_seconds deve ser 10-3600, recebido {options.PollingIntervalSeconds}");
    
    if (options.MinAgeMinutes < 0 || options.MinAgeMinutes > 10080)
        failures.Add($"min_age_minutes deve ser 0-10080, recebido {options.MinAgeMinutes}");
    
    if (options.OriginalQueues != null) {
        var knownQueues = new[] { "catalog.classify", "catalog.dispatch", "catalog.failures", "catalog.unroutable" };
        var invalid = options.OriginalQueues.Except(knownQueues, StringComparer.OrdinalIgnoreCase).ToList();
        if (invalid.Any())
            failures.Add($"original_queues contém filas desconhecidas: {string.Join(", ", invalid)}");
    }
    
    return failures.Count == 0 
        ? ValidateOptionsResult.Success 
        : ValidateOptionsResult.Fail(failures);
}
```

---

## Environment Variables (Opcional - Override de Defaults)

Para bootstrapping inicial sem SQL, podem ser usados env vars (lidos uma vez no startup se tabela vazia):

| Env Var | Equivalente DB | Exemplo |
|---------|----------------|---------|
| `DLQ_REPROCESS_ENABLED` | `enabled` | `true` |
| `DLQ_REPROCESS_BATCH_SIZE` | `batch_size` | `100` |
| `DLQ_REPROCESS_POLLING_INTERVAL` | `polling_interval_seconds` | `60` |
| `DLQ_REPROCESS_ORIGINAL_QUEUES` | `original_queues` | `catalog.classify,catalog.dispatch` |
| `DLQ_REPROCESS_MIN_AGE_MINUTES` | `min_age_minutes` | `30` |

> **Nota**: Env vars só usados se tabela estiver vazia (primeiro deploy). Após isso, banco é fonte da verdade.