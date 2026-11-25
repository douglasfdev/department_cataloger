---

description: "Task list for chat observability feature implementation"

---

# Tasks: Simulador mínimo de chat e observabilidade do fluxo de IA

**Input**: Design documents from `/specs/003-chat-observability/`

**Prerequisites**: plan.md (required), spec.md (required for user stories), research.md, data-model.md, contracts/, quickstart.md

**Tests**: Only include test tasks if explicitly requested. Tests are OPTIONAL.

**Organization**: Tasks grouped by user story for independent implementation and testing.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependencies)
- **[Story]**: User story this task belongs to (US1, US2, US3)
- Include exact file paths in descriptions

## Path Conventions

- **Core**: `src/core/LozefMessageCatalogService.Core.*/`
- **Infrastructure**: `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/`
- **Workers**: `src/adapters/LozefMessageCatalogService.Adapter.Workers/`
- **WebAPI**: `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/`
- **Tests**: `tests/LozefMessageCatalogService.{UnitTests,ContractTests,IntegrationTests}/`
- **Simulator UI**: `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/wwwroot/simulator/`
- **Scripts**: `scripts/`
- **Deploy**: `deploy/`

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: Project initialization and basic structure for the new feature

- [ ] T001 Create simulator static assets directory structure at `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/wwwroot/simulator/`
- [ ] T002 Add OpenTelemetry NuGet packages to WebAPI and Infrastructure projects (OTel SDK stable, OTLP exporter, ASP.NET Core instrumentation, HTTP instrumentation, resource detector)
- [ ] T003 [P] Add Jaeger and OTel Collector to `deploy/chat-observability.compose.yml` overlay (Collector config: otlp receiver, batch/memory_limiter/resource_attributes_filter processors, jaeger + prometheus exporters)
- [ ] T004 [P] Update `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/LozefMessageCatalogService.Adapter.WebAPI.csproj` with OTel package references and version lock
- [ ] T005 [P] Update `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/LozefMesageCatalogService.Adapter.Infrastructure.csproj` with OTel package references
- [ ] T006 Configure OTel Collector resource attributes filter to remove `content`, `subject`, `problem.*`, `confidence`, `needsReview`, `assunto`, `customer.*`, `department.*`, `traceId` as label

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: Core infrastructure that MUST be complete before ANY user story implementation

- [ ] T007 Add `OperationalOccurrence` entity and configuration in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/Entities/OperationalOccurrence.cs` (Id, ContactId, Sequence monotonic, Stage enum, Kind enum, OccurredAt, OperationId, AttemptId, DurationSeconds, SafeReasonCode, TraceId, SpanId) with unique index on (ContactId, Sequence)
- [ ] T008 Add `ProcessingAttempt` entity and configuration in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/Entities/ProcessingAttempt.cs` (Id, OperationId, AttemptNumber, FencingToken, StartedAt, EndedAt, Outcome enum, ErrorCode, DurationSeconds, TraceId, SpanId) with unique index on (OperationId, AttemptNumber)
- [ ] T009 Extend `ProcessingOperation` in `src/core/LozefMessageCatalogService.Core.Domain/Contacts/ProcessingOperation.cs`: add DeadlineAt fixed per generation, AttemptCount, PolicyVersion, LastErrorCode (allowlist); ensure DeadlineAt does not reset on retry
- [ ] T010 Extend `Dispatch` projection in `src/core/LozefMessageCatalogService.Core.Domain/Contacts/Dispatch.cs`: add `ExpectedContactVersion`, `SafeFailureCode`; confirm delivery only via `DepartmentWorkItem` existence, not event receipt
- [ ] T011 Create `OperationalPolicy.Default` v1 central policy in `src/core/LozefMessageCatalogService.Core.Application/Policies/OperationalPolicy.cs` (timeout IA 15s, deadline 120s, max 4 attempts total, delays 2/10/30s + jitter ≤20%, concurrency 4)
- [ ] T012 [P] Create `SafeReasonCode` allowlist enum and sanitizer in `src/core/LozefMessageCatalogService.Core.Application/Common/SafeReasonCode.cs` for error sanitization across logs, traces, events
- [ ] T013 Create `TraceContext` metadata holder in `src/core/LozefMessageCatalogService.Core.Domain/Common/TraceContext.cs` (traceparent, tracestate allowlist) for W3C propagation
- [ ] T014 Add OTel `ActivitySource` and `Meter` singletons in `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Infrastructure/Telemetry/ActivitySources.cs` and `Meters.cs` (names: `LozefMessageCatalogService.WebAPI`, `LozefMessageCatalogService.WebAPI`)
- [ ] T015 Add OTel SDK configuration in `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Configuration/TelemetryConfiguration.cs`: ASP.NET Core + HTTP instrumentation, batch processor (500 items, 2s, queue 2000), OTLP HTTP exporter to Collector, resource attributes, sampler
- [ ] T016 Create `OperationalOccurrenceRepository` in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/Repositories/OperationalOccurrenceRepository.cs` with methods: `AppendAsync`, `GetByContactAsync`, `GetSequenceAsync`
- [ ] T017 Create `ProcessingAttemptRepository` in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/Repositories/ProcessingAttemptRepository.cs` with methods: `CreateAsync`, `CompleteAsync`, `GetByOperationAsync`
- [ ] T018 [P] Add `IsAllDataRequested` checks before `SetTag` in all manual spans; use `Activity.Links` to link previous attempts to new `ai.classify` spans
- [ ] T019 [P] Create structured logging filter pipeline in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Logging/TelemetryLogSanitizer.cs` to remove `content`, `contentHash`, `subject`, `assunto`, `prompt`, `response`, `problemId`, `confidence`, `needsReview`, auth headers, SQL params, stack traces from third-party libraries before any sink

---

## Phase 3: User Story 1 - Simular um contato e acompanhar a análise real (Priority: P1) — MVP

**Goal**: Demonstrator sends synthetic message and tracks real AI classification through states

**Independent Test**: With authorized test identity, published catalog, and real AI service, send synthetic message and verify protocol, state history, and result against service records. No metrics panel or human evaluation needed.

### Implementation for User Story 1

- [ ] T020 [P] [US1] Create simulator static HTML page at `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/wwwroot/simulator/index.html` (banner "dados sintéticos; IA real; destinos de demonstração", textarea 1–10000 chars, send/new contact/query protocol/exit buttons, session history list, timeline area, CSP same-origin, no inline scripts/styles)
- [ ] T021 [P] [US1] Create simulator JavaScript module at `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/wwwroot/simulator/simulator.js` (sourceMessageId UUID per intent, retry button reuses identity, new contact generates new ID, JWT in memory only, no localStorage/sessionStorage/URL, clear DOM/token/pending/history on exit/401/session change)
- [ ] T022 [P] [US1] Create simulator CSS at `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/wwwroot/simulator/simulator.css` (minimal, text-only rendering, no HTML from messages, responsive)
- [ ] T023 [US1] Add static files middleware for `/simulator/` in `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Configuration/WebApiConfiguration.cs` (serve wwwroot/simulator, no directory browsing, cache-control no-store)
- [ ] T024 [US1] Implement `GET /api/v1/simulator/context` endpoint in `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Controllers/SimulatorController.cs` (requires JWT + `simulator` permission + customer_id; returns `{sessionSubject, aiMode:"real", demoEnvironment:true, syntheticOnly:true, dispatchTarget:"isolatedDepartmentInbox", realProviderConfigured:true}`; 503 if real provider not configured/isolated; 401/403 appropriate)
- [ ] T025 [US1] Modify `ReceiveContact` use case in `src/core/LozefMessageCatalogService.Core.Application/UseCases/ReceiveContact.cs` to create initial `ProcessingOperation` (stage=classify, generation=1) and `OperationalOccurrence` (receive.started, receive.completed) in same transaction as Contact + handoff
- [ ] T026 [US1] Add idempotency handling in `ReceiveContact`: same `(CustomerId, Channel, SourceMessageId)` with same hash → 200 replay with existing contact; different hash → 409 conflict; map concurrent conflicts consistently
- [ ] T027 [US1] Implement `GET /api/v1/contacts/{id}/observation` endpoint in `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Controllers/ContactsController.cs` (owner or operator with scope; agent empty departments denied; global operator explicit role; returns snapshot with `revision`, `businessStatus`, `classification`, `review`, `dispatch`, `failure`, `occurrences`, `telemetryEvidence`; pagination with `afterSequence`/`pageSize`; PostgreSQL unavailable → 503 with last snapshot warning)
- [ ] T028 [P] [US1] Add projection query for operational snapshot in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/Repositories/ContactObservationQueryRepository.cs` (consistent read, includes `OperationalOccurrence` sequence, `Classification`, `Dispatch` status, `failure` with sanitized reason)
- [ ] T029 [US1] Configure real AI provider requirement: in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/DependencyInjection.cs` register `OpenAiCompatibleMessageClassifier` only when `AI:Mode=OpenAiCompatible` with real config; demo returns 503 `demo_real_provider_unavailable` if not configured; Fixture only in test suite
- [ ] T030 [P] [US1] Align AI timeout in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/AI/OpenAiCompatibleMessageClassifier.cs` to 15s (from `OperationalPolicy.Default`) instead of default 30s
- [ ] T031 [US1] Update `ClassifyContact` in `src/core/LozefMessageCatalogService.Core.Application/UseCases/ClassifyContact.cs` to emit complete `ClassificationOccurred` payload (`catalogVersion`, `needsReview`, `confidence`, `problemId`, `traceId`, `spanId`); single classification author; consumer only verifies/observes
- [ ] T032 [US1] Fix `CatalogEventHandlers` in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Messaging/CatalogEventHandlers.cs` to use original `dispatchId` from event, not create new Dispatch; verify/observe only
- [ ] T033 [US1] Add `OperationalOccurrence` writes in `ClassifyContact` result commit: `ai.completed`, `apply.completed`, `dispatch.status` change to `awaitingConfirmation` or `pendingReview` with `reviewRequired` occurrence

### UI Integration Tests (if requested)

- [ ] T034 [P] [US1] Create integration test for simulator context endpoint in `tests/LozefMessageCatalogService.ContractTests/SimulatorContextTests.cs` (401, 403, 503, 200 with real provider)
- [ ] T035 [P] [US1] Create integration test for contact send idempotency in `tests/LozefMessageCatalogService.IntegrationTests/ReceiveContactIdempotencyTests.cs` (202 new, 200 replay, 409 conflict, 422 validation, 413 limit)

**Checkpoint**: US1 functional — send message, see states (sent → received → analyzing → classified/awaitingDispatch/pendingReview), protocol, proposed department, review status

---

## Phase 4: User Story 2 - Localizar uma mensagem no fluxo observado (Priority: P2)

**Goal**: Operator traces protocol through correlated operations including async processing and AI call

**Independent Test**: Submit synthetic contacts via existing channel, locate operations in protected operational query and observability records. Verify volumes and durations in known test window.

### Implementation for User Story 2

- [ ] T036 [US2] Implement `GET /api/v1/operations/contacts/{id}/telemetry` endpoint in `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Controllers/OperationsController.cs` (operator with scope only; authorizes traceId against contact; returns `{evidenceStatus, traces:[{traceId,attemptId,viewerPath}]}`; viewerPath allowlist same-origin proxy; proxy validates ownership)
- [ ] T037 [P] [US2] Create Jaeger trace proxy endpoint in `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Controllers/JaegerProxyController.cs` (authenticated, verifies traceId belongs to contact in operator scope, proxies to Jaeger UI path; restricted operator only sees traces for their department contacts)
- [ ] T038 [US2] Implement `GET /api/v1/operations/indicators` endpoint in `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Controllers/OperationsController.cs` (global operator only; `[from,to)` max 24h; source operationalRecords; returns counts with definitions/units/dimensions; accepted by ReceivedAt, classified distinct contacts with valid auto result, failedAttempts ended failed/interrupted, retryAttempts started after first in same generation, stageDurations for ended attempts; no individual dimensions or accuracy)
- [ ] T039 [P] [US2] Create indicators query service in `src/core/LozefMessageCatalogService.Core.Application/Queries/OperationalIndicatorsQuery.cs` reading from PostgreSQL committed records (not log aggregation)
- [ ] T040 [US2] Add OpenTelemetry manual spans at business boundaries per contract:
  - `contact.receive` (SERVER) in ReceiveContact
  - `operation.claim` (INTERNAL) in Scheduler claim
  - `ai.classify` (CLIENT) in OpenAiCompatibleMessageClassifier
  - `contact.classify.apply` (INTERNAL) in ClassifyContact result
  - `dispatch.create` (INTERNAL) in Dispatch creation
  - `dispatch.inbox.insert` (INTERNAL) in DepartmentWorkItem insert
  - `handoff.{claim,transfer,suspend}` (INTERNAL) in EventHandoffRelay
  - `outbox.publish` (PRODUCER) in OutboxDispatcher
  - `consumer.process` (CONSUMER) in Wolverine consumers
- [ ] T041 [P] [US2] Add OTel metrics per contract in `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Infrastructure/Telemetry/Metrics.cs`:
  - `contacts_received_total` (channel, result)
  - `contacts_classified_total` (result, catalogVersion prefix)
  - `processing_attempts_total` (stage, result)
  - `processing_retries_total` (stage, generation bucket)
  - `processing_stage_duration_seconds` (stage, result)
  - `ai_classification_duration_seconds` (result)
  - `handoff_transfer_duration_seconds`
  - `outbox_publish_duration_seconds` (outcome)
  - `operational_records_observation_latency_seconds`
- [ ] T042 [US2] Update Scheduler in `src/adapters/LozefMessageCatalogService.Adapter.Workers/Workers/ProcessingScheduler.cs` to use `OperationalPolicy.Default` v1 (delays 2/10/30s, max 4 attempts, deadline 120s fixed per generation, count attempts in claim, distinguish transient/permanent, register occurrence and terminal failure atomically, preserve fence/recovery)
- [ ] T043 [US2] Add `ProcessingAttempt` creation at claim (CAS + attempt) and completion at result (succeeded/failed/interrupted); crash without completion stays running until recovery registers interrupted
- [ ] T044 [US2] Add `OperationalOccurrence` kinds: `wait.started`, `classify.started`, `ai.completed`, `apply.completed`, `dispatch.started`, `deliveryConfirmed`, `retryScheduled`, `reviewRequired`, `interrupted`, `failed` with sanitized reason codes
- [ ] T045 [P] [US2] Add W3C `traceparent` propagation to handoffs, Mongo documents, and RabbitMQ references; store optionally in durable metadata; absent at start begins new trace linked by business correlation; do not mix incompatible W3C protocols

### Contract/Integration Tests (if requested)

- [ ] T046 [P] [US2] Create contract test for `/observation` endpoint in `tests/LozefMessageCatalogService.ContractTests/ContactObservationContractTests.cs` (401, 403, 404 indistinguishable, 422 invalid cursor, 503 PG down with warning, snapshot revision monotonic, occurrences ordered by sequence, telemetryEvidence notRequested for client)
- [ ] T047 [P] [US2] Create contract test for `/telemetry` endpoint in `tests/LozefMessageCatalogService.ContractTests/ContactTelemetryContractTests.cs` (401, 403 scope, 404 not found, evidenceStatus available/partial/unavailable, viewerPath allowlist)
- [ ] T048 [P] [US2] Create contract test for `/indicators` endpoint in `tests/LozefMessageCatalogService.ContractTests/OperationalIndicatorsContractTests.cs` (401, 403 non-global, 422 window, definitions/units/dimensions present, counts match committed records)

**Checkpoint**: US2 functional — operator queries protocol, sees correlated timeline with attempts, retrieves traces via proxy, gets exact indicators from operational records

---

## Phase 5: User Story 3 - Entender falhas sem repetir contatos indevidamente (Priority: P3)

**Goal**: Distinguish send failure, wait, processing failure; track recoveries without interpreting silence as success or creating duplicates

**Independent Test**: Prepare synthetic contact in failure and recovery via existing mechanism; open histories in simulator and verify explanation, attempts, final state without indicators screen.

### Implementation for User Story 3

- [ ] T049 [US3] Enhance simulator JS to distinguish local send state ("enviado/aceite não confirmado") vs confirmed "aceito" — only after HTTP 202/200 body read; timeout/banner "aceite não confirmado"; repeat button preserves identity
- [ ] T050 [US3] Enhance simulator JS to show terminal failure state with stage and sanitized reason (from `failure` in observation); preserve valid classification when dispatch fails; show "atualização indisponível" on GET failure without regressing state
- [ ] T051 [US3] Implement idempotent replay in `ReceiveContact`: same `sourceMessageId` + same hash → 200 with existing contact; different hash → 409; concurrent conflicts mapped consistently
- [ ] T052 [US3] Ensure Scheduler preserves previous attempt on retry: `ProcessingAttempt` with outcome failed/interrupted kept; new attempt with incremented number; `OperationalOccurrence` `retryScheduled` and new `classify.started`
- [ ] T053 [US3] Implement terminal failure in Scheduler when max attempts (4 total) or deadline exceeded: `ProcessingOperation` status Failed, `OperationalOccurrence` failed/interrupted with `SafeReasonCode` (`max_retries_exceeded` | `deadline_exceeded`), no new generation created by chat
- [ ] T054 [US3] Add support for authorized reprocessing (existing endpoint) to create new generation with new `ProcessingOperation`; preserve all prior occurrences/attempts; chat only queries
- [ ] T055 [US3] Enhance simulator JS reconnection logic: on network loss, stop polling, show "atualização indisponível" banner, keep last confirmed state; on reconnect, immediate GET without POST; clear session data on refresh/401/session change

### Integration Tests (if requested)

- [ ] T056 [P] [US3] Create integration test for idempotent replay with lost HTTP response in `tests/LozefMessageCatalogService.IntegrationTests/ReceiveContactReplayTests.cs` (lost 202 body → repeat same ID → 200 same contact; different content → 409; verified by contact count)
- [ ] T057 [P] [US3] Create integration test for transient failure + retry in `tests/LozefMessageCatalogService.IntegrationTests/ProcessingRetryTests.cs` (induce provider unavailability → failed attempt → retry scheduled → new attempt → attempt count preserved; terminal after 4 attempts or 120s with failure code)
- [ ] T058 [P] [US3] Create integration test for reconnection without resend in `tests/LozefMessageCatalogService.IntegrationTests/ReconnectionTests.cs` (simulate network drop → polling stops → banner shown → reconnect GET immediate → no new POST → contact count unchanged)

**Checkpoint**: US3 functional — simulator distinguishes states correctly, idempotent replay works, failures/retries tracked, terminal failures explicit, reconnection safe

---

## Phase 6: Polish & Cross-Cutting Concerns

**Purpose**: Improvements affecting multiple user stories

- [ ] T059 [P] Add OTel structured logging (JSON, IncludeScopes, traceId/spanId/contactId/operationId/eventId optional, template messages without free content interpolation, SafeReasonCode allowlist, filter before sink) in `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Logging/StructuredLoggingSetup.cs`
- [ ] T060 [P] Add privacy validation test in `tests/LozefMessageCatalogService.IntegrationTests/PrivacyValidationTests.cs` (inject synthetic markers CPF/password/token → zero occurrences in Jaeger/logs/metrics; protocol not in metric labels; cross-identity access → 404)
- [ ] T061 [P] Add observational unavailability test in `tests/LozefMessageCatalogService.IntegrationTests/ObservabilityUnavailableTests.cs` (stop Collector/Jaeger → 10 contacts processed → operational API works → telemetry evidenceStatus unavailable/partial)
- [ ] T062 [P] Update `scripts/start-chat-demo.ps1` (overlay up, health wait, catalog seed, WebAPI+Workers start, print URLs/tokens; uses external `*.env.demo` excluded from git)
- [ ] T063 [P] Update `scripts/stop-chat-demo.ps1` (teardown overlay, clean demo volumes, remove Jaeger traces)
- [ ] T064 [P] Create `scripts/validate-chat-observability.ps1` (automated S1–S9 except UI, prints PASS/FAIL)
- [ ] T065 [P] Validate lockfiles with `dotnet restore --locked-mode` in CI; ensure OTel package versions stable and compatible
- [ ] T066 [P] Run quickstart.md validation matrix: build, unit tests, contract tests, integration tests (real infra), browser manual (5 demo users, 30 contacts, 20 adverse), privacy (SC-005), telemetry unavailable (SC-007), lockfiles
- [ ] T067 [P] Documentation updates: update README with chat observability feature, update `docs/` diagrams if applicable, ensure spec/plan/quickstart cross-references accurate

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: No dependencies — can start immediately
- **Foundational (Phase 2)**: Depends on Setup completion — BLOCKS all user stories
- **User Stories (Phase 3–5)**: All depend on Foundational phase completion
  - US1 (P1) can start after Foundational — no dependencies on other stories
  - US2 (P2) can start after Foundational — may integrate with US1 components but independently testable
  - US3 (P3) can start after Foundational — may integrate with US1/US2 but independently testable
- **Polish (Phase 6)**: Depends on all desired user stories being complete

### User Story Dependencies

- **US1 (P1)**: After Foundational — standalone MVP
- **US2 (P2)**: After Foundational — uses operational query from Foundational; observation endpoint needs US1's receive/classify flow
- **US3 (P3)**: After Foundational — uses idempotency from US1, failure tracking from US2

### Within Each User Story

- Tests (if included) MUST be written and FAIL before implementation
- Models/entities before services
- Services before endpoints
- Core implementation before integration
- Story complete before moving to next priority

### Parallel Opportunities

- All Setup tasks marked [P] can run in parallel
- All Foundational tasks marked [P] can run in parallel (within Phase 2)
- Once Foundational phase completes, all user stories can start in parallel (if team capacity allows)
- All tests for a user story marked [P] can run in parallel
- Models within a story marked [P] can run in parallel
- Different user stories can be worked on in parallel by different team members

---

## Parallel Example: User Story 1

```bash
# Launch all US1 tests together (if tests requested):
Task: "Integration test for simulator context endpoint in tests/LozefMessageCatalogService.ContractTests/SimulatorContextTests.cs"
Task: "Integration test for contact send idempotency in tests/LozefMessageCatalogService.IntegrationTests/ReceiveContactIdempotencyTests.cs"

# Launch US1 UI files together:
Task: "Create simulator static HTML page at src/adapters/LozefMessageCatalogService.Adapter.WebAPI/wwwroot/simulator/index.html"
Task: "Create simulator JavaScript module at src/adapters/LozefMessageCatalogService.Adapter.WebAPI/wwwroot/simulator/simulator.js"
Task: "Create simulator CSS at src/adapters/LozefMessageCatalogService.Adapter.WebAPI/wwwroot/simulator/simulator.css"

# Launch US1 backend entities together:
Task: "Add OperationalOccurrence entity at src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/Entities/OperationalOccurrence.cs"
Task: "Add ProcessingAttempt entity at src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/Entities/ProcessingAttempt.cs"
```

---

## Implementation Strategy

### MVP First (User Story 1 Only)

1. Complete Phase 1: Setup (OTel packages, Collector/Jaeger compose, static assets dir)
2. Complete Phase 2: Foundational (OperationalOccurrence, ProcessingAttempt, OperationalPolicy, OTel config, repositories, sanitization)
3. Complete Phase 3: User Story 1 (simulator UI, context endpoint, ReceiveContact with initial operation, observation endpoint, real AI provider enforcement, classification fixes)
4. **STOP and VALIDATE**: Run S1–S3 from quickstart.md manually/automated
5. Demo if ready

### Incremental Delivery

1. Complete Setup + Foundational → Foundation ready
2. Add User Story 1 → Test independently → Demo (MVP!)
3. Add User Story 2 → Test independently → Demo
4. Add User Story 3 → Test independently → Demo
5. Each story adds value without breaking previous stories

### Parallel Team Strategy

With multiple developers:

1. Team completes Setup + Foundational together
2. Once Foundational is done:
   - Developer A: User Story 1 (simulator UI + receive/classify flow)
   - Developer B: User Story 2 (operational query, indicators, OTel spans/metrics, scheduler alignment)
   - Developer C: User Story 3 (failure states, idempotency, reconnection)
3. Stories complete and integrate independently
4. Polish phase shared

---

## Notes

- [P] tasks = different files, no dependencies
- [Story] label maps task to specific user story for traceability
- Each user story should be independently completable and testable
- Verify tests fail before implementing
- Commit after each task or logical group
- Stop at any checkpoint to validate story independently
- Avoid: vague tasks, same file conflicts, cross-story dependencies that break independence
- OpenTelemetry is mandatory constraint (constitution v1.0.0, FR-015) — not optional
- Real AI provider required for demo — no fixture fallback
- Operational truth in PostgreSQL — not spans/metrics
- Privacy: allowlist sanitization before any sink — zero tolerance for sensitive data in telemetry