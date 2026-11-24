# Phase 0 — Research

Data: 2026-11-23. Pesquisa paralela de documentação oficial para mensageria/persistência e IA/resiliência; inspeção local confirmou net10.0 e estrutura hexagonal inicial. Documentação não substitui validação das versões instaladas.

## 1. Consistência PostgreSQL–MongoDB

**Decision**: PostgreSQL guarda negócio e staging técnico transacional; MongoDB guarda eventos e outbox em um documento por eventId. Relay usa upsert insert-only, majority e lease; staging só é marcado após confirmação. Mongo não é fonte de verdade do estado dos contatos.

**Rationale**: operação atômica Mongo não cobre PostgreSQL. FR-017 exige recuperar a janela entre os dois commits. Um documento único evita transações multidocumento para inserir evento e pending delivery.

**Alternatives considered**: dual-write direto perde eventos; transação distribuída não suportada pelos componentes desta solução; CDC introduz infraestrutura e contratos operacionais extras; event sourcing muda escopo sem necessidade.

Fonte: https://www.mongodb.com/docs/manual/core/transactions/

## 2. Wolverine e entrega do outbox Mongo

**Decision**: adapter próprio de Mongo, não supor provider Wolverine MongoDB. Dispatcher transfere para spool PostgreSQL Wolverine usando integração EF Core/outbox. Recibo técnico de handoff + enqueue na mesma transação; Mongo marca handedOff somente após commit. Outbox de eventos continua Mongo; spool PostgreSQL é transitório e técnico. Eventos de auditoria sem consumidores ficam com delivery=notRequired.

**Rationale**: documentação confirma PostgreSQL/EF Core inbox/outbox; não foi encontrada durabilidade Mongo nativa. PublishAsync não é prova de publisher confirm. A transferência durável suportada resolve a fronteira sem depender dessa suposição.

**Alternatives considered**: envio direto Wolverine exigiria comprovar semântica de confirmação por código/teste antes de prometer segurança; RabbitMQ.Client direto abandonaria Wolverine como publisher; apenas outbox PostgreSQL não preservaria o papel pedido ao Mongo.

Fontes:
- https://wolverinefx.net/guide/durability/postgresql
- https://wolverinefx.net/guide/durability/efcore/outbox-and-inbox
- https://wolverinefx.net/guide/messaging/transports/rabbitmq/publishing

## 3. Confirms, topologia e falhas

**Decision**: ativar PublisherConfirmationsEnabled e PublisherConfirmationTrackingEnabled na configuração de canais da versão selecionada; filas duráveis quorum e mensagens persistentes. Provisionar/verificar bindings no startup e periodicamente; alternate exchange de não roteadas leva à quarentena. Recibos de efeito no consumidor permitem reconciliar eventos acionáveis sem efeito. Publisher confirm não confirma consumo.

**Rationale**: documentação Wolverine indica confirms desativados por padrão e publicação mandatory=false, permitindo perda por binding ausente mesmo com confirm. A topologia é requisito operacional, não detalhe opcional.

**Alternatives considered**: presumir publish=entrega ou confirm=efeito é incorreto. Exatamente uma entrega não é prometida; efeitos são protegidos por unique constraints e inbox transacional.

Fontes:
- https://wolverinefx.net/guide/messaging/transports/rabbitmq/performance
- https://www.rabbitmq.com/docs/confirms
- https://wolverinefx.net/guide/messaging/transports/rabbitmq/deadletterqueues
- https://wolverinefx.net/guide/handlers/error-handling

## 4. Retry e circuit breaker

**Decision**: operações de aplicação têm tentativas persistidas; inicial + 3 retries em 2/10/30 s com jitter; timeout IA 15 s, circuito 30 s e prazo por geração 120 s. Polly só timeout/breaker, sem retries adicionais do SDK/HTTP. Quarentena de transporte para poison messages; estado falha isolada e evento operacional para falhas conhecidas de negócio. Redelivery não incrementa tentativa de IA sem executar chamada.

**Rationale**: uma autoridade por tipo de falha evita multiplicação de tentativas e perda de rastreabilidade. Leases e tokens de geração permitem recuperar reinícios. Parâmetros são defaults iniciais ajustáveis por appsettings e métricas.

**Alternatives considered**: retries infinitos bloqueiam operação; retries simultâneos SDK+Wolverine+Polly amplificam carga; circuit breaker global distribuído adiciona dependência desnecessária nesta escala.

Fonte: https://learn.microsoft.com/en-us/dotnet/core/resilience/http-resilience

## 5. IA com tool restrita

**Decision**: HttpClient tipado OpenAI compatível atrás de IMessageClassifier, endpoint/modelo configuráveis por operador; ferramenta `catalog_message`, strict=true, parallel_tool_calls=false, tool_choice forçada. Schema anexo; categoria é enum gerado do catálogo ativo com alternativa null para revisão. priority low/normal/high/urgent; dataTime e departmentId nunca vêm da IA: são anexados pelo servidor.

**Rationale**: satisfaz tool específica sem conceder efeitos externos. Validar argumentos, nome/quantidade de tools, enums, assunto e recusa/truncamento. Compatibilidade OpenAI não garante strict: teste de contrato obrigatório para modelo configurado; falhar readiness se capacidade ausente.

**Alternatives considered**: structured outputs sem tool seria simples, mas não atende literalmente a tool pedida; SDK oficial é possível, porém HttpClient reduz diferenças de gateway e torna política de retries explícita; fixture somente em desenvolvimento/testes.

Fontes:
- https://platform.openai.com/docs/guides/function-calling
- https://github.com/openai/openai-dotnet

## 6. Plataforma, destino e autenticação

**Decision**: manter .NET 10 existente; EF Core/Npgsql para negócio; MongoDB.Driver para eventos; ASP.NET JWT bearer com emissor externo; caixa departamental local como destino inicial. Não criar UI, login próprio ou integração de chamados externa não especificada.

**Rationale**: entrega uma definição verificável de encaminhado e usa estrutura real do repositório. O conjunto de políticas do domínio fica livre de SDKs.

**Alternatives considered**: .NET 8 seria regressão em relação aos projetos existentes; webhook externo sem consumidor definido não comprova efeito único; inventar frontend amplia escopo.

Evidência local: projetos em src/core e src/adapters possuem TargetFramework net10.0. Patches de pacotes e imagens serão fixados e restaurados no início da implementação, com prova de integração; nenhuma API foi compilada nesta etapa.

## Incremento — referência de documento e verificação inicial (2026-11-23)

Decisão: substituir payload de negócio no broker por EventDocumentReference com ID Mongo estável. Store genérico aceita DTO/JsonElement e compara hash em inserção idempotente; publisher separado usa Wolverine e rota lógica; consumidor valida referência antes de carregar documento e selecionar handler permitido. O 202 permanece independente de Mongo/Rabbit/IA após handoff PostgreSQL durável. At-least-once não implica efeito repetido nem transação distribuída.

Consulta real à documentação oficial de EF Core/outbox confirmou as APIs documentadas `IDbContextOutbox<T>`, `Enroll(dbContext)`, `SaveChangesAndFlushMessagesAsync()` e `MapWolverineEnvelopeStorage()`. A documentação recomenda enlistar o contexto antes de publicar. Isto NÃO comprova disponibilidade nas versões que serão fixadas nem atomicidade do código local; T004 permanece aberta até restore/compilação e prova de integração isolada. Referência: https://wolverinefx.net/guide/durability/efcore/outbox-and-inbox . Não adotar nomes/API somente por esta documentação sem teste.

Pré-verificação executada: `dotnet --info` informou SDK 10.0.115; `docker version` informou cliente 29.8.2, mas falhou ao conectar ao named pipe `dockerDesktopLinuxEngine` (daemon indisponível). Nenhuma migração, container ou teste de atomicidade foi executado. É bloqueio concreto para validar T004 e integrações reais; iniciar Docker Desktop Linux e repetir verificação antes de prosseguir além desse gate. Não substituir a prova por mock/in-memory. O csproj atual ainda não referencia Wolverine e não foi alterado nesta verificação.

## Resultado da prova T004 — Atomicidade Wolverine EF Core Outbox (2026-11-23)

**Status**: PASS — Transação de recebimento (recibo) + spool Wolverine commit/rollback atômicos.

**Versões fixadas**:
- .NET 10.0 (SDK 10.0.115)
- EF Core 10.0.4 (Npgsql.EntityFrameworkCore.PostgreSQL 10.0.4)
- Wolverine 6.65.1 (Wolverine, Wolverine.EntityFrameworkCore, Wolverine.Postgresql, WolverineFx.RuntimeCompilation)
- PostgreSQL 17.6-alpine (Testcontainers)

**Padrão atômico validado**:
```csharp
using var txScope = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);
db.Receipts.Add(new AtomicityReceipt { Id = eventId });
await outbox.PublishAsync(new AtomicityProbe(eventId));
await outbox.SaveChangesAndFlushMessagesAsync(); // Interceptor flushes envelopes + FlushAsync
txScope.Complete(); // Commit atômico: recibo + wolverine_outgoing_envelopes
// Sem Complete() → rollback atômico: ambos removidos
```

**Descobertas críticas**:
1. `SaveChangesAndFlushMessagesAsync()` chama `SaveChangesAsync()` (triggera interceptor Wolverine que faz flush dos envelopes) e depois `FlushAsync()` (entrega). A entrega falha para filas locais sem handler, mas os envelopes JÁ estão persistidos no outbox pelo interceptor.
2. `TransactionScope` é necessário para atomicidade real entre EF Core (recibo) e transporte Wolverine PostgreSQL (spool). `DbContext.Database.BeginTransactionAsync()` NÃO abrange a conexão do transporte Wolverine.
3. Mensagens precisam de rota configurada (`ToPostgresqlQueue("probe")`) para serem persistidas no outbox; sem rota, Wolverine não enfileira.
4. `UseEntityFrameworkCoreTransactions()` registra o `SaveChangesInterceptor` que faz flush atômico dos envelopes durante `SaveChangesAsync()`.
5. `DurabilityMode.Solo` desabilita agentes de durabilidade para testes isolados.

**Teste**: `tests/LozefMessageCatalogService.IntegrationTests/Messaging/WolverineOutboxAtomicityTests.cs` — Rollback e Commit validados com contagem direta em `wolverine_outgoing_envelopes`.

**Implicação para implementação**: O padrão de handoff PostgreSQL (recibo + spool no mesmo commit) é suportado. A arquitetura de mensageria por referência (EventDocumentReference) pode confiar na atomicidade transacional comprovada.

## 7. Catálogo normalizado versionado e política de classificação (T006/T007)

**Decision**: Catálogo armazenado no PostgreSQL como revisões imutáveis (`CatalogRevision`) com versionamento semântico, estado (Draft/Published/Superseded/Archived), ator, justificativa e ponteiro para revisão publicada anterior. Publicação é troca atômica do ponteiro da revisão ativa sob concorrência otimista (coluna `version` bigint / `xmin` do PostgreSQL). Snapshot publicado (`CatalogSnapshot`) é visão somente-leitura consistente para classificação.

Cada problema (`CatalogProblem`) tem: UUID estável, FK para categoria (N:1), nome, descrição, sinônimos/equiparativos, exemplos positivos/negativos, inclusões/exclusões, escopos de produto, enabled, displayOrder. Categoria habilitada tem exatamente 1 departamento ativo (FK obrigatório, validado na ativação e revalidado na classificação/entrega).

Normalização de texto: **somente cópia** para busca/comparação (Unicode NFD/NFC, lowercase, remoção diacríticos, collapse whitespace, remoção pontuação com termos protegidos). Política versionada (`NormalizationPolicy`) com versão rastreável para invalidação de cache e auditoria. Conteúdo original e `contentHash` de idempotência NUNCA modificados.

Busca de candidatos: texto normalizado contra sinônimos/exemplos/escopos/inclusões/exclusões; top-K lexical com ordenação estável (desempate por ID), limites configuráveis de quantidade/caracteres/tokens, metadados de truncamento (`Truncated`, `TruncationReason`). Top-K é recuperação aproximada — NÃO verdade nem classificação.

IA (tool v2 `catalog_message` strict): recebe snapshot publicado com allowlist de `problemId`/`categoryCode`. Compara semântica, sinônimos, exemplos pos/neg, inclusões/exclusões, contexto produto. Decisão única quando segura; `unknown`, `ambiguity`, `multiple_intents`, baixa confiança calibrada → `needsReview=true` + `reasonCode`. Confiança autodeclarada ≠ probabilidade validada. Dados delimitados (system/user messages), nunca instruções. Rejeita tools extras, IDs fora de allowlist, recusa/truncamento, incoerência.

Administração: CRUD/importação autenticada, validação integral (vínculos, duplicatas, conflitos de exemplos, tamanhos), concorrência otimista (If-Match/ETag em `version`/`xmin`), publicação atômica com ator/justificativa, delete lógico (Archived) preserva snapshots. Correção humana não vira exemplo sem aprovação explícita. Sem autoaprender; limiares de confiança/precisão só após avaliação separada (seed/holdout).

Revalidação: ao classificar e ao encaminhar, checa versão publicada, atividade, vínculos. Snapshot obsoleto → revisão, não retarget. Auditoria: persiste `catalogVersion`, `candidateSelection`, `policyVersion`, `model`, `promptHash`, `reasonCode` sanitizado — sem raciocínio interno nem payload sensível.

**Rationale**: Garante rastreabilidade, reprodutibilidade, segurança (sem destination injection), operação multi-departamento sem nova fila por departamento, e base para avaliação estatística real (calibração/holdout) antes de declarar precisão.

**Alternatives considered**: Catálogo mutável em JSON no Mongo (perde auditoria/versão/concorrência); IA decide departmentId diretamente (inseguro); normalização in-place (quebra idempotência); top-K como classificação (falso positivo); autoaprender a partir de revisões (viés, não auditável).

Fontes:
- PostgreSQL optimistic concurrency: https://www.npgsql.org/efcore/modeling/concurrency.html
- OpenAI function calling strict mode: https://platform.openai.com/docs/guides/function-calling
- Semantic versioning: https://semver.org/

## Auditoria de desenho T006/T007/T014 — 2026-11-24

Decisão precisa: token bigint incremental, não escolha indefinida xmin/version. Rascunho editável; conteúdo congelado na publicação em tabelas por revisionId e identidade estável, nunca join de histórico com tabelas correntes. Singleton de publicação + lock transacional compartilhado com entrega + versão esperada protegem primeira publicação e troca concorrente. Índice UNIQUE parcial de Published é proteção adicional, não substitui ponteiro/locks. Snapshot, auditoria PostgreSQL e troca de versão são atômicos; ator criador e publicador separados. Backfill copia apenas dados existentes para rascunho, sem fabricar aprovação ou reconstruir histórico perdido. Detalhes normativos em data-model.md.

Correção T014 executada: `HardenCatalogConstraints` adiciona UNIQUE parcial Published e FK problema→categoria RESTRICT, sem reescrever migrações anteriores. `CatalogSnapshotsAndAudit` adiciona `published_by`, rascunho editável, snapshot congelado, singleton com check id=1/FK, auditoria append-only e backfill conservador (ponteiro nulo, rascunhos vazios; publicadas legadas não são promovidas nem reconstruídas). Publicação faz lock do singleton, valida conteúdo, supersede e salva antes de promover dentro da transação, congela snapshot e audita no mesmo commit. Repositórios de update/import agora persistem conteúdo validado; leitura histórica usa somente snapshot congelado. Evidência real em `CatalogPersistenceTests` (Testcontainers): 5/5, incluindo concorrência, conteúdo imutável e import inválido sem escrita. UNIQUE falha explicitamente se dados legados tiverem múltiplas publicadas; correção é operacional, nunca automática.

Contrato v2: problemId explicitamente obrigatório nullable, category/problemId coerentes, todos os campos obrigatórios e extras proibidos; pares/versão validados pelo backend contra snapshot. Score é autodeclarado não calibrado. Schema completo com condicionais é validador backend; schema enviado ao provedor usa subconjunto suportado mantendo validação local integral. v1 preservada explicitamente, sem promoção automática. Calibração e holdout independentes do seed ainda pendentes; nenhum limiar aprovado ou precisão medida nesta auditoria.

## Resultado

Todas as incógnitas de desenho receberam decisões. Endereço do provedor, modelo, credenciais, emissor JWT e catálogo real são configuração de implantação, não escolhas arquiteturais pendentes. Gates de implementação: restore/build, comprovar transação EF Core+outbox Wolverine e confirmações/bindings; se a versão escolhida não suportar o contrato, bloquear implementação e revisar versão, não substituir silenciosamente as garantias.
