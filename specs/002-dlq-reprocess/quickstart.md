# Quickstart: DLQ Reprocess Worker

**Feature**: 002-dlq-reprocess  
**Date**: 2026-11-24

---

## Prerequisites

- .NET 10 SDK
- Docker + Docker Compose (para PostgreSQL, RabbitMQ, MongoDB)
- Projeto `LozefMessageCatalogService` compilando e rodando (feature 001 funcional)

---

## 1. Apply Database Migration

```bash
# Na raiz do projeto
cd C:\Users\User\RiderProjects\LozefMessageCatalogService

# Gerar migration (se ainda não existe)
dotnet ef migrations add CreateDlqReprocessTables \
  --project src/adapters/LozefMesageCatalogService.Adapter.Infrastructure \
  --startup-project src/adapters/LozefMessageCatalogService.Adapter.WebAPI \
  --output-dir PostgreSQL/Migrations

# Aplicar migration
dotnet ef database update \
  --project src/adapters/LozefMesageCatalogService.Adapter.Infrastructure \
  --startup-project src/adapters/LozefMessageCatalogService.Adapter.WebAPI
```

Verificar tabelas criadas:
```sql
\dt dlq_reprocess_*
-- Deve mostrar: dlq_reprocess_config, dlq_reprocess_audit_log

SELECT * FROM dlq_reprocess_config;
-- Deve retornar 1 row com id=1, enabled=false, batch_size=50, etc.
```

---

## 2. Enable Worker (SQL)

```sql
-- Habilitar com defaults seguros
UPDATE dlq_reprocess_config 
SET enabled = true, 
    batch_size = 50, 
    polling_interval_seconds = 30,
    min_age_minutes = 0,
    original_queues = null,
    updated_at = NOW(),
    updated_by = 'quickstart'
WHERE id = 1;
```

---

## 3. Run Application

```bash
# Opção A: Via Rider/Visual Studio (F5 no projeto WebAPI)
# O worker roda automaticamente porque App:RunWorkers=true no appsettings.Development.json

# Opção B: CLI
cd src/adapters/LozefMessageCatalogService.Adapter.WebAPI
dotnet run

# Opção C: Worker separado (se configurado)
cd src/adapters/LozefMessageCatalogService.Adapter.Workers
dotnet run
```

Verificar logs de startup:
```
info: LozefMesageCatalogService.Adapter.Infrastructure.Messaging.DlqReprocessWorker[0]
      DlqReprocessWorker starting. Config: enabled=True, batchSize=50, pollingInterval=30s
info: LozefMesageCatalogService.Adapter.Infrastructure.Messaging.DlqReprocessWorker[0]
      DlqReprocessConfig loaded: enabled=True, batchSize=50, pollingInterval=30s, minAgeMinutes=0, originalQueues=<all>
```

---

## 4. Test: Inject Messages into DLQ

### Método A: Via RabbitMQ Management UI
1. Abrir http://localhost:15672 (user: `catalog`, pass: `catalog`)
2. Ir em **Queues** → `catalog.dlq`
3. **Publish message** → Payload JSON com headers:
   ```json
   {
     "properties": {
       "message_id": "test-msg-001",
       "correlation_id": "corr-001",
       "content_type": "application/json",
       "headers": {
         "x-death": [{
           "queue": "catalog.classify",
           "reason": "rejected",
           "time": 1732450000000,
           "count": 1
         }]
       }
     },
     "payload": "{\"eventId\":\"11111111-1111-1111-1111-111111111111\",\"eventType\":\"ContactReceived\",\"schemaVersion\":1,\"storeAlias\":\"catalog-events\",\"route\":\"classify\",\"correlationId\":\"22222222-2222-2222-2222-222222222222\",\"causationId\":null,\"payloadHash\":\"abc123\"}",
     "payload_encoding": "string"
   }
   ```
4. Publicar 5-10 mensagens variando `x-death.queue` entre `catalog.classify`, `catalog.dispatch`, `catalog.failures`

### Método B: Via RabbitMQ CLI (docker)
```bash
# Entrar no container RabbitMQ
docker exec -it lozef-rabbitmq bash

# Publicar mensagem na DLQ com x-death
rabbitmqadmin publish exchange=amq.default routing_key=catalog.dlq \
  payload='{"test":"message"}' \
  properties='{"message_id":"test-001","headers":{"x-death":[{"queue":"catalog.classify","reason":"rejected","time":1732450000000,"count":1}]}}'
```

### Método C: Via .NET Test (Integration Test)
```csharp
// Em teste de integração
await _rabbitMqFixture.PublishToDlqAsync(new[] {
    new DlqTestMessage("catalog.classify", "msg-001"),
    new DlqTestMessage("catalog.dispatch", "msg-002"),
    new DlqTestMessage("catalog.failures", "msg-003")
});
```

---

## 5. Observe Reprocessing

### Logs (Console/Seq/Loki)
Filtrar por `DlqReprocessBatchStarted` e `DlqReprocessBatchCompleted`:
```json
{
  "event": "DlqReprocessBatchCompleted",
  "batch_id": "...",
  "duration_ms": 1234,
  "total_read": 10,
  "moved_per_queue": {"catalog.classify": 4, "catalog.dispatch": 3, "catalog.failures": 2},
  "errors": 0,
  "status": "success"
}
```

### Métricas Prometheus (http://localhost:5237/metrics)
```promql
# Ver batches executados
lozef_catalog_dlq_reprocess_batch_total

# Ver mensagens movidas por fila
lozef_catalog_dlq_reprocess_messages_moved_total{status="moved"}

# Ver duração do batch
lozef_catalog_dlq_reprocess_duration_seconds_bucket
```

### Verificar Filas Originais Receberam Mensagens
RabbitMQ Management UI → Queues → `catalog.classify`, `catalog.dispatch`, `catalog.failures`  
→ **Get messages** → Deve ver mensagens com `x-death` incrementado (2 entries no array)

---

## 6. Test Dynamic Configuration

```sql
-- Alterar batch size para 100
UPDATE dlq_reprocess_config SET batch_size = 100, updated_by = 'test' WHERE id = 1;

-- Filtrar só classify, idade mínima 5 min
UPDATE dlq_reprocess_config 
SET original_queues = '["catalog.classify"]'::jsonb, 
    min_age_minutes = 5,
    updated_by = 'test' 
WHERE id = 1;

-- Desabilitar
UPDATE dlq_reprocess_config SET enabled = false, updated_by = 'test' WHERE id = 1;
```

**Verificar**: Próximo batch (≤ polling_interval) usa nova config. Log `DlqReprocessConfigReloaded` com `changed: true`.

---

## 7. Test Concurrency (2 Instâncias)

```bash
# Terminal 1
cd src/adapters/LozefMessageCatalogService.Adapter.WebAPI
dotnet run

# Terminal 2 (mesmo projeto, porta diferente ou worker separado)
cd src/adapters/LozefMessageCatalogService.Adapter.Workers
dotnet run
```

Injetar 100 mensagens na DLQ. Verificar:
- Log `DlqReprocessLockContention` na instância que não pegou lock
- Métrica `dlq_reprocess_lock_contention_total` incrementa
- **Zero duplicatas** nas filas originais (conferir contagem total = 100)

---

## 8. Test Failure Scenarios

### RabbitMQ Indisponível Durante Reprocessamento
```bash
# Parar RabbitMQ
docker stop lozef-rabbitmq

# Worker tenta processar → logs warning, métricas de falha
# Mensagens permanecem na DLQ (não perdidas)

# Reiniciar RabbitMQ
docker start lozef-rabbitmq

# Próximo batch reprocessa normalmente
```

### Mensagem Sem `x-death` ou Fila Desconhecida
```sql
-- Inserir mensagem malformada direto na DLQ (via management UI)
-- Sem header x-death
```
Resultado: Log warning, métrica `skipped_no_death` ou `skipped_unroutable`, mensagem ignorada (não travar batch).

---

## Troubleshooting

| Sintoma | Causa Provável | Solução |
|---------|----------------|---------|
| Worker não roda | `enabled=false` na config | `UPDATE dlq_reprocess_config SET enabled=true WHERE id=1` |
| Lock contention constante | Muitas instâncias + batch lento | Reduzir instâncias ou aumentar `polling_interval_seconds` |
| Mensagens não saem da DLQ | `original_queues` filtra errado ou `min_age_minutes` alto | Verificar config: `SELECT * FROM dlq_reprocess_config` |
| Métricas não aparecem | Meter não registrado no OpenTelemetry | Verificar `AddMeter("LozefMessageCatalogService.DlqReprocess")` no Program.cs |
| Duplicate messages | Ack falhou após publish | Verificar idempotência no consumer original (Wolverine inbox + message_id) |
| Config não recarrega | `polling_interval_seconds` muito alto | Reduzir para 30s ou reiniciar app para teste rápido |

---

## Useful Queries

```sql
-- Ver config atual
SELECT * FROM dlq_reprocess_config;

-- Últimos batches
SELECT batch_id, started_at, completed_at, total_messages, 
       moved_per_queue, status, worker_id
FROM dlq_reprocess_audit_log
ORDER BY started_at DESC LIMIT 20;

-- Mensagens na DLQ (via RabbitMQ Management API)
curl -u catalog:catalog http://localhost:15672/api/queues/%2f/catalog.dlq
# Resposta: { "messages": 42, "messages_ready": 42, ... }

-- Contar mensagens por fila original na DLQ (requer script)
# Não disponível via SQL direto; usar Management API
```

---

## Validation Checklist (Definition of Done)

- [ ] Migration aplicada sem erros
- [ ] Worker inicia e lê config (`enabled=true`)
- [ ] Mensagens injetadas na DLQ são movidas para filas originais
- [ ] Headers preservados (`message_id`, `correlation_id`, `x-death` incrementado)
- [ ] Métricas Prometheus expostas e incrementando
- [ ] Logs JSON estruturados aparecem
- [ ] Config dinâmica funciona (SQL → próximo batch usa novo valor)
- [ ] Duas instâncias: lock contention logado, zero duplicatas
- [ ] Falha RabbitMQ: mensagens ficam na DLQ, reprocessam após restore
- [ ] Auditoria: `dlq_reprocess_audit_log` populado corretamente