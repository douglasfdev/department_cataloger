---
description: "Tarefas executáveis para catalogação e encaminhamento de mensagens"
---

# Tasks: Catalogação e encaminhamento de mensagens de clientes

**Input**: Documentos em `specs/001-catalogar-mensagens/`.

**Prerequisites**: `plan.md`, `spec.md`, `research.md`, `data-model.md`, `contracts/http-api.md`, `contracts/events.md`, `contracts/configuration.md`, `contracts/ai-tool.schema.json` e `quickstart.md`.

**Tests**: xUnit, Testcontainers para PostgreSQL/MongoDB/RabbitMQ, WebApplicationFactory para endpoints. Testes organizados em três projetos: `LozefMessageCatalogService.UnitTests` (domínio, policies, use cases, builders), `LozefMessageCatalogService.IntegrationTests` (adapters, workers, handlers, endpoints HTTP com containers reais), `LozefMessageCatalogService.ContractTests` (schemas OpenAPI, eventos, tool IA, configuração). Fixture de IA determinística para testes; adapter real testado com mock server. Fault injection nas janelas do plano. Cobertura alvo: ≥80% Domain/Application, ≥70% Infrastructure, 100% contratos públicos.

**Organization**: Setup → fundamentos → US1 (P1) → US2 e US3 (P2) → acabamento. US2 e US3 são verificáveis com dados preparados, mas dependem dos modelos e do pipeline implementados na US1; não prometer independência de código inexistente.

## Format: `[ID] [P?] [Story] Description`

Cada linha executável começa com checkbox e ID sequencial. `[P]` significa independente das outras tarefas do mesmo grupo de execução indicado abaixo, após seus pré-requisitos. Não autoriza antecipar fases. `[US1]`, `[US2]`, `[US3]` aparecem somente nas fases das histórias. Todos os caminhos são relativos à raiz do repositório.

## Path Conventions

Preservar .NET 10 e projetos existentes. A grafia `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure` é intencional: corresponde ao diretório atual. Domain não referencia infraestrutura; Application depende de Domain; Infrastructure implementa ports; WebAPI compõe. Não renomear/remover trabalho existente sem inspeção. PostgreSQL guarda negócio e staging/spool técnicos; MongoDB guarda eventos/outbox. Não implementar event sourcing ou transação distribuída. Esta lista cobre somente o backend .NET 10. O frontend confirmado será Nuxt com Node.js, integrado à API .NET, e terá tarefas específicas; não usar npm/Node.js para executar o backend.

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: Preparar solução, dependências e ambiente reproduzível.

- [X] T001 Inspecionar projetos e referências em `LozefMessageCatalogService.sln`, corrigir somente entradas inválidas verificadas e conectar os projetos existentes no sentido Domain ← Application ← Infrastructure ← WebAPI, preservando alterações do usuário e a grafia atual do adapter.
- [X] T002 Fixar SDK .NET 10 em `global.json`, pacotes estáveis compatíveis em `Directory.Packages.props` e dotnet-ef em `.config/dotnet-tools.json`; ajustar PackageReference dos projetos de `LozefMessageCatalogService.sln` para EF Core/Npgsql, Wolverine/RabbitMQ/EF Core/PostgreSQL, MongoDB.Driver, Polly, JWT e OpenTelemetry; habilitar lockfiles e registrar restore/build e versões em `specs/001-catalogar-mensagens/validation/dependencies.md` (depende de T001).
- [ ] T003 [P] Criar `deploy/compose.yml` com PostgreSQL 17, MongoDB 8 replica set inicializado e RabbitMQ 4 management, imagens fixadas por patch/digest, volumes persistentes, healthchecks reais e portas locais; obter credenciais do ambiente sem incluir segredos versionados.
- [ ] T004 [P] Criar `deploy/development.env.example` e `docs/development-identity.md` com variáveis exigidas por contracts/configuration.md e instruções para emissor JWT de desenvolvimento confiável, clientes/atendentes/operadores e tokens de escopo; não adicionar bypass de autenticação nem valores secretos.
- [ ] T005 [P] Configurar formatação, nullable e analisadores coerentes com os projetos em `.editorconfig` e `Directory.Build.props`, sem introduzir dependência de infraestrutura no Core.Utils ou no domínio.

**Checkpoint**: Restore/build executáveis, compose saudável e procedimento de identidade reproduzível. T003–T005 podem ocorrer juntos após T002.

### Test Infrastructure (Phase 1 extension)

- [X] T005a [P] Criar projetos de teste em `tests/LozefMessageCatalogService.UnitTests/`, `tests/LozefMessageCatalogService.IntegrationTests/`, `tests/LozefMessageCatalogService.ContractTests/` referenciando a solução; configurar xUnit, Testcontainers, Microsoft.AspNetCore.Mvc.Testing, WireMock.Net, FluentAssertions e coverlet; adicionar ao `LozefMessageCatalogService.sln` e validar `dotnet test` vazio passa (depende de T001–T002).
- [ ] T005b [P] Implementar fixtures compartilhadas em `tests/LozefMessageCatalogService.IntegrationTests/Fixtures/`: `PostgreSqlFixture`, `MongoDbFixture`, `RabbitMqFixture` com Testcontainers (imagens fixadas por digest), inicialização de schema/collections/indices, limpeza entre testes; `JwtTestTokenFactory` para emitir tokens com claims customer_id, roles, department_ids; `WebAppFactory` customizado com autenticação de teste e substituição de `IMessageClassifier` por fixture determinística (depende de T005a).
- [ ] T005c [P] Configurar `Directory.Build.props` e `.runsettings` para cobertura, exclusões de infraestrutura de teste, parallelização por assembly e coleta de código de cobertura; integrar no pipeline futuro (depende de T005a).

**Checkpoint**: Três projetos de teste compilam, fixtures sobem containers e emitem tokens válidos, `dotnet test` executa sem falhas de infraestrutura.

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: Contratos internos e infraestrutura transversal. Nenhuma implementação de história inicia antes deste checkpoint.

- [X] T006 Definir valores compartilhados UUID/UTC, versão bigint, enums e resultados tipados em `src/core/LozefMessageCatalogService.Core.Domain/Common/DomainPrimitives.cs` e interfaces IClock, IUnitOfWork, IOperationalPolicy e identidade autenticada em `src/core/LozefMessageCatalogService.Core.Application/Ports/SharedPorts.cs`; usar contagem Unicode scalar values, não bytes, e nenhuma referência a SDK de banco/transporte.
- [X] T007 [P] Implementar options e ValidateOnStart em `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Configuration/CatalogOptions.cs` e defaults em `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/appsettings.json`, cobrindo todas as chaves de contracts/configuration.md; rejeitar limites inválidos, rotas ausentes, secrets ausentes, Fixture em produção e confirmações/tracking desabilitados; armazenar snapshot/version da política.
- [X] T008 [P] Implementar validação JWT issuer/audience/signature e interpretação confiável de customer_id, roles, department_ids em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Security/IdentityAdapter.cs`; definir operador global para pendências sem destino, autorização por recurso e distinção 401/403/404 sem revelar existência fora do escopo.
- [X] T009 [P] Implementar ProblemDetails, limite de corpo 64 KiB, serialização UTC/enums, rejeição de campos extras e correlação em `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Endpoints/ApiConventions.cs`, conforme contracts/http-api.md; não expor stack trace, tokens ou conteúdo sensível em erros.
- [X] T010 Criar DbContext, unidade de trabalho transacional e factory de migrations em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/CatalogDbContext.cs` e `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/CatalogUnitOfWork.cs`; habilitar Npgsql, concorrência otimista e integração EF Core/outbox Wolverine suportada pela versão fixada, sem transação distribuída (depende de T006–T007).
- [ ] T011 Configurar Wolverine/RabbitMQ em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Messaging/WolverineConfiguration.cs`: spool PostgreSQL técnico, filas quorum persistentes, exchanges/bindings/DLX/alternate exchange de contracts/events.md e publisher confirmations + tracking, todos por options; manter retry de operação sob autoridade da aplicação e validar topologia sem recriação destrutiva (depende de T007 e T010).
- [X] T012 Registrar composição, JWT, options, middleware, workers habilitáveis e OpenAPI Development em `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Program.cs`; substituir o endpoint de exemplo apenas após verificar que continua sendo scaffold; implementar `/health/live` e `/health/ready` em `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Endpoints/HealthEndpoints.cs`, separando prontidão de API/worker e sem diagnosticar credenciais publicamente (depende de T007–T011).

**Checkpoint**: Configuração inválida bloqueia startup, usuário sem token não acessa rotas protegidas, solução compila, topologia é verificada. T007–T009 são paralelizáveis após T006; T010–T012 seguem sequência. A prova de atomicidade real do enqueue integra T024 e bloqueia liberação da US1.

## Phase 3: User Story 1 - Catalogar e encaminhar um contato (Priority: P1) — MVP

**Goal**: Mensagem aceita de forma durável, classificada por tool e disponibilizada uma única vez no departamento, com protocolo e recuperação básica.

**Independent Test**: Com financeiro ativo e identidade de cliente/atendente, enviar cobrança duplicada; verificar 202, classificação high/financeiro, timestamp de recebimento e um WorkItem. Repetir envio idêntico → mesmo protocolo; divergente →409; entrada inválida →422; ambiguidade/destino inválido →pendingReview. Interromper Mongo/broker/processo e verificar recuperação sem perda de contato aceito. Não depende de listagem avançada ou ações manuais de US2/US3.

### Implementation for User Story 1

- [X] T013 [P] [US1] Implementar Contact e classificação em `src/core/LozefMessageCatalogService.Core.Domain/Contacts/Contact.cs` com as constraints literais: "customerId obrigatório", "channel obrigatório até 50 caracteres", "sourceMessageId obrigatório até 200", "content obrigatório", "contentHash SHA-256 UTF-8 sem normalização de conteúdo", "expiresAt=receivedAt+90 dias", "categoryCode, priority, subject, classifiedAt, classificationSource e departmentId nullable antes de classificação", "texto de 1 a 10.000 caracteres", "rejeitando texto composto apenas por espaços", "prioridade entre baixa, normal, alta e urgente" (low/normal/high/urgent) e "assunto de 1 a 200 caracteres não vazio após remoção de espaços externos"; UUID PK, versão bigint, categoryCode FK Category, departmentId FK Department, conteúdo preservado, assunto trimado e receivedAt sempre do servidor; implementar transições de data-model.md, forwarded terminal.
- [X] T014 [P] [US1] Implementar Department e Category em `src/core/LozefMessageCatalogService.Core.Domain/Departments/Department.cs` e `src/core/LozefMessageCatalogService.Core.Domain/Departments/Category.cs` com "code unique até 50", "name até 120 obrigatório", active bool/version para Department e "code PK até 50", "name até 120", "description até 1000", enabled bool, "departmentId FK obrigatório" para Category; aplicar "Cada categoria habilitada DEVE estar associada a exatamente um departamento responsável ativo."
- [X] T015 [P] [US1] Implementar entidades e invariantes de entrega em `src/core/LozefMessageCatalogService.Core.Domain/Departments/Dispatch.cs` e `src/core/LozefMessageCatalogService.Core.Domain/Departments/DepartmentWorkItem.cs`: Dispatch com "contactId FK unique", "status pending/confirmed/review/failed", "confirmedAt nullable", expectedContactVersion; WorkItem com "dispatchId unique FK", "contactId unique FK", departmentId FK e availableAt; impedir confirmação duplicada e transferência de contato já forwarded.
- [X] T016 [P] [US1] Modelar operação durável em `src/core/LozefMessageCatalogService.Core.Domain/Contacts/ProcessingOperation.cs` com "stage classify/dispatch", "status pending/running/completed/suspended/failed", generation, attemptCount, nextAttemptAt, startedAt/deadlineAt, leaseOwner/leaseUntil, fencingToken bigint, lastErrorCode/sanitizedReason e policyVersion; exigir "Unique(contactId,stage,generation)" e "somente uma geração ativa por etapa (índice parcial)"; escrita final exige geração, fencingToken e versão válidos.
- [X] T017 [P] [US1] Criar envelope imutável e Builder em `src/core/LozefMessageCatalogService.Core.Domain/Events/CatalogEvent.cs` e `src/core/LozefMessageCatalogService.Core.Application/Events/CatalogEventBuilder.cs`: eventId/contactId/correlationId UUID, "schemaVersion=1", "causationId nullable", sequence bigint >=1, occurredAt UTC, payload mínimo e tipos/payloads de contracts/events.md; sem texto integral/segredo, identidade estável e sequence monotônica por contato, não por relógio.
- [X] T018 [US1] Definir ports tipados IContactRepository, IMessageClassifier, IDepartmentInbox, IEventHandoffStore, IMongoEventOutbox e ITransportOutbox em `src/core/LozefMessageCatalogService.Core.Application/Ports/CatalogPorts.cs`, usando entidades T013–T017 e resultados Classified/NeedsReview; explicitar commit negócio+handoff, enqueue+recibo, claim/lease e operações de comparação de versão, sem tipos de EF/Mongo/Wolverine nas assinaturas.

### Unit Tests — Domain & Application (US1)

- [ ] T018a [P] [US1] Testes de unidade para `Contact` em `tests/LozefMessageCatalogService.UnitTests/Domain/Contacts/ContactTests.cs`: validação de constraints (customerId obrigatório, channel ≤50, sourceMessageId ≤200, content 1–10.000 não apenas espaços, contentHash SHA-256 UTF-8, expiresAt=receivedAt+90d, categoryCode/priority/subject/classifiedAt/departmentId nullable antes de classificação, prioridade em {low,normal,high,urgent}, assunto 1–200 trimado, receivedAt do servidor, transições de estado e forwarded terminal); usar apenas Domain, sem mocks (depende de T013).
- [ ] T018b [P] [US1] Testes de unidade para `Department` e `Category` em `tests/LozefMessageCatalogService.UnitTests/Domain/Departments/`: code unique ≤50, name ≤120 obrigatório, active/version, Category code PK ≤50, description ≤1000, enabled, departmentId FK obrigatório, regra "categoria habilitada → exatamente um departamento ativo responsável" (depende de T014).
- [ ] T018c [P] [US1] Testes de unidade para `Dispatch` e `DepartmentWorkItem` em `tests/LozefMessageCatalogService.UnitTests/Domain/Departments/`: contactId FK unique, status pending/confirmed/review/failed, confirmedAt nullable, expectedContactVersion, dispatchId unique FK, availableAt, impedir confirmação duplicada e transferência de contato já forwarded (depende de T015).
- [ ] T018d [P] [US1] Testes de unidade para `ProcessingOperation` em `tests/LozefMessageCatalogService.UnitTests/Domain/Contacts/`: stage classify/dispatch, status pending/running/completed/suspended/failed, generation, attemptCount, nextAttemptAt, startedAt/deadlineAt, leaseOwner/leaseUntil, fencingToken, lastErrorCode/sanitizedReason, policyVersion, Unique(contactId,stage,generation), índice parcial geração ativa, escrita final exige geração/fencingToken/versão válidos (depende de T016).
- [ ] T018e [P] [US1] Testes de unidade para `CatalogEvent` e `CatalogEventBuilder` em `tests/LozefMessageCatalogService.UnitTests/Application/Events/`: eventId/contactId/correlationId UUID, schemaVersion=1, causationId nullable, sequence ≥1 monotônico por contato, occurredAt UTC, payload mínimo, tipos de contracts/events.md, sem texto/segredo (depende de T017).
- [ ] T018f [P] [US1] Testes de unidade para `AutomaticClassificationPolicy` e `ClassifyContact` em `tests/LozefMessageCatalogService.UnitTests/Application/Policies/` e `tests/LozefMessageCatalogService.UnitTests/Application/UseCases/`: aplicação de resultado com lease/geração/versão válidos, anexação de receivedAt e destino do catálogo, commit classificação+Dispatch+eventos ou pendingReview+motivo, resultado tardio não sobrescreve estado novo; usar `FixtureMessageClassifier` injetada (depende de T018, T028).
- [ ] T018g [P] [US1] Testes de unidade para `ReceiveContact` em `tests/LozefMessageCatalogService.UnitTests/Application/UseCases/`: identidade confiável, validação antes do aceite, Contact+ContactReceived/handoff em um commit, repetição idêntica retorna protocolo/estado atual, divergente produz conflito; injetar ports fake em memória (depende de T022).
- [ ] T018h [P] [US1] Testes de unidade para `ResilientMessageClassifier` (Decorator) em `tests/LozefMessageCatalogService.UnitTests/Infrastructure/AI/`: timeout 15s, concorrência 4, circuit breaker janela 30s/mín 10/falhas ≥50%/abertura 30s/half-open 1 sonda, telemetria sem conteúdo, falhas 408/429/5xx/rede transitórias vs 400/401/403 permanentes, Retry-After limitado pelo prazo, sem retries SDK/HTTP extras; injetar `IMessageClassifier` fake que falha/sucede sob controle (depende de T027).
- [X] T019 [US1] Implementar mappings e migration inicial em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/Configurations/CatalogMappings.cs` e `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/Migrations/InitialCatalog.cs`, incluindo entidades T013–T016 e EventHandoff com "eventId UUID PK", "schemaVersion=1", "causationId nullable", "deliveryRoute nullable", "status pending/transferred/suspended", "Unique(contactId,sequence)"; criar "Unique(customerId,channel,sourceMessageId)", FKs, limites/enum/nullability dos modelos, índices de leitura de data-model.md, recibo "eventId PK" com payloadHash/handedOffAt e inbox "(consumerName,eventId) PK"; manter schema Wolverine gerenciado pela biblioteca (depende de T018).
- [X] T020 [US1] Implementar adapter de persistência em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/ContactRepository.cs` com captura de corrida unique, comparação de hash E conteúdo, locks/controle de versão, contador de sequência no agregado e gravação de handoff na mesma transação; recibo do consumidor participa do commit do efeito; nunca manter transação aberta durante rede (depende de T019).
- [X] T021 [P] [US1] Implementar coleção/índices e upsert insert-only em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/MongoDB/MongoEventOutbox.cs`: "_id=eventId", "status:notRequired|pending|leased|handedOff|suspended", "unique(contactId,sequence)", índices (contactId,occurredAt,sequence), (delivery.status,delivery.nextAttemptAt), (delivery.leaseUntil), WriteConcern majority; evento/payload imutáveis, divergência de hash isolada, lease compare-and-set e nunca reinicializar handedOff para pending (depende de T018).
- [X] T022 [P] [US1] Implementar caso de uso de aceite em `src/core/LozefMessageCatalogService.Core.Application/UseCases/ReceiveContact.cs`: identidade confiável, validação antes do aceite, Contact+ContactReceived/handoff em um commit, 202 somente após commit, repetição idêntica retorna protocolo/estado atual e divergente produz conflito; indisponibilidade Mongo/Rabbit não impede aceite durável PostgreSQL (depende de T018 e T020).
- [X] T023 [US1] Implementar `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Workers/EventHandoffRelay.cs`: lotes 100 com SKIP LOCKED e lease 30 s, poll 1 s, upsert Mongo majority antes de transferred, retomada de lease vencido, até10 tentativas/ciclo com backoff2–60 s e suspended/alerta, hash divergente isolado; transferidos removíveis após24 h, pendentes nunca por TTL cego (depende de T020–T021).
- [X] T024 [US1] Implementar `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Workers/MongoOutboxDispatcher.cs` e `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Messaging/TransportOutbox.cs`: claim Mongo, recibo técnico+enqueue Wolverine na mesma transação PostgreSQL, handedOff somente após commit, repetição por eventId/hash; provar rollback e restart entre commits/confirm em ambiente local e registrar evidência real em `specs/001-catalogar-mensagens/validation/transport-atomicity.md`; bloquear checkpoint se a versão instalada não suportar atomicidade, confirms ou tracking (depende de T011, T019 e T021).
- [X] T025 [P] [US1] Implementar adapter IA em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/AI/OpenAiCompatibleMessageClassifier.cs` com HttpClient tipado, catalog_message única/forçada, strict=true, parallel_tool_calls=false, enum dinâmico de categorias ativas+null e validação de contracts/ai-tool.schema.json; rejeitar nome/quantidade inesperada de tool, JSON inválido, campos extras, enum inválido, recusa e truncamento; needsReview=false exige categoria não nula; não aceitar dataTime ou destino da IA, não executar instruções do texto nem acessar URLs fornecidas pelo cliente (depende de T018).
- [X] T026 [P] [US1] Implementar Factory de seleção e fixture determinística em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/AI/ClassifierFactory.cs` e `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/AI/FixtureMessageClassifier.cs`, com cenários cobrança duplicada→financeiro/high, ambíguo, 429, timeout e schema inválido; fixture sem rede/credencial, proibida em produção (depende de T018).
- [X] T027 [US1] Implementar Decorator em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/AI/ResilientMessageClassifier.cs`: timeout15 s, concorrência4, circuito janela30 s/mínimo10/falhas>=50%/abertura30 s/uma sonda half-open, telemetria sem conteúdo; sem retries SDK/HTTP extras, falhas408/429/5xx/rede transitórias e 400/401/403 permanentes, Retry-After limitado pelo prazo (depende de T025–T026).
- [X] T028 [US1] Implementar política Strategy e caso de classificação em `src/core/LozefMessageCatalogService.Core.Application/Policies/AutomaticClassificationPolicy.cs` e `src/core/LozefMessageCatalogService.Core.Application/UseCases/ClassifyContact.cs`, aplicando resultado somente com lease/geração/versão válidos, anexando receivedAt e destino do catálogo; commit classificação+Dispatch+eventos ou pendingReview+motivo; resultado tardio não sobrescreve estado novo (depende de T018 e T020).
- [X] T029 [US1] Implementar agendador durável em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Workers/ProcessingScheduler.cs`: recuperar leases no startup/a cada5 s, renovar lease30 s, uma geração ativa, inicial+3 tentativas2/10/30 s+jitter20%, prazo120 s, snapshot da política, circuito aberto adia sem contar chamada; falha final salva estado+ProcessingFailed/handoff atomicamente; retomada não requer nova mensagem Rabbit (depende de T016, T020, T027–T028).
- [X] T030 [US1] Implementar handlers Observer/adapters em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Messaging/CatalogEventHandlers.cs`: ContactReceived agenda operação e grava consumer_receipt no commit, DispatchRequested chama IDepartmentInbox, ProcessingFailed atualiza sinalização operacional; ACK somente após efeito/agendamento durável, envelopes antigos não revertem estado, schema desconhecido/ilegível vai à DLQ, erros de persistência não são ACKados (depende de T024 e T029; conectar entrega após T031).
- [X] T031 [US1] Implementar caixa departamental em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/DepartmentInbox.cs`, revalidando categoria/departamento ativo e expectedContactVersion sob lock compartilhado com administração; commit único WorkItem+Dispatch confirmed+Contact forwarded+consumer_receipt+DispatchConfirmed/handoff, ou pendingReview sem item; redelivery por dispatchId/contactId não cria novo efeito (depende de T020 e T018).
- [X] T032 [US1] Implementar endpoints POST /contacts, GET /contacts/{id} e GET /departments/{id}/work-items em `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Endpoints/ContactEndpoints.cs` e `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Endpoints/DepartmentEndpoints.cs`: respostas/Location/ETag/cursor e erros conforme contrato, validação channel1–50/sourceMessageId1–200, proteção de identidade/escopo e projeção sem razões internas para cliente; GET de estado não depende da disponibilidade Mongo (depende de T022 e T031).
- [ ] T033 [US1] Integrar adapters/handlers/workers no host em `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Configuration/CatalogComposition.cs` e `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Program.cs`; incluir reconciliação em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Workers/DeliveryReconciler.cs` para handedOff sem recibo/efeito >120 s, contatos sem operação e leases vencidos, sinalizando falhas e sem replay automático ilimitado; verificar bindings periodicamente e capacidade strict do modelo configurado no worker (depende de T023–T032).
- [ ] T034 [US1] Criar seed idempotente e executor operacional de aceite US1 em `scripts/seed-development.ps1` e `scripts/validate-e2e.ps1`, com catálogo/identidades referenciados, consultas de resultado com timeout explícito, duplicidade100x, conflitos, limites e interrupções nas janelas do plano; registrar resultados observados, versões e limitações em `specs/001-catalogar-mensagens/validation/us1.md`, sem marcar sucesso por fixture como precisão real (depende de T033).

### Integration Tests — Adapters, Workers, Endpoints (US1)

- [ ] T034a [US1] Testes de integração para `ContactRepository` em `tests/LozefMessageCatalogService.IntegrationTests/Adapters/PostgreSQL/ContactRepositoryTests.cs`: captura de corrida unique constraint, comparação hash E conteúdo, locks/controle de versão, contador de sequência no agregado, gravação handoff na mesma transação, recibo do consumidor no commit do efeito; usar `PostgreSqlFixture` e `WebAppFactory` (depende de T020, T005b).
- [ ] T034b [US1] Testes de integração para `MongoEventOutbox` em `tests/LozefMessageCatalogService.IntegrationTests/Adapters/MongoDB/MongoEventOutboxTests.cs`: upsert insert-only por eventId, status notRequired/pending/leased/handedOff/suspended, unique(contactId,sequence), índices, WriteConcern majority, evento/payload imutáveis, divergência de hash isolada, lease compare-and-set, nunca reinicializar handedOff para pending; usar `MongoDbFixture` (depende de T021, T005b).
- [ ] T034c [US1] Testes de integração para `EventHandoffRelay` em `tests/LozefMessageCatalogService.IntegrationTests/Workers/EventHandoffRelayTests.cs`: lotes 100 com SKIP LOCKED e lease 30s, poll 1s, upsert Mongo majority antes de transferred, retomada de lease vencido, até 10 tentativas/ciclo com backoff 2–60s e suspended/alerta, hash divergente isolado, transferidos removíveis após 24h; usar `PostgreSqlFixture` + `MongoDbFixture` (depende de T023, T005b).
- [ ] T034d [US1] Testes de integração para `MongoOutboxDispatcher` e `TransportOutbox` em `tests/LozefMessageCatalogService.IntegrationTests/Workers/MongoOutboxDispatcherTests.cs`: claim Mongo, recibo técnico+enqueue Wolverine na mesma transação PostgreSQL, handedOff somente após commit, repetição por eventId/hash; rollback e restart entre commits/confirm; validar atomicidade real e registrar evidência (depende de T024, T005b).
- [ ] T034e [US1] Testes de integração para `OpenAiCompatibleMessageClassifier` em `tests/LozefMessageCatalogService.IntegrationTests/Adapters/AI/OpenAiCompatibleMessageClassifierTests.cs`: HttpClient tipado, catalog_message única/forçada, strict=true, parallel_tool_calls=false, enum dinâmico categorias ativas+null, validação ai-tool.schema.json; rejeitar nome/quantidade inesperada de tool, JSON inválido, campos extras, enum inválido, recusa, truncamento; needsReview=false exige categoria não nula; não aceitar dateTime/destino da IA; usar WireMock.Net para simular endpoint OpenAI compatível (depende de T025, T005b).
- [ ] T034f [US1] Testes de integração para `ProcessingScheduler` em `tests/LozefMessageCatalogService.IntegrationTests/Workers/ProcessingSchedulerTests.cs`: recuperar leases no startup/a cada 5s, renovar lease 30s, uma geração ativa, inicial+3 tentativas 2/10/30s+jitter20%, prazo 120s, snapshot política, circuito aberto adia sem contar chamada; falha final salva estado+ProcessingFailed/handoff atomicamente; retomada não requer nova mensagem Rabbit (depende de T029, T005b).
- [ ] T034g [US1] Testes de integração para `CatalogEventHandlers` em `tests/LozefMessageCatalogService.IntegrationTests/Messaging/CatalogEventHandlersTests.cs`: ContactReceived agenda operação e grava consumer_receipt no commit, DispatchRequested chama IDepartmentInbox, ProcessingFailed atualiza sinalização; ACK somente após efeito/agendamento durável, envelopes antigos não revertem estado, schema desconhecido/ilegível vai à DLQ, erros de persistência não são ACKados; usar Wolverine com RabbitMQ real via `RabbitMqFixture` (depende de T030, T005b).
- [ ] T034h [US1] Testes de integração para `DepartmentInbox` em `tests/LozefMessageCatalogService.IntegrationTests/Adapters/PostgreSQL/DepartmentInboxTests.cs`: revalidar categoria/departamento ativo e expectedContactVersion sob lock compartilhado com administração; commit único WorkItem+Dispatch confirmed+Contact forwarded+consumer_receipt+DispatchConfirmed/handoff, ou pendingReview sem item; redelivery por dispatchId/contactId não cria novo efeito (depende de T031, T005b).
- [ ] T034i [US1] Testes de integração para endpoints HTTP US1 em `tests/LozefMessageCatalogService.IntegrationTests/Endpoints/ContactEndpointsTests.cs` e `DepartmentEndpointsTests.cs`: POST /contacts → 202 com Location/protocolo após commit, GET /contacts/{id} com ETag, GET /departments/{id}/work-items; validação channel 1–50, sourceMessageId 1–200, proteção identidade/escopo, projeção sem razões internas; repetição idêntica → mesmo protocolo, divergente → 409, inválido → 422; GET de estado não depende de Mongo; usar `WebAppFactory` com `JwtTestTokenFactory` (depende de T032, T005b).

### Contract Tests (US1)

- [ ] T034j [P] [US1] Testes de contrato em `tests/LozefMessageCatalogService.ContractTests/US1/`: validar OpenAPI POST/GET /contacts, GET /departments/{id}/work-items contra `contracts/http-api.md`; schemas de envelopes ContactReceived, DispatchRequested, DispatchConfirmed, ProcessingFailed contra `contracts/events.md`; schema da tool `catalog_message` contra `contracts/ai-tool.schema.json`; chaves de configuração obrigatórias contra `contracts/configuration.md`; enums, limites, campos obrigatórios, serialização UTC (depende de T005a).

**Checkpoint**: US1 entrega um MVP demonstrável com infraestrutura resiliente básica. T024 é gate técnico, não promessa documental. Não promover produção antes da retenção/segurança finais. As ferramentas de revisão e recuperação manual ainda dependem de US3. Testes unitários, integração e contrato de US1 devem passar antes de avançar.

## Phase 4: User Story 2 - Consultar catálogo e acompanhar contato (Priority: P2)

**Goal**: Catálogo autorizado, filtros combinados, paginação e histórico eventual sem comprometer a leitura do estado.

**Independent Test**: Usar contatos pré-carregados em estados/departamentos distintos, combinar filtros, percorrer páginas e consultar protocolo/histórico; cliente só vê seus dados, atendente só seu departamento; indisponibilidade Mongo não remove a leitura de estado. Não depende de novos envios nem de endpoints US3.

### Implementation for User Story 2

- [X] T035 [US2] Definir DTOs, filtros, projeções por papel e IEventHistory em `src/core/LozefMessageCatalogService.Core.Application/Queries/CatalogQueries.cs` e `src/core/LozefMessageCatalogService.Core.Application/Ports/IEventHistory.cs`, com páginas1–100/default25, intervalo receivedFrom inclusivo/receivedTo exclusivo, AND dos filtros e histórico por sequence crescente; incluir historyPending sem confundi-lo com status de negócio (depende do checkpoint US1).
- [X] T036 [P] [US2] Implementar consultas PostgreSQL e cursor opaco assinado em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/CatalogQueryRepository.cs` e `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Security/CatalogCursorCodec.cs`: autorização antes de filtros/paginação, chave receivedAt DESC/id DESC, cursor vinculado a filtros/escopo, intervalo/cursor inválido→422 e índices de data-model.md; segredo de assinatura fora do repositório (depende de T035).
- [X] T037 [P] [US2] Implementar IEventHistory em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/MongoDB/MongoEventHistory.cs`, projetando detalhes sanitizados sem envelope bruto, paginação por sequence, comparação da sequência corrente com última contígua para historyPending, tolerância a lacunas e resultado indisponível explícito; nenhuma autorização derivada do payload Mongo (depende de T035).
- [X] T038 [US2] Implementar orquestração de consultas em `src/core/LozefMessageCatalogService.Core.Application/Queries/GetCatalog.cs` e `src/core/LozefMessageCatalogService.Core.Application/Queries/GetContactHistory.cs`, combinando escopo de identidade, portas de leitura e indisponibilidade; cliente não pode ler eventos internos, operador global trata contatos sem destino e 404 não revela existência (depende de T036–T037).
- [X] T039 [US2] Expor GET /contacts e GET /contacts/{id}/history em `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Endpoints/CatalogQueryEndpoints.cs` e estender detalhes em `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Endpoints/ContactEndpoints.cs` com failureCode/historyPending somente para operador/atendente autorizado; history indisponível→503 e detalhes continuam200; documentar filtros/cursor no OpenAPI (depende de T038).
- [ ] T040 [US2] Preparar 10.000 contatos representativos e executar cenários US2/100 consultas em `scripts/validate-catalog.ps1`, incluindo paginação, isolamento, latência p95 e Mongo desligado; registrar evidências e plano de consulta em `specs/001-catalogar-mensagens/validation/us2.md`, sem tornar carga de validação parte do startup (depende de T039).

### Unit Tests — Queries (US2)

- [ ] T040a [P] [US2] Testes de unidade para `CatalogQueries`, `GetCatalog`, `GetContactHistory` em `tests/LozefMessageCatalogService.UnitTests/Application/Queries/`: DTOs, filtros, projeções por papel, páginas 1–100/default25, intervalo receivedFrom inclusivo/receivedTo exclusivo, AND dos filtros, histórico por sequence crescente, historyPending sem confundir com status de negócio; injetar `IEventHistory` e repositório fake em memória (depende de T035, T038).

### Integration Tests — Query Adapters & Endpoints (US2)

- [ ] T040b [US2] Testes de integração para `CatalogQueryRepository` e `CatalogCursorCodec` em `tests/LozefMessageCatalogService.IntegrationTests/Adapters/PostgreSQL/CatalogQueryRepositoryTests.cs`: autorização antes de filtros/paginação, chave receivedAt DESC/id DESC, cursor vinculado a filtros/escopo, intervalo/cursor inválido → 422, índices de data-model.md, segredo de assinatura fora do repositório; usar `PostgreSqlFixture` + `WebAppFactory` (depende de T036, T005b).
- [ ] T040c [US2] Testes de integração para `MongoEventHistory` em `tests/LozefMessageCatalogService.IntegrationTests/Adapters/MongoDB/MongoEventHistoryTests.cs`: projeção detalhes sanitizados sem envelope bruto, paginação por sequence, comparação sequência corrente com última contígua para historyPending, tolerância a lacunas, resultado indisponível explícito; nenhuma autorização derivada do payload Mongo; usar `MongoDbFixture` (depende de T037, T005b).
- [ ] T040d [US2] Testes de integração para endpoints HTTP US2 em `tests/LozefMessageCatalogService.IntegrationTests/Endpoints/CatalogQueryEndpointsTests.cs`: GET /contacts com filtros combinados, paginação, cursor, ordenação estável; GET /contacts/{id}/history com failureCode/historyPending somente para operador/atendente autorizado; history indisponível → 503 e detalhes continuam 200; cliente não lê eventos internos, operador global trata contatos sem destino, 404 não revela existência; usar `WebAppFactory` com `JwtTestTokenFactory` (depende de T039, T005b).

### Contract Tests (US2)

- [ ] T040e [P] [US2] Testes de contrato em `tests/LozefMessageCatalogService.ContractTests/US2/`: validar OpenAPI GET /contacts, GET /contacts/{id}/history contra `contracts/http-api.md`; query params, cursor opaco, respostas paginadas, historyPending, 503; envelope de evento histórico contra `contracts/events.md` (depende de T005a).

**Checkpoint**: US2 utilizável com dados preparados e evidência de autorização/filtros, sem depender de recuperação US3. Testes unitários, integração e contrato de US2 devem passar.

## Phase 5: User Story 3 - Recuperar falhas e resolver pendências (Priority: P2)

**Goal**: Operador autorizado revisa pendências e recupera contatos/entregas sem duplicar efeitos, com justificativa e auditoria.

**Independent Test**: Preparar contatos pendingReview/failed; revisar e recuperar com ETag e operationId, repetir concorrente, verificar mesmo protocolo, nova geração somente quando necessária e um WorkItem; tentativa sem papel negada. Usar GET de detalhes US1, sem exigir filtros avançados de US2.

### Implementation for User Story 3

- [X] T041 [US3] Implementar Review/RecoveryRequest em `src/core/LozefMessageCatalogService.Core.Domain/Classification/Review.cs` e `src/core/LozefMessageCatalogService.Core.Domain/Contacts/RecoveryRequest.cs`, preservando "justification obrigatório 1–1000 após trim", "operationId UUID unique", "justification 1–1000", actorId, expectedVersion, generation, createdAt e oldClassification/newClassification; "Revisão só em pendingReview; recuperação só failed, exceto repetir operationId já aceito retorna mesmo resultado"; acrescentar operationId e requestHash/resultado persistido à Review para cumprir idempotência do contrato HTTP (depende do checkpoint US1).
- [ ] T042 [US3] Criar mappings/migration de operações em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/Configurations/OperatorActionMappings.cs` e `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/Migrations/OperatorActions.cs`, incluindo unicidade de operationId, hash canônico dos parâmetros e resposta original para revisão/recuperação, FKs contactId, limites e nullability de T041; registrar concretização dos recibos de revisão em `specs/001-catalogar-mensagens/data-model.md` sem mudar o contrato (depende de T041).
- [X] T043 [P] [US3] Implementar Strategy de revisão e caso de uso em `src/core/LozefMessageCatalogService.Core.Application/Policies/HumanReviewPolicy.cs` e `src/core/LozefMessageCatalogService.Core.Application/UseCases/ReviewContact.cs`, verificando identidade/escopo e recibo operationId antes de If-Match, parâmetros divergentes→409, catálogo ativo, assunto/prioridade de T013 e justificativa de T041; gravar Review+classificação+Dispatch atualizado+handoff de revisão/entrega atomicamente e impedir mensagem antiga de usar novo destino (depende de T042).
- [X] T044 [P] [US3] Implementar `src/core/LozefMessageCatalogService.Core.Application/UseCases/ReprocessContact.cs`, verificando escopo/recibo antes de versão, retorno original para operationId repetido, conflito para payload divergente/nova operação ativa, failed obrigatório e forwarded terminal; iniciar nova geração da etapa necessária, preservar classificação válida e gravar RecoveryRequest+agendamento+handoff juntos (depende de T042).
- [X] T045 [US3] Implementar persistência transacional e endpoints de revisão/recuperação em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/OperatorActionRepository.cs` e `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Endpoints/OperatorEndpoints.cs`, com If-Match ausente428/divergente412, 200/202 e 409 conforme contrato, autorização antes de expor recibos e exclusão de gerações concorrentes; registrar rotas na composição (depende de T043–T044).
- [ ] T046 [US3] Implementar comandos administrativos autenticados de inspeção/retomada de relay e replay técnico em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Workers/TransportRecoveryService.cs` e entrada restrita em `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Endpoints/TransportOperationsEndpoints.cs`: POST /api/v1/operations/events/{eventId}/resume com operationId e justificativa, operador global, proibido para contato expirado/forwarded quando evento requer novo efeito; preservar eventId/payloadHash, distinguir retomar pending de reenqueue técnico após handoff sem efeito, deduplicar a solicitação e auditar antes de remover evidência; documentar contrato/runbook em `docs/operations/recovery.md`, sem bypass de inbox de negócio (depende de T045).
- [ ] T047 [US3] Criar procedimento administrativo de carga/desativação de catálogo em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/CatalogAdministration.cs` e `docs/operations/catalog.md`, com operador global autenticado, dados validados pelas constraints T014, auditoria e lock compatível com DepartmentInbox; nunca desativar silenciosamente destino e permitir que um comando antigo o confirme (depende de T045).
- [ ] T048 [US3] Executar cenários US3, incluindo falhas persistentes, circuito, retries, leases vencidos, operação repetida e replay sem efeito duplicado, em `scripts/validate-recovery.ps1`; produzir `specs/001-catalogar-mensagens/validation/us3.md` e exemplos HTTP sem tokens em `docs/operations/operator.http`; coletar SC-008 com cinco representantes reais ou registrar pendência sem inventar aprovação (depende de T046–T047).

### Unit Tests — Review & Recovery (US3)

- [ ] T048a [P] [US3] Testes de unidade para `Review`, `RecoveryRequest`, `HumanReviewPolicy`, `ReviewContact`, `ReprocessContact` em `tests/LozefMessageCatalogService.UnitTests/Application/UseCases/` e `Policies/`: justification 1–1000 trimado, operationId UUID unique, actorId, expectedVersion, generation, createdAt, oldClassification/newClassification; revisão só em pendingReview, recuperação só failed (exceto operationId repetido retorna resultado original); parâmetros divergentes → 409, catálogo ativo, assunto/prioridade de T013, justificativa de T041; gravar Review+classificação+Dispatch atualizado+handoff atomicamente, impedir mensagem antiga de usar novo destino; nova geração preserva classificação válida, RecoveryRequest+agendamento+handoff juntos; injetar ports fake (depende de T041, T043, T044).

### Integration Tests — Operator Adapters & Endpoints (US3)

- [ ] T048b [US3] Testes de integração para `OperatorActionRepository` em `tests/LozefMessageCatalogService.IntegrationTests/Adapters/PostgreSQL/OperatorActionRepositoryTests.cs`: unicidade operationId, hash canônico parâmetros, resposta original persistida, FKs contactId, limites/nullability de T041; usar `PostgreSqlFixture` (depende de T045, T005b).
- [ ] T048c [US3] Testes de integração para `TransportRecoveryService` em `tests/LozefMessageCatalogService.IntegrationTests/Workers/TransportRecoveryServiceTests.cs`: POST /api/v1/operations/events/{eventId}/resume com operationId/justificativa, operador global, proibido para contato expirado/forwarded quando evento requer novo efeito; preservar eventId/payloadHash, distinguir retomar pending de reenqueue técnico após handoff sem efeito, deduplicar solicitação, auditar antes de remover evidência; sem bypass de inbox de negócio; usar `PostgreSqlFixture` + `MongoDbFixture` + `RabbitMqFixture` (depende de T046, T005b).
- [ ] T048d [US3] Testes de integração para endpoints HTTP US3 em `tests/LozefMessageCatalogService.IntegrationTests/Endpoints/OperatorEndpointsTests.cs` e `TransportOperationsEndpointsTests.cs`: PATCH /contacts/{id}/review com If-Match (ausente→428, divergente→412), 200/202/409 conforme contrato; POST /contacts/{id}/reprocess com operationId; POST /operations/events/{eventId}/resume restrito a operador global; autorização antes de expor recibos, exclusão de gerações concorrentes; usar `WebAppFactory` com `JwtTestTokenFactory` (depende de T045, T046, T005b).

### Contract Tests (US3)

- [ ] T048e [P] [US3] Testes de contrato em `tests/LozefMessageCatalogService.ContractTests/US3/`: validar OpenAPI PATCH /contacts/{id}/review, POST /contacts/{id}/reprocess, POST /operations/events/{eventId}/resume contra `contracts/http-api.md`; idempotência por operationId, If-Match, códigos de erro; schemas de Review, RecoveryRequest, operação técnica (depende de T005a).

**Checkpoint**: Recuperação autorizada e auditada, com resultado preservado e sem duplicação. A operação técnica é separada do reprocessamento de negócio; ambas passam por autorização e recibos. Testes unitários, integração e contrato de US3 devem passar.

## Phase 6: Polish & Cross-Cutting Concerns

**Purpose**: Retenção, observabilidade, segurança, evidências finais e documentação coerente. Após US1–US3.

- [X] T049 Implementar expurgo coordenado em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Workers/RetentionWorker.cs` e migration `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/Migrations/PurgeRequests.cs`: "purge_requests: contactId PK, requestedAt, status", retenção90 dias, handoff transferido24 h, recibos90 dias, tombstone durável bloqueando novos jobs/relay durante exclusão; remover conteúdo/eventos/recibos em ambos os bancos com retomada, alertar pendência perto do prazo e exigir decisão autorizada para expurgo conflitante, nunca TTL cego de eventos pendentes.
- [ ] T050 [P] Implementar métricas/traces e alertas em `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Observability/CatalogTelemetry.cs` e `deploy/observability/alerts.yml`: idade de handoff/outbox, handedOff sem efeito, filas/DLQ/unrouted, leases, tentativas, circuito, revisão/falhas e expurgo pendente; incluir eventId/contactId/correlationId sem conteúdo/segredos e integrar pontos do pipeline sem alterar suas transações.
- [ ] T051 [P] Revisar hardening e proteção de dados em `docs/security/release-review.md`: matriz de permissões, delegação do canal, endpoints IA HTTPS/allowlist, redaction, criptografia de transporte, rate limits configuráveis, credenciais mínimas de banco/broker, prompt injection e política de retenção90 dias; implementar bloqueios faltantes em `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Configuration/SecurityHardening.cs` e exigir aprovação humana da política legal antes de produção.
- [ ] T052 Implementar executor de avaliação de precisão real em `scripts/evaluate-classification.ps1` com corpus anonimizado externo de pelo menos200 mensagens aprovado pela operação, medindo SC-003 sem fixture, registrando modelo/prompt/catálogo e recusas/pendências; documentar formato de entrada e consentimento em `docs/validation/classification-corpus.md`, sem versionar mensagens reais sensíveis.
- [ ] T053 Executar build/quickstart e todos os critérios SC-001–008, incluindo100 contatos com fault injection e replay, confirmação/binding, carga1000 a10/s, autorização e retenção, documentando evidências/falhas em `specs/001-catalogar-mensagens/validation/acceptance.md`; verificar dependências hexagonais e ausência de configuração Rabbit hardcoded, corrigir defeitos antes de declarar gates aprovados (depende de T049–T052).
- [ ] T054 Atualizar `specs/001-catalogar-mensagens/quickstart.md` e `README.md` com comandos realmente executados, variáveis/limitações/runbooks e resultados; identificar documentos preliminares da raiz como superseded por links sem apagá-los nem declarar concluída implementação não comprovada; registrar próximas ações para qualquer gate de release pendente (depende de T053).

### Integration & Contract Tests — Cross-Cutting (Phase 6)

- [ ] T054a [US1] [US2] [US3] Testes de integração para `RetentionWorker` em `tests/LozefMessageCatalogService.IntegrationTests/Workers/RetentionWorkerTests.cs`: purge_requests contactId PK, requestedAt, status; retenção 90 dias, handoff transferido 24h, recibos 90 dias, tombstone bloqueia novos jobs/relay durante exclusão; remoção coordenada em ambos bancos com retomada, alerta pendência perto do prazo, decisão autorizada para expurgo conflitante, nunca TTL cego de eventos pendentes; usar `PostgreSqlFixture` + `MongoDbFixture` (depende de T049, T005b).
- [ ] T054b [P] Testes de contrato para observabilidade em `tests/LozefMessageCatalogService.ContractTests/Observability/`: validar métricas/traces expostas (`handoff_age`, `outbox_age`, `handedOff_without_effect`, `queue_depth`, `dlq_depth`, `unrouted_count`, `lease_count`, `attempt_count`, `circuit_state`, `review_count`, `failure_count`, `purge_pending`) com labels eventId/contactId/correlationId sem conteúdo/segredos; alertas em `deploy/observability/alerts.yml` têm regras correspondentes (depende de T050, T005a).
- [ ] T054c [P] Testes de contrato para segurança em `tests/LozefMessageCatalogService.ContractTests/Security/`: matriz de permissões, delegação de canal, endpoints IA HTTPS/allowlist, redaction em logs, criptografia transporte, rate limits configuráveis, credenciais mínimas, prompt injection, retenção 90 dias; validar `SecurityHardening.cs` bloqueia acesso não autorizado (depende de T051, T005a).
- [ ] T054d [P] Testes de integração de fault injection transversais em `tests/LozefMessageCatalogService.IntegrationTests/Resilience/FaultInjectionTests.cs`: automatizar janelas de falha do plano (antes/depois commit PostgreSQL, upsert Mongo, commit spool Wolverine, confirmação Rabbit, resultado IA, commit WorkItem antes do ACK); reiniciar processo e conferir invariantes de `data-model.md`; usar Testcontainers com controle de ciclo de vida (depende de T053, T005b).

**Checkpoint**: Sem aprovação legal, credenciais/catálogo reais, corpus aprovado ou evidências dos gates, a entrega não está liberada para produção, ainda que o código compile. Todos os testes (unit, integration, contract) devem passar no pipeline.

## Dependencies & Execution Order

### Phase Dependencies

```text
Setup T001–T005, T005a–T005c (Test Infra)
    ↓
Foundation T006–T012
    ↓
US1 T013–T034 + T018a–T018h (Unit) + T034a–T034j (Integration/Contract) (MVP; gate T024)
    ├──→ US2 T035–T040 + T040a–T040e (Unit/Integration/Contract) ──┐
    └──→ US3 T041–T048 + T048a–T048e (Unit/Integration/Contract) ──┤
                                                                   ↓
                                                    Polish T049–T054 + T054a–T054d (Cross-cutting Tests)
```

### User Story Dependencies

US1 depende apenas dos fundamentos e da infraestrutura de testes (T005a–T005c). US2 e US3 dependem do checkpoint US1, mas não uma da outra. US2 pode ser validada por seed, US3 por contatos preparados; seus endpoints não precisam esperar a conclusão da outra história. Na execução paralela, serializar mudanças em Program.cs, composition, migrations snapshot e OpenAPI. T042 pode alterar DbContext/model snapshot: não concorrê-la com outra migration. Testes de contrato (T034j, T040e, T048e, T054b, T054c) podem rodar em paralelo com implementação após contratos definidos.

### Within Each User Story

Modelos → ports → persistência → casos de uso/adapters → endpoints → testes unitários (domain/application) → testes de integração (adapters/endpoints) → testes de contrato → aceite operacional. Pré-requisitos declarados em cada linha prevalecem sobre a proximidade numérica. T021 depende de T018 e pode acompanhar T019/T020; T022 só começa após T020. T025/T026 podem acompanhar persistência após T018. T030 define handler de dispatch por interface; só é integrado após T031. Testes unitários (T018a–T018h) podem iniciar após os modelos correspondentes (T013–T017, T027, T028). Testes de integração (T034a–T034i) requerem adapters implementados e fixtures de teste (T005b). Não marcar tarefa como concluída apenas pela criação de arquivo.

### Parallel Opportunities

- Setup: T003/T004/T005/T005a/T005b/T005c após T002.
- Foundation: T007/T008/T009 após T006; T010–T012 serializados.
- US1 Unit: T018a/T018b/T018c/T018d/T018e/T018f/T018g/T018h após modelos correspondentes (podem rodar em paralelo entre si).
- US1: T013/T014/T015/T016/T017 após fundamentos; T025/T026 após T018; T021 pode executar com trabalho PostgreSQL sem editar os mesmos arquivos. T022 pode executar enquanto T023/T024 trabalham nos workers após suas dependências.
- US1 Integration: T034a/T034b/T034c/T034d/T034e/T034f/T034g/T034h/T034i após adapters/endpoints correspondentes e T005b; T034j (contract) em paralelo após contratos definidos.
- US2: T036/T037 após T035; T040a (unit) após T035/T038; T040b/T040c/T040d (integration) após adapters/endpoints e T005b; T040e (contract) em paralelo.
- US3: T043/T044 após T042; T048a (unit) após T041/T043/T044; T048b/T048c/T048d (integration) após adapters/endpoints e T005b; T048e (contract) em paralelo.
- Acabamento: T050/T051 em paralelo; integração final da composição é serializada. T049 tem migration e não concorre com outra migration. T054a (integration) após T049/T005b; T054b/T054c (contract) em paralelo; T054d (fault injection) após T053/T005b.
- Total de marcadores `[P]`: 38; são oportunidades condicionadas ao grupo/pré-requisitos, não 38 tarefas todas simultâneas.

## Parallel Example: User Story 1

Após T012, distribuir T013 Contact, T014 catálogo, T015 entrega, T016 operação e T017 eventos entre arquivos separados. Após T018, desenvolver T025 adapter real e T026 fixture/factory em paralelo; integrar Decorator somente depois de ambos. Ninguém altera Program.cs durante esse grupo.

## Parallel Example: User Story 2

Após T035, um executor implementa filtros/cursor PostgreSQL (T036) enquanto outro implementa histórico Mongo (T037). T038 integra os resultados; T039 publica as rotas sem concorrer com mudanças US3 na composição.

## Parallel Example: User Story 3

Após T042, um executor implementa ReviewContact/Strategy (T043) e outro ReprocessContact (T044). T045 centraliza adapter transacional/endpoints; não duplicar controle de idempotência em cada rota.

## Implementation Strategy

### MVP First (User Story 1 Only)

Concluir T001–T034, comprovar T024 e executar aceite US1. O MVP tem o fluxo completo com caixa departamental local, não apenas um publisher. Mongo indisponível não perde contatos aceitos; eventos e efeitos permanecem idempotentes. Demonstrar com fixture é permitido, mas não comprova a precisão do modelo real. Produção aguarda US3 operacional e gates finais.

### Incremental Delivery

Adicionar US2 e US3 sobre o MVP, validar cada uma com dados preparados e depois executar retenção/segurança/métricas e o aceite integrado. Não ampliar escopo para UI, event sourcing ou sistema externo de chamados. No ponto de incompatibilidade de biblioteca, registrar falha, revisar versão e repetir prova; não remover silenciosamente garantia transacional.

### Parallel Team Strategy

Equipe conclui setup/fundamentos e núcleo US1. Depois, equipe A entrega consultas US2 e equipe B operações US3; um integrador gerencia arquivos compartilhados/migrations. A execução em ordem numérica é o caminho seguro para um único agente.

## Traceability and Completeness

| Necessidade | Tarefas principais (impl) | Testes (unit/integration/contract) |
|---|---|---|
| FR-001–003 aceite e idempotência | T013, T019–T022, T032, T034 | T018a, T018g, T034a, T034i, T034j |
| FR-004–006 IA/catálogo/revisão | T014, T025–T028, T031, T043, T047 | T018b, T018f, T018h, T034e, T034j, T048a, T048e |
| FR-007–009 entrega única e estados | T015–T016, T029–T034 | T018c, T018d, T034g, T034h, T034j |
| FR-010 catálogo/paginação | T035–T040 | T040a, T040b, T040c, T040d, T040e |
| FR-011 acesso por escopo | T008–T009, T032, T036–T039, T045, T051 | T034i, T040d, T048d, T054c |
| FR-012–013 resiliência | T007, T023–T024, T027, T029–T030, T033, T048 | T018h, T034c, T034d, T034f, T034g, T054d |
| FR-014–015 recuperação/revisão | T041–T048 | T048a, T048b, T048c, T048d, T048e |
| FR-016–017 histórico e consistência | T017, T019–T024, T030–T031, T037, T049 | T018e, T034b, T034c, T034d, T040c, T054a |
| FR-018 IA segura | T025–T027, T051–T052 | T018h, T034e, T054c |
| FR-019 configuração validada | T007, T011, T029 | T005a (test infra), T034j, T040e, T048e, T054b, T054c |
| SC-001–002/004–005 | T034, T048, T053 | T034i, T040d, T048d, T054d |
| SC-003 | T052–T053 | — (corpus externo, não automatizado aqui) |
| SC-006 | T040, T053 | T040b, T040d |
| SC-007 | T034, T040, T048, T051, T053 | T034i, T040d, T048d, T054c |
| SC-008 | T048, T053 | T048d (operador real) |

Contagem: Setup 8 (T001–T005c); Foundation 7; US1 impl 22 + Unit 8 + Integration 10 + Contract 1 = 41; US2 impl 6 + Unit 1 + Integration 4 + Contract 1 = 12; US3 impl 8 + Unit 1 + Integration 4 + Contract 1 = 14; Polish impl 6 + Cross-cutting Tests 4 = 10; **Total: 92 tarefas**. As constraints do modelo foram explicitadas nas tarefas de entidades/mappings e permanecem vinculantes nos adapters. T041/T042 concretizam o recibo idempotente de revisão requerido no contrato; T046 define a operação técnica antes apenas delegada a runbook, sem criar rota de recuperação pública de cliente.

## Notes

Todos os checkboxes iniciam desmarcados: esta etapa gera tarefas, não implementa nem valida o sistema. Registrar resultado real em cada checkpoint. Validações dependentes de pessoas/credenciais/dados externos devem ficar pendentes com motivo, nunca ser simuladas como aprovadas. A constituição continua não ratificada. Nenhum hook é pressuposto sem `.specify/extensions.yml`.
