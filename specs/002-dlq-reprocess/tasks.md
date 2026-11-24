---

description: "Task list for DLQ Reprocess Worker implementation"
---

# Tasks: Sistema Inteligente de Reprocessamento de DLQ

**Input**: Design documents from `/specs/002-dlq-reprocess/`

**Prerequisites**: plan.md (required), spec.md (required for user stories), research.md, data-model.md, contracts/

**Tests**: The spec.md does not explicitly request TDD. Tests are included as optional validation tasks but are NOT mandatory for each story.

**Organization**: Tasks are grouped by user story to enable independent implementation and testing of each story.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependencies)
- **[Story]**: Which user story this task belongs to (e.g., US1, US2, US3)
- Include exact file paths in descriptions

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: Ensure project structure aligns with hexagonal architecture and existing feature 001 patterns

- [ ] T001 Verify existing hexagonal structure matches plan.md (Core.Domain, Core.Application, Adapter.Infrastructure, Adapter.WebAPI, Adapter.Workers)
- [ ] T002 [P] Confirm NuGet packages: WolverineFx.RabbitMQ, Npgsql.EntityFrameworkCore.PostgreSQL, OpenTelemetry.Exporter.Prometheus, Microsoft.Extensions.Hosting
- [ ] T003 [P] Verify appsettings.json has `App:RunWorkers: true` and RabbitMQ/MongoDB/PostgreSQL connection strings from feature 001

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: Core infrastructure that MUST be complete before ANY user story can be implemented

⚠️ **CRITICAL**: No user story work can begin until this phase is complete

### 2.1 Database Migration & Entities (All stories depend on this)

- [ ] T004 Create EF Core migration `CreateDlqReprocessTables` in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/Migrations/` with:
  - Table `dlq_reprocess_config` (singleton, id=1, CHECK constraints per data-model.md)
  - Table `dlq_reprocess_audit_log` (batch_id UUID PK, started_at, completed_at, total_messages, moved_per_queue JSONB, errors JSONB, worker_id UUID, status CHECK 'success'|'partial_failure'|'failed')
  - Indexes: idx_dlq_audit_started_at (DESC), idx_dlq_audit_worker_id, idx_dlq_audit_status
  - Default row INSERT for config (enabled=false, batch_size=50, polling_interval_seconds=30, min_age_minutes=0)
- [ ] T005 [P] Create `DlqReprocessDbContext.cs` in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/` extending `DbContext` with DbSets for Config and AuditLog
- [ ] T006 [P] Create domain entity `DlqReprocessConfig.cs` in `src/core/LozefMessageCatalogService.Core.Domain/Entities/` with:
  - SingletonId = 1 constant
  - Properties: Enabled (bool), BatchSize (int 1-1000), PollingIntervalSeconds (int 10-3600), OriginalQueues (IReadOnlyList<string>?), MinAgeMinutes (int 0-10080), UpdatedAt (DateTime), UpdatedBy (string?)
  - Factory `CreateDefault()` and `Update(...)` with validation per data-model.md (ValidateBatchSize, ValidatePollingInterval, ValidateMinAge)
  - Methods `ShouldProcessQueue(string)` and `IsMessageOldEnough(DateTime)`
- [ ] T007 [P] Create domain entity `DlqReprocessAuditLog.cs` in `src/core/LozefMessageCatalogService.Core.Domain/Entities/` with:
  - Properties: BatchId (Guid), StartedAt (DateTime), CompletedAt (DateTime?), TotalMessages (int), MovedPerQueue (Dictionary<string,int>), Errors (List<DlqReprocessError>), WorkerId (Guid), Status (DlqBatchStatus enum)
  - Static `Start(Guid workerId)`, `RecordMessageMoved(string)`, `RecordError(string,string,string)`, `Complete(bool hasErrors)`, `Fail(Exception)`
  - `DlqReprocessError` record (MessageId, Queue, Error)
  - `DlqBatchStatus` enum (InProgress, Success, PartialFailure, Failed)
- [ ] T008 [P] Create value object `DlqMessage.cs` in `src/core/LozefMessageCatalogService.Core.Domain/Entities/` (DeliveryTag ulong, Body ReadOnlyMemory<byte>, Properties IReadOnlyBasicProperties, DeathHeaders IReadOnlyDictionary<string,object>)
- [ ] T009 [P] Create value object `DeathInfo.cs` in `src/core/LozefMessageCatalogService.Core.Domain/Entities/` (Queue string, Reason string, Time DateTime, Count int)

### 2.2 Ports (Core.Application) - All stories depend on these interfaces

- [ ] T010 Create `IDlqReprocessConfigPort.cs` in `src/core/LozefMessageCatalogService.Core.Application/Ports/` with:
  - `Task<DlqReprocessConfig> GetConfigAsync(CancellationToken ct)`
  - `Task UpdateConfigAsync(Action<DlqReprocessConfig> update, CancellationToken ct)`
- [ ] T011 Create `IDlqReprocessAuditPort.cs` in `src/core/LozefMessageCatalogService.Core.Application/Ports/` with:
  - `Task<DlqReprocessAuditLog> StartAuditAsync(Guid workerId, CancellationToken ct)`
  - `Task CompleteAuditAsync(DlqReprocessAuditLog audit, CancellationToken ct)`
- [ ] T012 Create `IDlqMessageReaderPort.cs` in `src/core/LozefMessageCatalogService.Core.Application/Ports/` with:
  - `Task<IReadOnlyList<DlqMessage>> ReadBatchAsync(int batchSize, IReadOnlyList<string>? allowedQueues, int minAgeMinutes, CancellationToken ct)`
- [ ] T013 Create `IDlqMessageRepublisherPort.cs` in `src/core/LozefMessageCatalogService.Core.Application/Ports/` with:
  - `Task<RepublishResult> RepublishAsync(DlqMessage message, CancellationToken ct)` where RepublishResult = (bool Success, string? Error)
- [ ] T014 Create `IDlqReprocessLockPort.cs` in `src/core/LozefMessageCatalogService.Core.Application/Ports/` with:
  - `Task<bool> TryAcquireLockAsync(CancellationToken ct)` (returns true if lock acquired)
  - `Task ReleaseLockAsync(CancellationToken ct)`

### 2.3 Infrastructure Implementations - Repositories (All stories depend on these)

- [ ] T015 Create `DlqReprocessConfigRepository.cs` in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/Repositories/` implementing `IDlqReprocessConfigPort` using `DlqReprocessDbContext`
- [ ] T016 Create `DlqReprocessAuditRepository.cs` in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/Repositories/` implementing `IDlqReprocessAuditPort`
- [ ] T017 Create `DlqReprocessLockRepository.cs` in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/Repositories/` implementing `IDlqReprocessLockPort` using `pg_try_advisory_xact_lock(123456789)` (hash of "dlq_reprocess_worker")

### 2.4 DependencyInjection Registration (All stories depend on this)

- [ ] T018 Update `DependencyInjection.cs` in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/` to register:
  - `services.AddDbContext<DlqReprocessDbContext>(...)` (can share CatalogDbContext if preferred)
  - `services.AddScoped<IDlqReprocessConfigPort, DlqReprocessConfigRepository>()`
  - `services.AddScoped<IDlqReprocessAuditPort, DlqReprocessAuditRepository>()`
  - `services.AddScoped<IDlqReprocessLockPort, DlqReprocessLockRepository>()`
  - `services.AddScoped<IDlqMessageReaderPort, DlqMessageReader>()` (to be created in US1)
  - `services.AddScoped<IDlqMessageRepublisherPort, DlqMessageRepublisher>()` (to be created in US1)
  - `services.AddSingleton<DlqReprocessMetrics>()` (to be created in US4)
  - `services.AddHostedService<DlqReprocessWorker>()` (to be created in US1)

---

## Phase 3: User Story 1 - Reprocessar mensagens da DLQ em batch controlado (Priority: P1) 🎯 MVP

**Goal**: Worker lê batch da DLQ (`catalog.dlq`), republica mensagens nas filas originais (`catalog.classify`, `catalog.dispatch`, `catalog.failures`) preservando headers e incrementando `x-death`, remove da DLQ via ack

**Independent Test**: Com mensagens na DLQ (catalog.dlq), configurar batch_size=10, enabled=true, acionar worker e verificar que exatamente N mensagens voltam para suas filas originais respectivas mantendo routing key, headers e payload originais

### Implementation for User Story 1

- [ ] T019 [P] [US1] Create `DlqMessageReader.cs` in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Messaging/` implementing `IDlqMessageReaderPort`:
  - Inject `IConnection` (from Wolverine/RabbitMQ) and `ILogger<DlqMessageReader>`
  - `ReadBatchAsync`: Use `channel.BasicGet("catalog.dlq", autoAck: false)` in loop up to batchSize
  - Parse `x-death` header → `DeathInfo` (queue, reason, time, count)
  - Filter by `allowedQueues` (if not null) and `minAgeMinutes` (if > 0)
  - Return `List<DlqMessage>` with DeliveryTag, Body, Properties, DeathHeaders
- [ ] T020 [P] [US1] Create `DlqMessageRepublisher.cs` in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Messaging/` implementing `IDlqMessageRepublisherPort`:
  - Inject `IMessageBus` (Wolverine) and `ILogger<DlqMessageRepublisher>`
  - `RepublishAsync`: Extract original queue from `DeathInfo.Queue`, preserve all headers (message_id, correlation_id, content_type, headers, delivery_mode, priority)
  - Increment `x-death` array with new entry: queue="catalog.dlq", reason="reprocessed", time=now, count=1
  - Publish via Wolverine `IMessageBus.InvokeAsync` or direct RabbitMQ publish to original queue
  - Use publisher confirms (`WaitForConfirms`) for durability
  - Return `RepublishResult` (success/error)
- [ ] T021 [US1] Create `ReprocessDlqBatchUseCase.cs` in `src/core/LozefMessageCatalogService.Core.Application/UseCases/`:
  - Inject `IDlqReprocessConfigPort`, `IDlqReprocessLockPort`, `IDlqReprocessAuditPort`, `IDlqMessageReaderPort`, `IDlqMessageRepublisherPort`, `DlqReprocessMetrics`, `ILogger`
  - `ExecuteAsync(CancellationToken ct)`: Acquire lock → if failed, increment lock_contention metric, return
  - Start audit log → Read batch → For each message: republish → if success: ack DLQ (via reader channel), record moved; if fail: nack requeue=true, record error
  - Complete audit → Update metrics (batch_total, messages_moved, duration, batch_size)
  - Handle exceptions: audit.Fail(ex), metrics.errors++
- [ ] T022 [US1] Create `DlqReprocessWorker.cs` in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Messaging/` (BackgroundService):
  - Inject `ReprocessDlqBatchUseCase`, `IDlqReprocessConfigPort`, `ILogger<DlqReprocessWorker>`
  - `ExecuteAsync`: `PeriodicTimer` with initial 30s, loop: `await timer.WaitForNextTickAsync(ct)` → load config → if !enabled continue → update timer period if polling_interval changed → `await useCase.ExecuteAsync(ct)`
  - Log structured JSON: DlqReprocessBatchStarted, DlqReprocessBatchCompleted, DlqReprocessLockContention, DlqReprocessConfigReloaded
- [ ] T023 [US1] Apply migration and verify tables: `dotnet ef database update --project src/adapters/LozefMesageCatalogService.Adapter.Infrastructure --startup-project src/adapters/LozefMessageCatalogService.Adapter.WebAPI`
- [ ] T024 [US1] Test US1 independently: Enable worker via SQL, inject 5 test messages into `catalog.dlq` with `x-death` headers via RabbitMQ Management UI, verify messages appear in original queues with incremented `x-death`

---

## Phase 4: User Story 2 - Configuração dinâmica de batch size via banco de dados (Priority: P1)

**Goal**: Worker lê configuração da tabela `dlq_reprocess_config` a cada iteração; alterações via SQL refletem no próximo batch sem restart

**Independent Test**: Alterar `batch_size` na tabela via SQL, aguardar polling interval, verificar que próxima iteração usa novo batch size (log `DlqReprocessConfigReloaded` com `changed: true`)

### Implementation for User Story 2

- [ ] T025 [US2] Verify `DlqReprocessConfigRepository.GetConfigAsync` reads fresh data each call (no caching, `AsNoTracking()`)
- [ ] T026 [US2] Verify `DlqReprocessWorker.ExecuteAsync` calls `GetConfigAsync` at start of each iteration
- [ ] T027 [US2] Verify `PeriodicTimer` period updates when `config.PollingIntervalSeconds` changes (recreate timer)
- [ ] T028 [US2] Add structured log `DlqReprocessConfigReloaded` with `changed: true/false`, `old_config`, `new_config` in `DlqReprocessWorker`
- [ ] T029 [US2] Add metric `dlq_reprocess_config_reload_total{changed="true|false"}` increment in `DlqReprocessMetrics` and worker
- [ ] T030 [US2] Test US2 independently: Start worker, `UPDATE dlq_reprocess_config SET batch_size=100 WHERE id=1`, wait ≤ polling_interval, verify log shows changed=true and next batch processes 100 messages

---

## Phase 5: User Story 3 - Controle de concorrência e idempotência no reprocessamento (Priority: P1)

**Goal**: Apenas uma instância processa por vez (advisory lock); mensagens não duplicadas nas filas originais; falha no publish mantém mensagem na DLQ

**Independent Test**: Iniciar 2 instâncias do worker simultaneamente com 100 mensagens na DLQ, verificar zero duplicatas nas filas originais (contagem total = 100), lock contention logado na instância perdedora

### Implementation for User Story 3

- [ ] T031 [US3] Verify `DlqReprocessLockRepository.TryAcquireLockAsync` uses `pg_try_advisory_xact_lock(123456789)` within same transaction as audit start
- [ ] T032 [US3] Verify `DlqReprocessWorker` calls `TryAcquireLockAsync` before `ReprocessDlqBatchUseCase.ExecuteAsync`; if false, log `DlqReprocessLockContention` (Debug level), increment metric `dlq_reprocess_lock_contention_total`, skip iteration
- [ ] T033 [US3] Verify `DlqMessageRepublisher` uses publisher confirms (`WaitForConfirms` or `WaitForConfirmsAsync`) - if confirm fails, return error, message stays in DLQ (nack requeue=true)
- [ ] T034 [US3] Verify `DlqMessageReader` does NOT ack message until `RepublishAsync` returns success (atomic per-message: publish → ack)
- [ ] T035 [US3] Verify `x-death` increment logic in `DlqMessageRepublisher` adds new entry with reason="reprocessed" so re-reprocessed messages have count=2, etc.
- [ ] T036 [US3] Test US3 independently: Run 2 API instances (or Worker + API), inject 50 messages, verify `dlq_reprocess_lock_contention_total` > 0, verify zero duplicate `message_id` in original queues

---

## Phase 6: User Story 4 - Observabilidade e auditoria do reprocessamento (Priority: P2)

**Goal**: Métricas Prometheus expostas, logs JSON estruturados, tabela de auditoria populada

**Independent Test**: Reprocessar batch, consultar métricas Prometheus (`dlq_reprocess_messages_moved_total{original_queue="catalog.classify",status="moved"}`), logs JSON, e `dlq_reprocess_audit_log` - todos consistentes

### Implementation for User Story 4

- [ ] T037 [P] [US4] Create `DlqReprocessMetrics.cs` in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Messaging/`:
  - `static readonly Meter _meter = new("LozefMessageCatalogService.DlqReprocess")`
  - `Counter<long> BatchTotal = _meter.CreateCounter<long>("dlq_reprocess_batch_total")` (label: status)
  - `Counter<long> MessagesMoved = _meter.CreateCounter<long>("dlq_reprocess_messages_moved_total")` (labels: original_queue, status)
  - `Histogram<double> Duration = _meter.CreateHistogram<double>("dlq_reprocess_duration_seconds")` (buckets: 0.1,0.5,1,2,5,10,30,60)
  - `Gauge<int> BatchSize = _meter.CreateGauge<int>("dlq_reprocess_batch_size")`
  - `Counter<long> LockContention = _meter.CreateCounter<long>("dlq_reprocess_lock_contention_total")`
  - `Counter<long> ConfigReload = _meter.CreateCounter<long>("dlq_reprocess_config_reload_total")` (label: changed)
- [ ] T038 [US4] Register meter in `Program.cs` / `WebApiConfiguration.cs` existing `AddOpenTelemetry()`:
  - `.AddMeter("LozefMessageCatalogService.DlqReprocess")`
- [ ] T039 [US4] In `ReprocessDlqBatchUseCase.ExecuteAsync`: Measure duration with `Stopwatch`, record `Duration.Record(elapsed.Seconds)`, `BatchTotal.Add(1, status)`, `BatchSize.Record(batch.Count)`, `MessagesMoved.Add(count, originalQueue, status)`
- [ ] T040 [US4] In `DlqReprocessWorker`: Record `ConfigReload.Add(1, changed)`, `LockContention.Add(1)` on contention
- [ ] T041 [US4] Verify structured logs (JSON) in `DlqReprocessWorker` and `ReprocessDlqBatchUseCase`:
  - `DlqReprocessBatchStarted`: batch_id, worker_id, config snapshot
  - `DlqReprocessBatchCompleted`: batch_id, worker_id, duration_ms, total_read, moved_per_queue, skipped counts, errors, status
  - `DlqReprocessLockContention`: worker_id, message
  - `DlqReprocessConfigReloaded`: worker_id, changed, old/new config
- [ ] T042 [US4] Verify `DlqReprocessAuditRepository` persists `DlqReprocessAuditLog` with all fields (moved_per_queue JSONB, errors JSONB)
- [ ] T043 [US4] Test US4 independently: Run worker, check `/metrics` endpoint for `dlq_reprocess_*` metrics, check logs for JSON structure, query `dlq_reprocess_audit_log` for completed batch

---

## Phase 7: User Story 5 - Filtro por fila original e age-based reprocessing (Priority: P3)

**Goal**: Configuração `original_queues` (array JSONB) e `min_age_minutes` filtram quais mensagens da DLQ são reprocessadas

**Independent Test**: Configurar `original_queues = ["catalog.classify"]` e `min_age_minutes = 60`, injetar mensagens de classify (30min atrás) e dispatch (2h atrás), verificar apenas dispatch é movida

### Implementation for User Story 5

- [ ] T044 [US5] Verify `DlqMessageReader.ReadBatchAsync` filters by `allowedQueues` (from config.OriginalQueues) - case-insensitive match on `DeathInfo.Queue`
- [ ] T045 [US5] Verify `DlqMessageReader.ReadBatchAsync` filters by `minAgeMinutes` - skip if `(DateTime.UtcNow - DeathInfo.Time).TotalMinutes < minAgeMinutes`
- [ ] T046 [US5] Add skipped counters to `ReprocessDlqBatchUseCase` and metrics: `skipped_filter`, `skipped_age`, `skipped_no_death`, `skipped_unroutable` (status labels on `messages_moved_total`)
- [ ] T047 [US5] Add structured log fields for skipped counts in `DlqReprocessBatchCompleted` log
- [ ] T048 [US5] Test US5 independently: Set config `original_queues='["catalog.classify"]'`, `min_age_minutes=60`, inject messages with varying queues/ages, verify only matching messages moved, skipped counts in metrics/logs/audit

---

## Phase 8: Polish & Cross-Cutting Concerns

**Purpose**: Improvements that affect multiple user stories, validation, documentation

- [ ] T049 [P] Run quickstart.md validation steps end-to-end (migration, enable, inject, observe, config change, concurrency, failure)
- [ ] T050 [P] Add integration test in `tests/LozefMessageCatalogService.IntegrationTests/` for full DLQ reprocess flow (Testcontainers PostgreSQL + RabbitMQ)
- [ ] T051 [P] Add contract test for config table schema in `tests/LozefMessageCatalogService.ContractTests/`
- [ ] T052 Update `README.md` or `docs/` with DLQ reprocess worker operational guide
- [ ] T053 Verify all FR-001 through FR-012 from spec.md are implemented
- [ ] T054 Code cleanup: remove unused usings, ensure nullable reference types, consistent naming
- [ ] T055 Security review: Ensure no SQL injection (EF Core parameterized), no sensitive data in logs
- [ ] T056 Performance: Verify batch processing < 5s for batch_size=100 (target from SC-001)

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: No dependencies - can start immediately
- **Foundational (Phase 2)**: Depends on Setup completion - **BLOCKS all user stories**
- **User Stories (Phase 3-7)**: All depend on Foundational phase completion
  - US1 (P1) is MVP - can start immediately after Foundational
  - US2 (P1), US3 (P1) can start after Foundational (independent of US1 but US1 provides the worker they enhance)
  - US4 (P2) depends on US1 (worker exists to emit metrics/logs)
  - US5 (P3) depends on US1 (reader exists to filter)
- **Polish (Phase 8)**: Depends on all desired user stories being complete

### User Story Dependencies

| Story | Can Start After | Depends On | Notes |
|-------|-----------------|------------|-------|
| US1 (P1) | Foundational (Phase 2) | None | **MVP - delivers core reprocessing** |
| US2 (P1) | Foundational (Phase 2) | US1 enhances | Config reading already in US1 worker |
| US3 (P1) | Foundational (Phase 2) | US1 enhances | Lock + idempotency already in US1 |
| US4 (P2) | Foundational + US1 | US1 | Metrics/logs emitted by worker from US1 |
| US5 (P3) | Foundational + US1 | US1 | Filtering in reader from US1 |

### Within Each User Story

- Models/Ports before Services/Implementations
- Core implementation before integration/test
- Story complete and independently testable before moving to next priority

---

## Parallel Opportunities

- **Phase 1**: All T001-T003 can run in parallel
- **Phase 2**: T004-T017 can run in parallel (different files: migration, DbContext, entities, ports, repositories)
- **Phase 2**: T018 (DI registration) depends on T010-T017 completion
- **Phase 3 (US1)**: T019, T020 (Reader, Republisher) can run in parallel
- **Phase 3 (US1)**: T021 (UseCase) depends on T019, T020
- **Phase 3 (US1)**: T022 (Worker) depends on T021
- **Phase 4 (US2)**: T025-T030 can run in parallel (mostly verification)
- **Phase 5 (US3)**: T031-T035 can run in parallel (mostly verification)
- **Phase 6 (US4)**: T037 (Metrics class) [P], T038 (OTel registration) [P], T039-T042 (integration)
- **Phase 7 (US5)**: T044-T047 can run in parallel (verification + small additions)
- **Phase 8**: T049-T056 can run in parallel

### Parallel Example: User Story 1 (MVP)

```bash
# Launch models/ports in parallel (different files):
Task: "Create DlqMessageReader.cs in src/adapters/.../Messaging/"
Task: "Create DlqMessageRepublisher.cs in src/adapters/.../Messaging/"

# Then sequential:
Task: "Create ReprocessDlqBatchUseCase.cs in src/core/.../UseCases/"
Task: "Create DlqReprocessWorker.cs in src/adapters/.../Messaging/"
```

---

## Implementation Strategy

### MVP First (User Story 1 Only)

1. Complete Phase 1: Setup
2. Complete Phase 2: Foundational (CRITICAL - blocks all stories)
3. Complete Phase 3: User Story 1
4. **STOP and VALIDATE**: Test User Story 1 independently per quickstart.md
5. Deploy/demo if ready

### Incremental Delivery

1. Complete Setup + Foundational → Foundation ready
2. Add User Story 1 → Test independently → **MVP Delivered!**
3. Add User Story 2 → Test independently → Deploy/Demo
4. Add User Story 3 → Test independently → Deploy/Demo
5. Add User Story 4 → Test independently → Deploy/Demo
6. Add User Story 5 → Test independently → Deploy/Demo
7. Each story adds value without breaking previous stories

### Parallel Team Strategy

With multiple developers:

1. Team completes Setup + Foundational together (split T004-T017)
2. Once Foundational is done:
   - Developer A: User Story 1 (T019-T024)
   - Developer B: User Stories 2+3 (T025-T036) - enhancements to US1
   - Developer C: User Story 4 (T037-T043) - observability
   - Developer D: User Story 5 (T044-T048) - filtering
3. Stories complete and integrate independently
4. Team converges on Phase 8 (Polish)

---

## Notes

- [P] tasks = different files, no dependencies
- [Story] label maps task to specific user story for traceability
- Each user story should be independently completable and testable
- **Tests are optional** - spec.md does not mandate TDD; test tasks included for validation
- Verify independent test criteria from spec.md for each story before marking complete
- Commit after each task or logical group
- Stop at any checkpoint to validate story independently
- Avoid: vague tasks, same file conflicts, cross-story dependencies that break independence