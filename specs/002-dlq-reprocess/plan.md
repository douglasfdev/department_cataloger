# Implementation Plan: Sistema Inteligente de Reprocessamento de DLQ

**Branch**: `002-dlq-reprocess` | **Date**: 2026-11-24 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/002-dlq-reprocess/spec.md`

## Summary

Implementar um BackgroundService (`DlqReprocessWorker`) que periodicamente move mensagens da Dead Letter Queue (`catalog.dlq`) de volta para suas filas originais (`catalog.classify`, `catalog.dispatch`, `catalog.failures`) de forma controlada por batch configurável via tabela no PostgreSQL. O sistema deve garantir atomicidade (transação única: ler DLQ + publicar fila original + remover da DLQ), idempotência, lock distribuído para múltiplas instâncias, observabilidade (métricas Prometheus + structured logs) e configuração dinâmica sem restart.

## Technical Context

**Language/Version**: C# / .NET 10, `net10.0` existente; nullable habilitado.

**Primary Dependencies**: 
- ASP.NET Core 10 (BackgroundService, IHostedService)
- EF Core 10 + Npgsql (PostgreSQL 17) para configuração, lease e auditoria
- WolverineFx 6.65+ / WolverineFx.RabbitMQ (já configurado no feature 001) para publicação nas filas originais
- RabbitMQ.Client (acesso direto para consumir da DLQ via basic.get ou consumer)
- Polly 8 para retry/circuit breaker nas operações RabbitMQ
- OpenTelemetry / Prometheus (métricas)
- Microsoft.Extensions.Logging (structured logging JSON)

**Storage**: 
- PostgreSQL 17: tabelas `dlq_reprocess_config` (singleton), `dlq_reprocess_lease` (concorrência), `dlq_reprocess_audit_log` (auditoria)
- RabbitMQ 4: filas quorum existentes (`catalog.classify`, `catalog.dispatch`, `catalog.failures`, `catalog.dlq`, `catalog.unroutable`)

**Testing**: xUnit, Testcontainers (PostgreSQL, RabbitMQ), testes de contrato e integração; validação de atomicidade, lock distribuído, métricas e configuração dinâmica.

**Target Platform**: containers Linux; desenvolvimento Windows/PowerShell com Docker e SDK .NET 10.

**Project Type**: Backend .NET 10 (workers/BackgroundServices), hospedado no mesmo processo da API (via `App:RunWorkers: true`) ou separável por configuração. Integra-se à arquitetura hexagonal existente (projetos Core.Application, Core.Domain, Adapter.Infrastructure, Adapter.WebAPI, Adapter.Workers).

**Performance Goals**: 
- SC-001: 1000 mensagens na DLQ, batch_size=50, polling_interval=30s → reprocessa todas em ~10 min
- SC-002: Zero duplicatas com 2 instâncias simultâneas
- SC-003: Configuração dinâmica reflete em ≤ polling_interval sem restart
- SC-004: Rollback atômico em falha transitória RabbitMQ
- SC-005/006: Métricas e logs estruturados corretos

**Constraints**: 
- Batch size: 1-1000 (validado, default 50)
- Polling interval: 10-3600s (default 30s)
- Min age: 0-10080 min (0=sem filtro, default 0)
- Original queues filter: array JSONB ou null=todas
- Habilitado via flag `enabled` (default false por segurança)
- Não modificar mensagens originais; preservar headers e `x-death` incrementado
- Lock distribuído via PostgreSQL advisory lock (`pg_try_advisory_xact_lock`) ou tabela lease

**Scale/Scope**: 
- Organização única, filas existentes do feature 001
- Mensagens na DLQ têm header `x-death` padrão RabbitMQ
- Worker roda como BackgroundService registrado no DI
- Configuração via EF Core migration + tabela singleton

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

A constituição existente (`.specify/memory/constitution.md`) é um template não ratificado. Não se inventam princípios. Ratificação recomendada antes da implementação.

| Gate derivado dos requisitos explícitos | Antes da pesquisa | Após desenho |
|---|---|---|
| PostgreSQL para configuração/estado; RabbitMQ para mensageria | PASS: responsabilidades separadas | PASS: config no PG, mensagens no RMQ |
| Atomicidade dual-write (ler DLQ + publicar + remover) | PASS: exigir transação única | PASS: RabbitMQ TX ou publisher confirms + compensação |
| Wolverine/RabbitMQ, configurações externas | PASS: integração por adapter | PASS: topologia e política já contratadas no feature 001 |
| Hexagonal e dependências para dentro | PASS: preservar projetos | PASS: ports/adapters delimitados |
| Idempotência e recuperação limitada | PASS: lease + batch atômico | PASS: lease PG, batch único por transação |
| Observabilidade obrigatória | PASS: métricas + logs estruturados | PASS: Prometheus + JSON logs |
| Configuração dinâmica sem restart | PASS: polling de tabela PG | PASS: BackgroundService com timer configurável |

Nenhuma violação injustificada. Gates de release exigem build, prova de falhas, homologação e métricas reais.

## Project Structure

### Documentation (this feature)

```text
specs/002-dlq-reprocess/
├── plan.md              # This file
├── research.md          # Phase 0 output
├── data-model.md        # Phase 1 output
├── quickstart.md        # Phase 1 output
├── contracts/           # Phase 1 output
│   ├── configuration.md
│   └── metrics.md
└── tasks.md             # Phase 2 output (NOT created by this command)
```

### Source Code (repository root - existing hexagonal structure)

```text
src/
├── core/
│   ├── LozefMessageCatalogService.Core.Application/
│   │   ├── Ports/           # IDlqReprocessConfigPort, IDlqReprocessWorkerPort
│   │   ├── UseCases/        # ReprocessDlqBatchUseCase
│   │   └── Policies/        # DlqReprocessPolicy
│   ├── LozefMessageCatalogService.Core.Domain/
│   │   ├── Entities/        # DlqReprocessConfig, DlqReprocessLease, DlqReprocessAuditLog
│   │   └── Events/          # DlqReprocessBatchStarted, DlqReprocessBatchCompleted
│   └── LozefMessageCatalogService.Core.Utils/
│       └── Extensions/      # RabbitMQ message helpers
├── adapters/
│   ├── LozefMesageCatalogService.Adapter.Infrastructure/
│   │   ├── Configuration/   # DlqReprocessOptions (binding appsettings)
│   │   ├── PostgreSQL/
│   │   │   ├── Migrations/  # Create dlq_reprocess_* tables
│   │   │   ├── Repositories/ # DlqReprocessConfigRepository, DlqReprocessLeaseRepository, DlqReprocessAuditRepository
│   │   │   └── DlqReprocessDbContext.cs
│   │   ├── Messaging/
│   │   │   ├── DlqReprocessWorker.cs          # BackgroundService principal
│   │   │   ├── DlqMessageReader.cs            # Lê da DLQ via RabbitMQ.Client
│   │   │   ├── DlqMessageRepublisher.cs       # Republica nas filas originais via Wolverine
│   │   │   └── DlqReprocessMetrics.cs         # Prometheus metrics
│   │   └── DependencyInjection.cs             # Registra worker, repos, metrics
│   ├── LozefMessageCatalogService.Adapter.WebAPI/
│   │   └── (sem mudanças - worker roda via DI)
│   └── LozefMessageCatalogService.Adapter.Workers/
│       └── (pode hospedar worker separado se configurado)
└── tools/
    └── CatalogSeed/        # (sem mudanças)
```

**Structure Decision**: Segue arquitetura hexagonal existente. Novos ports no Core.Application, entidades no Core.Domain, adapters no Infrastructure (PostgreSQL repositories, RabbitMQ reader/republisher, BackgroundService). Métricas no Infrastructure.Messaging. Registrado no DependencyInjection.cs do Infrastructure.

## Complexity Tracking

> **Fill ONLY if Constitution Check has violations that must be justified**

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| Novo BackgroundService no Infrastructure | Worker de infraestrutura, não caso de uso de negócio | Colocar no Core.Application violaria hexagon (infra não deve estar no core) |
| Acesso direto RabbitMQ.Client para consumir DLQ | Wolverine não expõe API para basic.get/consumer manual da DLQ | Usar apenas Wolverine limitaria controle fino de batch e lock |
| Tabela de lease/concorrência no PG | Lock distribuído simples e confiável sem Redis/ZooKeeper | Advisory lock é mais leve mas lease tabela dá visibilidade e auditoria |

## Phase 0: Research Tasks

### Unknowns to Resolve

1. **RabbitMQ DLQ consumption pattern**: Melhor abordagem para ler batch da DLQ — `basic.get` em loop vs consumer com `prefetch` + ack manual. Wolverine usa consumers internos; precisamos acesso direto ao canal para controle de batch atômico.

2. **Atomicidade publicação + remoção DLQ**: Duas operações RabbitMQ (publish em fila original + ack/remove da DLQ). Opções: 
   - RabbitMQ transactions (txSelect/txCommit) — deprecated em quorum queues
   - Publisher confirms + manual ack da DLQ — risco de dup se ack falhar após publish
   - Transação única via Wolverine outbox + DLQ consumer custom — complexo
   - **Decisão preliminar**: Publisher confirms (waitForConfirms) + ack manual da DLQ em try/catch; se publish falha, nack/requeue na DLQ; se ack falha após publish sucesso, log warning e aceita dup (idempotência por message_id no consumer original).

3. **Lock distribuído**: PostgreSQL advisory lock (`pg_try_advisory_xact_lock`) vs tabela `dlq_reprocess_lease` com expiração. Advisory lock é mais simples e atômico com transação; lease tabela dá observabilidade. **Decisão preliminar**: Advisory lock para simplicidade + leveza; lease tabela apenas para auditoria/visibilidade.

4. **Métricas Prometheus no Wolverine**: Wolverine já expõe métricas próprias. Adicionar métricas customizadas via `IMeterFactory` / `Metrics.NET` / `prometheus-net`. Integrar com `AddOpenTelemetry()` existente.

5. **Configuração dinâmica polling**: BackgroundService com `PeriodicTimer` ou `Timer` que lê config a cada iteração. Intervalos curtos (10s) vs longos (300s) — balancear latência de config vs carga no PG.

### Research Tasks Dispatched

- Task 1: "Research RabbitMQ DLQ batch consumption patterns with .NET RabbitMQ.Client for quorum queues"
- Task 2: "Research atomic publish + ack patterns for RabbitMQ message reprocessing (publisher confirms vs transactions)"
- Task 3: "Research PostgreSQL advisory locks vs lease tables for distributed locking in .NET BackgroundServices"
- Task 4: "Research Prometheus metrics integration in .NET 10 with WolverineFx and OpenTelemetry"
- Task 5: "Research dynamic configuration polling patterns for BackgroundServices in .NET"

## Phase 1: Design & Contracts (Outputs)

### data-model.md
- Entidades: `DlqReprocessConfig` (singleton), `DlqReprocessLease` (concorrência), `DlqReprocessAuditLog` (auditoria)
- Relacionamentos: Config 1:1, Lease 1:1 ativo, AuditLog N por batch
- Validações: batch_size 1-1000, polling_interval 10-3600, min_age 0-10080
- Migração EF Core: criar tabelas, índices, constraint singleton (unique id=1)

### contracts/configuration.md
- Tabela `dlq_reprocess_config` schema completo
- Valores default e ranges
- Exemplo SQL para habilitar/ajustar

### contracts/metrics.md
- Lista de métricas Prometheus expostas: names, labels, types
- Exemplos de queries úteis (Grafana)

### quickstart.md
- Como habilitar: `INSERT INTO dlq_reprocess_config (enabled, batch_size) VALUES (true, 50);`
- Como monitorar: métricas Prometheus + logs JSON
- Como testar local: Docker compose + injetar mensagens na DLQ + acionar worker
- Troubleshooting comum: lock não liberado, mensagens não movidas, config não recarregada

## Gates

- [ ] Phase 0 research.md complete (all NEEDS CLARIFICATION resolved)
- [ ] Phase 1 data-model.md, contracts/, quickstart.md complete
- [ ] Constitution Check re-verified post-design
- [ ] Ready for Phase 2 (tasks.md generation)