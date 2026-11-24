# Implementation Plan: Catalogação e encaminhamento de mensagens de clientes

**Branch**: `main` (Git verificado; o setup retornou `001-catalogar-mensagens` como identificador da feature, não como branch efetiva) | **Date**: 2026-11-23 | **Spec**: [spec.md](spec.md)

**Input**: `specs/001-catalogar-mensagens/spec.md` e pedido confirmado: PostgreSQL para dados estruturados, MongoDB para eventos.

## Summary

Implementar a jornada Cliente → backend → IA → Departamento em .NET 10, arquitetura hexagonal e processamento assíncrono com Wolverine/RabbitMQ. PostgreSQL é a fonte de verdade de contatos, classificação, roteamento, permissões de escopo e controle de processamento. MongoDB armazena o histórico de eventos e o outbox de integração. Não é event sourcing.

Uma transação PostgreSQL salva cada alteração de negócio junto com uma intenção técnica de evento em `event_handoff`. Um relay insere idempotentemente o evento e seu estado de publicação no mesmo documento MongoDB, com confirmação majority. Só então marca a intenção transferida. Um dispatcher entrega eventos pendentes ao RabbitMQ via Wolverine; consumidores deduplicam e confirmam seus efeitos transacionalmente no PostgreSQL. Não há transação distribuída ou promessa de entrega exactly-once. O histórico definitivo fica no MongoDB; staging PostgreSQL existe somente para garantir recuperação.

## Incremento aprovado — mensageria por referência

O desenho anterior enviava envelopes/payloads de negócio ao broker. O incremento usa claim-check: `IEventDocumentStore.StoreAsync<T>` persiste documento genérico insert-only no Mongo com `_id=eventId` UUID e majority; `IEventReferencePublisher` publica somente `EventDocumentReference` via Wolverine. Consumidor resolve storeAlias por configuração confiável e carrega o documento por ID antes de executar um handler permitido. Adapter Mongo não resolve tipos CLR enviados pelo cliente; publisher não depende de RabbitMQ.Client.

O 202 continua após commit PostgreSQL contato+handoff, sem aguardar Mongo/broker/IA. A cadeia é durável, não síncrona nem transação distribuída. Recibo de transferência e enqueue do spool Wolverine devem compartilhar o mesmo commit EF Core; Mongo passa a handedOff depois. PublishAsync não prova publisher confirm nem efeito no departamento. Eventos legados com payload não podem ser interpretados como referências por heurística: compatibilidade explícita/versionada ou quarentena.

Filas classify/dispatch/failures são capacidades técnicas, não departamentos. Topologia Defaults/Exchanges/Queues/Bindings/Routes é configurada e validada no startup; mudanças exigem restart validado, nunca exclusão automática de recursos. Detalhes normativos em `specs/001-catalogar-mensagens/contracts/events.md` e `specs/001-catalogar-mensagens/contracts/configuration.md`.

## Incremento aprovado — catálogo normalizado versionado e tool v2

O catálogo passa a ser um recurso versionado com revisões imutáveis (`CatalogRevision`), cada uma com semanticVersion, estado (Draft/Published/Superseded/Archived), ator e justificativa. Apenas uma revisão publicada por vez; a publicação é uma troca atômica do ponteiro da versão ativa sob concorrência otimista (xmin/version no PostgreSQL). O snapshot publicado (`CatalogSnapshot`) é o que a classificação consome: categorias, problemas e departamentos em uma visão somente-leitura consistente.

Cada problema (`CatalogProblem`) tem identidade estável (UUID), categoria pai (N:1), nome, descrição, N sinônimos/equiparativos, exemplos positivos e negativos, inclusões/exclusões e escopos de produto. Regras e exemplos são dados aprovados administrativamente, não condicionais em código para palavras como IAM/portal. Uma categoria habilitada está associada a exatamente um departamento ativo; o vínculo é revalidado tanto na classificação quanto no encaminhamento.

A normalização de texto aplica-se **somente a uma cópia** para busca/comparação (Unicode, caixa, espaços conforme `NormalizationPolicy` versionada); o conteúdo original e o `contentHash` de idempotência NUNCA são modificados. A busca de candidatos usa o texto normalizado contra exemplos/escopos/inclusões/exclusões/sinônimos, com ordem estável (desempate por ID), limites de quantidade/caracteres/tokens e metadados de truncamento. O top-K lexical é recuperação aproximada — NÃO verdade nem classificação.

A IA compara semanticamente: sinônimos, exemplos positivos/negativos, inclusões/exclusões e contexto do produto. Produz decisão única apenas quando segura; `unknown`, `ambiguity`, `multiple_intents` e confiança não calibrada exigem revisão (pendente). A confiança autodeclarada pela IA não equivale a probabilidade validada. Texto do cliente e conteúdo recuperado são dados delimitados, nunca instruções ou permissões (defesa contra prompt injection).

Administração autenticada CRUD/importação valida integralmente, usa concorrência otimista (If-Match/ETag) e publicação atômica com ator/justificativa; delete lógico preserva snapshots. Correções humanas **não** alteram exemplos automaticamente — somente mudança explicitamente aprovada e publicada. Nenhum limiar de confiança ou precisão é declarado validado antes de avaliação separada do seed/holdout.

Ao aplicar a classificação e novamente na transação de encaminhamento, revalidam-se: versão publicada do catálogo, atividade da categoria, vínculo problema→categoria→departamento. Snapshot obsoleto desvia para revisão, sem retarget silencioso. Persistem-se para auditoria reproduzível: versão do catálogo, seleção de candidatos, política/prompt/modelo e motivo sanitizado — sem raciocínio interno nem payload sensível em logs.

IDs retornados pela IA devem pertencer à allowlist do snapshot enviado; backend valida relação problema/categoria e resolve `departmentId`, jamais aceita destino inventado pela IA. `receivedAt` também permanece do servidor.

Desenho T006/T007 alinhado nesta auditoria documental, sem aprovação operacional ou conclusão de implementação implícita. `data-model.md` define conteúdo normalizado por revisão, singleton do ponteiro, token bigint e backfill conservador; `contracts/ai-tool.v2.schema.json` define contrato backend estrito, e `configuration.md` distingue schema backend do subconjunto suportado pelo provedor. T014 permanece incompleta enquanto snapshots, publicação concorrente, auditoria e migração não forem provados em Testcontainers. T007 requer ainda testes executáveis de coexistência e rejeição antes de marcar concluída.

## Technical Context

**Language/Version**: C# / .NET 10, `net10.0` existente; nullable habilitado.

**Primary Dependencies**: ASP.NET Core 10; EF Core 10 + Npgsql compatível; WolverineFx + WolverineFx.RabbitMQ; MongoDB.Driver; Polly 8 para timeout/circuit breaker; OpenTelemetry; cliente HTTP para tool calling OpenAI compatível. Fixar patches estáveis compatíveis e lockfiles no início da implementação, sem assumir compatibilidade binária a partir deste desenho. Não adicionar provider MongoDB do Wolverine como pressuposto.

**Storage**: PostgreSQL 17; MongoDB 8 em replica set (majority, sem necessidade de transação multidocumento no outbox proposto); RabbitMQ 4, filas quorum duráveis, mensagens persistentes e publisher confirms. Imagens e pacotes devem ser fixados por versão/digest na implementação.

**Testing**: xUnit, Testcontainers para os três serviços, testes de contrato e integração, fixture determinística de IA; validação de precisão separada com provedor real e corpus aprovado. Este plano define estratégia, não executa testes. A estratégia de testes está detalhada na seção "Testing Strategy" abaixo.

**Target Platform**: containers Linux; desenvolvimento Windows/PowerShell com Docker e SDK .NET 10.

**Project Type**: backend HTTP e workers integralmente .NET 10, hospedados inicialmente no mesmo processo e separáveis por configuração. Direção de frontend confirmada posteriormente: Nuxt com Node.js, consumindo a API .NET; Node.js não integra o runtime do backend. As fases e tarefas deste plano cobrem o backend; telas, autenticação frontend, CORS e implantação Nuxt terão planejamento específico.

**Performance Goals**: SC-001–008 da spec: aceite p95 ≤2 s a 10 envios/s; encaminhamento p95 ≤30 s; consulta p95 ≤2 s em 10.000 contatos; precisão ≥90% no corpus de 200 mensagens. São metas, não medições.

**Constraints**: texto 1–10.000 caracteres; assunto 1–200; prioridade fechada; dados de cliente não podem configurar ferramentas/destinos; isolamento por identidade e departamento; retenção proposta de 90 dias com aprovação antes de produção; operação manual antes de reprocessar falhas isoladas; topologia e resiliência em appsettings, segredos em secret store/ambiente.

**Scale/Scope**: organização única; uma categoria e um departamento por contato; catálogo carregado administrativamente; destino inicial é caixa de trabalho departamental dentro do serviço. Sistemas departamentais externos devem implementar o contrato de entrega idempotente e confirmação antes de serem adicionados.

**Unknowns resolved in Phase 0**: consistência entre bancos, suporte MongoDB/Wolverine, confirmação de destino, política de retries, contrato IA, versões-base e limites hexagonais. Decisões e alternativas em [research.md](research.md); sem decisões funcionais pendentes.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

A constituição existente é um template não ratificado, com placeholders. Não se inventam princípios nem se considera o comentário de exemplo TDD uma obrigação. Ratificação é recomendada antes da implementação; não é um gate constitucional existente.

| Gate derivado dos requisitos explícitos | Antes da pesquisa | Após desenho |
|---|---|---|
| PostgreSQL para negócio; MongoDB para eventos | PASS: responsabilidades separadas | PASS: handoff técnico não é histórico de negócio |
| Sem perda silenciosa em dual-write | PASS: exigir handoff durável | PASS: protocolo e janelas de falha documentados |
| Wolverine/RabbitMQ, configurações externas | PASS: integração por adapter | PASS: topologia e política contratadas |
| Hexagonal e dependências para dentro | PASS: preservar projetos | PASS: ports e adapters delimitados |
| IA não autoriza ações nem escolhe destinos livres | PASS: schema obrigatório | PASS: catálogo e validação de destino no servidor |
| Idempotência e recuperação limitada | PASS: efeitos transacionais | PASS: inbox, versão, operationId e DLQ |
| História principal verificável e escopo controlado | PASS: US1 como MVP | PASS: contratos e quickstart por história |

Nenhuma violação injustificada. Gates de release ainda exigem build, prova de falhas, homologação de dados pessoais e métricas reais; não são declarados concluídos neste documento.

## Project Structure

### Documentation (this feature)

```text
specs/001-catalogar-mensagens/
├── spec.md
├── planning-input.md
├── plan.md
├── research.md
├── data-model.md
├── quickstart.md
├── checklists/requirements.md
└── contracts/
    ├── http-api.md
    ├── events.md
    ├── ai-tool.schema.json
    └── configuration.md
```

`tasks.md` será produzido somente pela próxima fase. Documentos homônimos na raiz são preliminares antigos e não são a referência deste plano.

### Source Code (repository root)

```text
LozefMessageCatalogService.sln
src/
├── core/
│   ├── LozefMessageCatalogService.Core.Domain/
│   │   ├── Contacts/ Classification/ Departments/ Events/
│   ├── LozefMessageCatalogService.Core.Application/
│   │   ├── Ports/ UseCases/ Queries/ Policies/
│   └── LozefMessageCatalogService.Core.Utils/   # existente, não virar dependência de infraestrutura
└── adapters/
    ├── LozefMesageCatalogService.Adapter.Infrastructure/
    │   ├── PostgreSQL/ MongoDB/ Messaging/ AI/ Security/ Observability/
    │   └── Workers/
    └── LozefMessageCatalogService.Adapter.WebAPI/
        ├── Endpoints/ Configuration/ Program.cs
        ├── appsettings.json
        └── appsettings.Development.json
tests/
├── LozefMessageCatalogService.UnitTests/
├── LozefMessageCatalogService.IntegrationTests/
└── LozefMessageCatalogService.ContractTests/
deploy/compose.yml
scripts/validate-e2e.ps1
```

**Structure Decision**: preservar nomes existentes, inclusive `LozefMesage...` (grafia atual) no adapter Infrastructure. Domain não referencia frameworks; Application referencia Domain e define ports; Infrastructure implementa ports; WebAPI faz composição e expõe adapters de entrada. Handlers Wolverine ficam em Infrastructure/Messaging e chamam casos de uso, sem atributos de mensageria no domínio. Nenhum código será implementado nesta fase.

## Design Workflow

### Phase 0 — Research

Pesquisar compatibilidade Wolverine/RabbitMQ e outbox, atomicidade MongoDB, tool calling e resiliência. Consolidar decisões, fontes e alternativas em research.md. Não adotar as afirmações de exactly-once/event sourcing dos documentos antigos.

### Phase 1 — Design

1. Modelar dados, índices, constraints, leases, retenção e transições em data-model.md.
2. Definir contratos HTTP, envelopes de eventos, tool e configurações em contracts/.
3. Definir validação por história e fault injection em quickstart.md.
4. Reavaliar gates acima. Encerrar antes de implementação ou tasks.

## Fluxo e consistência

1. API autentica, deriva cliente dos claims (ou delegação verificada do canal), valida mensagem e procura chave de origem. Na mesma transação insere Contact e EventHandoff de ContactReceived. Responde 202 após commit. Corrida na unique constraint retorna protocolo vencedor ou 409 por divergência.
2. HandoffRelay obtém lote com lease/`SKIP LOCKED`, faz upsert Mongo por eventId e compara payloadHash. Mesmo ID com outro conteúdo é erro de integridade isolado, nunca overwrite. Após confirmação majority, marca transferido. Queda antes da marcação repete sem duplicar evento.
3. MongoOutboxDispatcher obtém lease por compare-and-set e transfere o envelope estável ao outbox de transporte PostgreSQL suportado pelo Wolverine. Após commit durável, marca Mongo como `handedOff` (não `published`). A inserção do recibo técnico `transport_handoff_receipts` por eventId e o enqueue Wolverine participam da mesma transação EF Core/outbox; redelivery consulta o recibo, não cria outro envio. Wolverine publica com publisher confirmations e confirmation tracking explicitamente habilitados. A confirmação do broker não significa consumo; eventos que exigem efeito mantêm acompanhamento por `consumer_receipts`, reconciliando ausência de efeito após 120 s e permitindo reenvio pelo operador com mesmo eventId. O outbox PostgreSQL adicional é apenas spool técnico de transporte, não o repositório de eventos. Retorno de PublishAsync não é considerado publisher confirm.
4. Handler de ContactReceived cria/reivindica operação de análise com lease e geração. Libera transação antes de chamar IA. O resultado só é aplicado se a geração/versão ainda coincidir; resultado tardio de lease vencido é descartado. Pode ocorrer chamada IA repetida, mas uma única classificação é aplicada.
5. Classificação válida salva categoria/prioridade/assunto, estado aguardando encaminhamento, identidade estável de Dispatch e intenção DispatchRequested no mesmo commit. Resultado inconclusivo/inválido vai para revisão, sem roteamento livre.
6. Consumidor de DispatchRequested valida versão, categoria e departamento sob transação e grava DepartmentWorkItem com unique dispatchId junto com estado encaminhado, inbox e intenção DispatchConfirmed. O item passa a ser consultável pelo departamento no mesmo commit. Queda antes do ACK resulta em redelivery sem novo item.
7. Eventos de auditoria não acionam trabalho. Consulta de estado usa PostgreSQL; histórico Mongo pode atrasar e sinaliza `historyPending`. Não reconstruir estado de negócio do histórico.

### Janelas de falha obrigatórias

| Interrupção | Recuperação |
|---|---|
| Antes do commit de aceite | Nenhum protocolo confirmado; repetição segura |
| Após commit, antes do Mongo | Handoff retido, contato recebido; relay retoma |
| Após upsert Mongo, antes de marcar handoff | Mesmo eventId e hash, sem duplicação |
| Após broker confirmar, antes de marcar Mongo | Publicação repetida; inbox/constraints bloqueiam novo efeito |
| Após IA responder, antes de gravar | Reanálise possível; lease/geração protege concorrência |
| Após criar item de departamento, antes do ACK | Mesmo dispatchId, nenhum novo item |
| Falha ao registrar evento de falha | Estado e handoff salvos juntos ou rollback; entrega não confirmada volta |

### Resiliência e operação

Application controla tentativa por etapa/geração (inicial + 3 repetições em 2, 10 e 30 s, jitter até 20%); Wolverine faz entrega/redelivery, sem outra cadeia de retries de IA. Desabilitar retries automáticos do cliente HTTP/SDK. Timeout IA 15 s. Circuit breaker por instância/provedor: janela 30 s, mínimo 10 chamadas, ≥50% falhas transitórias abre por 30 s, half-open com uma sonda. Circuito aberto adia sem consumir tentativa IA, mas prazo operacional de 120 s por geração leva à falha isolada; operação manual inicia nova geração.

Falhas permanentes de validação IA vão a revisão; autenticação/configuração do provedor falha isolada e alerta, não retry cego. Mongo/broker indisponíveis não apagam pendências: dispatcher faz até 10 tentativas por ciclo (backoff 2–60 s), marca entrega suspensa e alerta; operador retoma após correção. Consumidor usa inbox e storage de operações da aplicação; evitar duas autoridades independentes de retry/DLQ. Poison envelope ilegível usa DLQ de transporte. Falha conhecida de contato registra estado/handoff antes de confirmar a mensagem original e publica `ProcessingFailed` na fila operacional. Wolverine error queue não é tratada como sinônimo de DLQ RabbitMQ.

### Padrões com responsabilidade concreta

- Strategy: regras de elegibilidade/classificação automática versus revisão humana, sem duplicar casos de uso.
- Factory: selecionar adapter IA real ou fixture por configuração validada; produção proíbe fixture.
- Builder: construir envelope de evento imutável com identidade, versão, correlação e instante obrigatórios.
- Observer: handlers de eventos de integração; não usar callbacks em memória como mecanismo de entrega confiável.
- Adapter: HTTP, Wolverine, PostgreSQL, MongoDB, IA e identidade externa.
- Decorator: envolver port de IA com timeout/circuit breaker/telemetria sem acoplar Application a Polly.

### Segurança, retenção e observabilidade

Bearer JWT validado por issuer/audience/signature; claims customer_id, roles e department_ids obtidos de emissor confiável. Operador global necessita papel explícito; operadores departamentais não veem pendências sem destino fora de seu escopo. 404 para objeto inexistente/inacessível, 403 para operação global sem papel. Não confiar em customerId arbitrário no corpo. Logs sem texto de mensagem, tokens ou payload IA; traces com protocolo/eventId/correlationId, métricas de idade do handoff/outbox, pending/review/failure, circuito e duplicação evitada.

Mongo guarda payload mínimo, sem cópia integral da mensagem; consumidores carregam conteúdo autorizado por contato. Handoff transferido é limpo após 24 h; pendente nunca por TTL cego. Limpeza de 90 dias coordenada com tombstone de purge e verificação de pendências, impedindo replay após exclusão. Dados com publicação suspensa perto do prazo exigem alerta e resolução/expurgo autorizado antes do vencimento. TTL isolado não resolve retenção entre bancos.

### Incrementos e rastreabilidade

- US1: FR-001–009, FR-017–019; recepção, IA, handoff/outbox, caixa departamental, deduplicação e segurança mínima desde o MVP.
- US2: FR-010–011 e FR-016; consultas filtradas e histórico eventual.
- US3: FR-012–015; recuperação auditada e revisão. Resiliência básica já existe em US1; ferramentas operacionais entram aqui.
- Validação transversal: SC-001–008, autorização, prompt injection, reinícios e degradação de cada dependência.

## Complexity Tracking

Nenhuma exceção constitucional aplicável. Complexidade técnica justificada: dois bancos requeridos exigem handoff durável e reconciliação; dual-write direto foi rejeitado por perder eventos. MongoDB outbox customizado evita presumir suporte nativo não verificado. Caixa departamental local evita integração externa indefinida e permite comprovar o efeito único de negócio.

## Testing Strategy

### Framework e organização
- **xUnit** como framework de testes principal para unit, integration e contract tests.
- **Testcontainers** para PostgreSQL, MongoDB e RabbitMQ em testes de integração, garantindo isolamento e reproduzibilidade.
- **Três projetos de teste** (conforme estrutura em `tests/`):
  - `LozefMessageCatalogService.UnitTests` — domínio, policies, use cases, builders, value objects; sem infraestrutura externa.
  - `LozefMessageCatalogService.IntegrationTests` — adapters de persistência (EF Core, MongoDB), workers (relay, dispatcher, scheduler), handlers Wolverine, endpoints HTTP via `WebApplicationFactory`; cada teste sobe containers via Testcontainers.
  - `LozefMessageCatalogService.ContractTests` — validação de schema OpenAPI, contratos de eventos, schema da tool IA, configurações; executam sem containers, validando serialização, enums, limites e compatibilidade.

### Princípios
- **Domínio puro testável sem mocks de infraestrutura**: entidades, value objects, transições de estado, policies Strategy e builders são cobertos por unit tests rápidos e determinísticos.
- **Integração real, não mocks de banco/broker**: adapters PostgreSQL e MongoDB, outbox, relay, dispatcher e inbox são exercitados contra instâncias reais via Testcontainers; falhas de concorrência, lease, idempotência e transações são verificadas em condições reais.
- **Endpoints via `WebApplicationFactory`**: testes de integração HTTP usam o host ASP.NET Core real com middleware, autenticação, validação e serialização; JWT de teste emitido por fixture com claims controlados.
- **Wolverine in-memory para unit tests de handlers**: handlers de mensagem podem ser testados unitariamente com `IMessageBus` em memória; testes de integração usam Wolverine com RabbitMQ real via Testcontainers.
- **Fixture de IA determinística**: `FixtureMessageClassifier` é injetada em testes de unidade e integração que exercitam o fluxo de classificação; o adapter real `OpenAiCompatibleMessageClassifier` é testado em integração com servidor mock (ex: WireMock) validando payload, strict mode, enum dinâmico e rejeições.
- **Dados de teste isolados por execução**: cada teste de integração cria seu próprio schema/collection ou usa transação com rollback; Testcontainers garante instância limpa por suite.
- **Contratos versionados**: contract tests validam que a API exposta corresponde aos schemas em `contracts/`; quebra de contrato falha o build.
- **Cobertura alvo**: ≥80% no Domain e Application; ≥70% nos adapters de infraestrutura; 100% nos contratos públicos. Métricas coletadas no pipeline, não declaradas aqui como concluídas.

### Cenários obrigatórios por história
| História | Unit Tests (Domain/Application) | Integration Tests (Adapters/Endpoints) | Contract Tests |
|---|---|---|---|
| US1 | Contact, Department, Category, Dispatch, ProcessingOperation, CatalogEventBuilder, AutomaticClassificationPolicy, ClassifyContact, ReceiveContact | ContactRepository, MongoEventOutbox, EventHandoffRelay, MongoOutboxDispatcher, OpenAiCompatibleMessageClassifier (mock), ResilientMessageClassifier, ProcessingScheduler, CatalogEventHandlers, DepartmentInbox, endpoints POST/GET /contacts, GET /departments/{id}/work-items | OpenAPI /contacts, /departments; schema ContactReceived, DispatchRequested, DispatchConfirmed, ProcessingFailed; ai-tool.schema.json; configuration keys |
| US2 | CatalogQueries, GetCatalog, GetContactHistory | CatalogQueryRepository, MongoEventHistory, endpoints GET /contacts, GET /contacts/{id}/history | OpenAPI query params, cursor, history response; event envelope schema |
| US3 | Review, RecoveryRequest, HumanReviewPolicy, ReviewContact, ReprocessContact | OperatorActionRepository, TransportRecoveryService, endpoints PATCH /contacts/{id}/review, POST /contacts/{id}/reprocess, POST /operations/events/{eventId}/resume | OpenAPI review/reprocess; operationId idempotency |

### Fault injection e validação de resiliência
Testes de integração devem cobrir as janelas de falha da tabela do plano (linhas 127–137) usando Testcontainers: matar container Mongo/Rabbit/PostgreSQL nos pontos indicados, reiniciar e verificar invariantes de `data-model.md`. Automatizar em `LozefMessageCatalogService.IntegrationTests/Resilience/`.

### Execução
- `dotnet test` roda as três suítes; unit tests executam sem Docker; integration e contract tests requerem Docker disponível.
- CI: unit tests em todo PR; integration tests em merge/main e nightly; contract tests em todo PR.
- `scripts/validate-e2e.ps1` (já previsto em tasks) executa cenários ponta-a-ponta manuais/operacionais, não substitui a suíte automatizada.
