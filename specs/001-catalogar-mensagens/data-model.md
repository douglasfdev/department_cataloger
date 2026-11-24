# Phase 1 — Data Model

## Convenções

UUID para identidades, timestamps UTC com offset no contrato e timestamptz PostgreSQL. Enumeradores serializados em inglês e documentados em português. Strings de texto contam caracteres Unicode (scalar values); validadores não podem contar bytes. Versão bigint incremental por contato para concorrência otimista. Referências Mongo→PostgreSQL são lógicas, sem FK entre bancos.

## PostgreSQL — dados estruturados

### Contact

id UUID PK (protocolo), customerId obrigatório, channel obrigatório até 50 caracteres, sourceMessageId obrigatório até 200, content obrigatório, contentHash SHA-256 UTF-8 sem normalização de conteúdo, receivedAt, status, version, expiresAt=receivedAt+90 dias; categoryCode, priority, subject, classifiedAt, classificationSource e departmentId nullable antes de classificação. catalogVersion (string), problemId (UUID nullable) para auditoria da classificação.

Constraints da spec: **texto de 1 a 10.000 caracteres**, **rejeitando texto composto apenas por espaços**; **prioridade entre baixa, normal, alta e urgente** (low/normal/high/urgent); **assunto de 1 a 200 caracteres não vazio após remoção de espaços externos**. Campo assunto é trimado; conteúdo original preservado. categoryCode FK Category; departmentId FK Department. Classificação aplicada exige os campos completos. receivedAt nunca vem de IA.

Unique(customerId,channel,sourceMessageId) durante retenção. Comparar hash e conteúdo na repetição; mesmo texto com outro sourceMessageId cria outro contato. Índices por (customerId,receivedAt DESC,id DESC), (departmentId,status,receivedAt DESC,id DESC), categoria/prioridade conforme plano de consulta medido.

### CatalogRevision (novo — catálogo versionado)

id UUID PK, semanticVersion string até 50, state (Draft=0/Published=1/Superseded=2/Archived=3), createdAt, publishedAt nullable, createdBy string até 200, publishedBy separado (não sobrescrever criador), justification string até 2000, previousPublishedRevisionId UUID nullable FK self, version bigint incremental concurrency token (não xmin alternativo). Rascunho é editável; conteúdo publicado é imutável, apenas estado/metadata de ciclo de vida podem avançar. No máximo uma revisão Published, com índice UNIQUE parcial (state WHERE state=1); ausência de publicada exige revisão, não fallback. Delete lógico = Archived, somente rascunho/superseded, preserva conteúdo. semanticVersion unique.

Modelo alvo T014: singleton CatalogPublication (id=1, revisionId FK RESTRICT nullable, version bigint concurrency token) representa ponteiro ativo. Publicação bloqueia singleton antes de ler versão vigente, valida rascunho e relações, materializa conteúdo imutável, supersede anterior e troca ponteiro/auditoria no MESMO commit. Encaminhamento segue a mesma ordem de locks e revalida versão/atividade, sem retarget silencioso. Exigir token tanto do rascunho quanto versão publicada esperada para impedir duas publicações concorrentes válidas. Auditoria append-only registra ator derivado da identidade, ação, justificativa, instante, antes/depois e revisão; projeção Mongo posterior não substitui este registro.

Conteúdo congelado por revisão (decisão de implementação T014): `catalog_revision_snapshots(revisionId PK, payload jsonb, payloadHash, createdAt)` persiste o snapshot completo imutável no instante da publicação; `catalog_draft_contents(revisionId PK, payload jsonb, version)` mantém o rascunho editável. O snapshot inclui categorias, problemas, listas ordenadas e cópias de código/nome do departamento; UUID de problema é estável entre revisões. Leitura histórica usa exclusivamente o payload congelado, nunca joins com tabelas mutáveis atuais. Alternativa relacional normalizada por revisão (PK revisionId+item, FKs compostas) permanece possível, mas não é necessária para o contrato. Todas as FKs revisionId são RESTRICT; arquivar não apaga conteúdo. Publicar exige departamento ativo para cada categoria e validação integral do payload antes de congelar.

Backfill implementado de forma conservadora: singleton `catalog_publication` nasce com `revisionId=NULL`; rascunhos existentes recebem payload vazio editável. Nenhuma revisão publicada legada é apontada como ativa nem tem conteúdo reconstruído a partir de tabelas mutáveis: exige sucessora revisada e publicação explícita. categories/departments/contatos existentes não são alterados. Histórico sem snapshot permanece não reproduzível e não é usado automaticamente. Migrações existentes não são reescritas.

Auditoria implementada em `catalog_audits(id, revisionId, action, actor, occurredAt, justification, before jsonb, after jsonb, revisionVersion)`, append-only e FK RESTRICT. Publicação grava `Published` e `Superseded` no mesmo commit do ponteiro/snapshot, após lock `FOR UPDATE` do singleton; UNIQUE parcial de `Published` é defesa adicional. Não há autoaprendizado nem promoção de v1.

### CatalogProblem (novo — problemas do catálogo)

id UUID PK, categoryCode FK Category (N:1), name até 200, description até 2000 nullable, synonyms text[] (até 200 cada, unique case-insensitive), positiveExamples text[] (até 1000 cada, unique case-insensitive), negativeExamples text[] (até 1000 cada, unique case-insensitive, não sobrepõem positivos), inclusions text[] (até 200 cada), exclusions text[] (até 200 cada), productScopes text[] (até 100 cada, vazio=todos), enabled bool, displayOrder int, version bigint concurrency token. Exemplos positivos/negativos, inclusões/exclusões e escopos são dados aprovados, não condicionais em código. Índices: (categoryCode,enabled,displayOrder), (enabled) para filtro de snapshot.

### Department / Category

Department: id UUID, code unique até 50, name até 120 obrigatório, active bool, version bigint concurrency token. Category: code PK até 50, name até 120, description até 1000, enabled bool, departmentId FK obrigatório, version bigint concurrency token. **Cada categoria habilitada DEVE estar associada a exatamente um departamento responsável ativo.** Validar configuração e revalidar em transação na entrega, com lock de departamento compartilhado com seu fluxo de desativação. Não basta uma FK para validar active. FK Category→Department ON DELETE RESTRICT.

### Dispatch / DepartmentWorkItem

Dispatch: id UUID, contactId FK unique, departmentId, expectedContactVersion, status pending/confirmed/review/failed, confirmedAt nullable. Revisão antes de confirmação pode atualizar destino/versão; mensagem de comando antiga deve ser ignorada se versão não coincide.

DepartmentWorkItem: id UUID, dispatchId unique FK, contactId unique FK, departmentId FK, availableAt. Criado na mesma transação que confirmação de Dispatch e Contact=forwarded. Este é o efeito de negócio de entrega. Sem transferência posterior nesta versão.

### ProcessingOperation

id UUID, contactId FK, stage classify/dispatch, generation int, status pending/running/completed/suspended/failed, attemptCount, nextAttemptAt, startedAt, deadlineAt, leaseOwner, leaseUntil, fencingToken bigint, lastErrorCode, sanitizedReason, policyVersion. Unique(contactId,stage,generation); somente uma geração ativa por etapa (índice parcial). Claim compare-and-set; lease inicial 30 s com renovação; timeout IA 15 s. Escrita final exige geração, fencingToken e versão válidos. Recuperar leases vencidos no startup e a cada 5 s. Sem transação aberta durante rede.

### Review / RecoveryRequest

Review: id UUID, contactId, actorId, justification obrigatório 1–1000 após trim, oldClassification/newClassification, createdAt. RecoveryRequest: operationId UUID unique, contactId, actorId, justification 1–1000, expectedVersion, generation, createdAt. Revisão só em pendingReview; recuperação só failed, exceto repetir operationId já aceito retorna mesmo resultado. Persistir junto com mudança e EventHandoff.

### EventHandoff (staging técnico, não histórico definitivo)

 eventId UUID PK, contactId, sequence bigint, eventType, schemaVersion=1, occurredAt, correlationId, causationId nullable, payload JSONB mínimo, payloadHash, deliveryRoute nullable, status pending/transferred/suspended, attempts, nextAttemptAt, leaseUntil, leaseOwner, transferredAt. Unique(contactId,sequence). Inserido junto com cada transição em transação de negócio. sequence derivada por contador no agregado sob lock, não relógio. Remover transferidos após 24 h; pendências exigem resolução, nunca expiração cega.

### Technical receipts

- transport_handoff_receipts: eventId PK, handedOffAt, payloadHash. Commit com enqueue Wolverine via EF Core/outbox. Retenção acompanha 90 dias do contato; repetição só retorna sucesso se hash igual.
- consumer_receipts: (consumerName,eventId) PK, contactId, appliedAt, result; salvo na transação do efeito. Para análise longa, recibo inicial reconhece agendamento durável de ProcessingOperation, não conclusão da IA.
- Tabelas Wolverine inbox/outbox: gerenciadas pela biblioteca, somente transporte. Não acoplar código de domínio ao schema interno.
- purge_requests: contactId PK, requestedAt, status; expurgo retomável bloqueia novos trabalhos e remove conteúdo/histórico/recibos em ambos os bancos. Não reintroduzir eventos de contatos expirados pelo relay.

## MongoDB — eventos e outbox

Coleção `catalog_events`: `_id=eventId`, contactId, sequence, type, schemaVersion, occurredAt, correlationId, causationId, payload, payloadHash, expiresAt, delivery {status:notRequired|pending|leased|handedOff|suspended, route, attempts, nextAttemptAt, leaseOwner, leaseUntil, handedOffAt}.

Envelope e payload imutáveis; somente delivery é mutável. Insert-only upsert não pode voltar handedOff a pending. Hash divergente no mesmo ID isola erro. WriteConcern majority. Índices: unique(contactId,sequence), (contactId,occurredAt,sequence), (delivery.status,delivery.nextAttemptAt), (delivery.leaseUntil). Expurgo coordenado, não TTL independente para pendências. Histórico inclui recebimento, classificação, revisão, tentativas e falhas sem guardar segredo nem conteúdo integral.

## Incremento: documento genérico e referência de transporte

`IEventDocumentStore.StoreAsync<T>` aceita DTOs e JsonElement; o adapter armazena o envelope anterior sem acoplamento a classes de negócio. Resultados inserted/alreadyPresent/hashConflict; same eventId com hash divergente suspende entrega e não sobrescreve. `GetAsync<T>(storeAlias,eventId)` usa somente aliases confiáveis configurados; incompatibilidade de tipo/schema falha explicitamente. Serialização/hash devem ser determinísticos e versionados; não ativar resolução irrestrita de tipos CLR.

`EventDocumentReference` v1 contém documentId/eventId UUID iguais ao `_id`, eventType, schemaVersion=1, storeAlias, correlationId e causationId UUID|null. Não persiste payload duplicado no broker. A referência é transporte, não nova entidade de negócio nem ObjectId paralelo. As versões do envelope Mongo e da referência são validadas independentemente.

Transição técnica: handoff pending → Mongo inserido majority → handoff transferred; Mongo delivery pending/leased → commit atômico recibo eventId/hash + spool Wolverine → handedOff. Queda após commit e antes da marcação Mongo reusa recibo com o mesmo hash; divergência suspende. HandedOff não significa publicado nem consumido. Consumer receipt/WorkItem prova efeito, broker confirm prova somente aceite pelo broker. Reenvio conserva eventId/dispatchId; no rollback não há recibo órfão. Documentos pendentes não são removidos por TTL independente.

Compatibilidade é explícita: documentos legados preservados, sem renumerar IDs; envelopes no broker são contratos legados distintos e não referências implícitas. Contrato desconhecido vai à quarentena até migração aprovada; nenhuma conversão heurística ou exclusão automática.

### Dispatch / DepartmentWorkItem

Dispatch: id UUID, contactId FK unique, departmentId, expectedContactVersion, status pending/confirmed/review/failed, confirmedAt nullable. Revisão antes de confirmação pode atualizar destino/versão; mensagem de comando antiga deve ser ignorada se versão não coincide.

DepartmentWorkItem: id UUID, dispatchId unique FK, contactId unique FK, departmentId FK, availableAt. Criado na mesma transação que confirmação de Dispatch e Contact=forwarded. Este é o efeito de negócio de entrega. Sem transferência posterior nesta versão.

### ProcessingOperation

id UUID, contactId FK, stage classify/dispatch, generation int, status pending/running/completed/suspended/failed, attemptCount, nextAttemptAt, startedAt, deadlineAt, leaseOwner, leaseUntil, fencingToken bigint, lastErrorCode, sanitizedReason, policyVersion. Unique(contactId,stage,generation); somente uma geração ativa por etapa (índice parcial). Claim compare-and-set; lease inicial 30 s com renovação; timeout IA 15 s. Escrita final exige geração, fencingToken e versão válidos. Recuperar leases vencidos no startup e a cada 5 s. Sem transação aberta durante rede.

### Review / RecoveryRequest

Review: id UUID, contactId, actorId, justification obrigatório 1–1000 após trim, oldClassification/newClassification, createdAt. RecoveryRequest: operationId UUID unique, contactId, actorId, justification 1–1000, expectedVersion, generation, createdAt. Revisão só em pendingReview; recuperação só failed, exceto repetir operationId já aceito retorna mesmo resultado. Persistir junto com mudança e EventHandoff.

### EventHandoff (staging técnico, não histórico definitivo)

 eventId UUID PK, contactId, sequence bigint, eventType, schemaVersion=1, occurredAt, correlationId, causationId nullable, payload JSONB mínimo, payloadHash, deliveryRoute nullable, status pending/transferred/suspended, attempts, nextAttemptAt, leaseUntil, leaseOwner, transferredAt. Unique(contactId,sequence). Inserido junto com cada transição em transação de negócio. sequence derivada por contador no agregado sob lock, não relógio. Remover transferidos após 24 h; pendências exigem resolução, nunca expiração cega.

### Technical receipts

- transport_handoff_receipts: eventId PK, handedOffAt, payloadHash. Commit com enqueue Wolverine via EF Core/outbox. Retenção acompanha 90 dias do contato; repetição só retorna sucesso se hash igual.
- consumer_receipts: (consumerName,eventId) PK, contactId, appliedAt, result; salvo na transação do efeito. Para análise longa, recibo inicial reconhece agendamento durável de ProcessingOperation, não conclusão da IA.
- Tabelas Wolverine inbox/outbox: gerenciadas pela biblioteca, somente transporte. Não acoplar código de domínio ao schema interno.
- purge_requests: contactId PK, requestedAt, status; expurgo retomável bloqueia novos trabalhos e remove conteúdo/histórico/recibos em ambos os bancos. Não reintroduzir eventos de contatos expirados pelo relay.

## MongoDB — eventos e outbox

Coleção `catalog_events`: `_id=eventId`, contactId, sequence, type, schemaVersion, occurredAt, correlationId, causationId, payload, payloadHash, expiresAt, delivery {status:notRequired|pending|leased|handedOff|suspended, route, attempts, nextAttemptAt, leaseOwner, leaseUntil, handedOffAt}.

Envelope e payload imutáveis; somente delivery é mutável. Insert-only upsert não pode voltar handedOff a pending. Hash divergente no mesmo ID isola erro. WriteConcern majority. Índices: unique(contactId,sequence), (contactId,occurredAt,sequence), (delivery.status,delivery.nextAttemptAt), (delivery.leaseUntil). Expurgo coordenado, não TTL independente para pendências. Histórico inclui recebimento, classificação, revisão, tentativas e falhas sem guardar segredo nem conteúdo integral.

## Incremento: documento genérico e referência de transporte

`IEventDocumentStore.StoreAsync<T>` aceita DTOs e JsonElement; o adapter armazena o envelope anterior sem acoplamento a classes de negócio. Resultados inserted/alreadyPresent/hashConflict; same eventId com hash divergente suspende entrega e não sobrescreve. `GetAsync<T>(storeAlias,eventId)` usa somente aliases confiáveis configurados; incompatibilidade de tipo/schema falha explicitamente. Serialização/hash devem ser determinísticos e versionados; não ativar resolução irrestrita de tipos CLR.

`EventDocumentReference` v1 contém documentId/eventId UUID iguais ao `_id`, eventType, schemaVersion=1, storeAlias, correlationId e causationId UUID|null. Não persiste payload duplicado no broker. A referência é transporte, não nova entidade de negócio nem ObjectId paralelo. As versões do envelope Mongo e da referência são validadas independentemente.

Transição técnica: handoff pending → Mongo inserido majority → handoff transferred; Mongo delivery pending/leased → commit atômico recibo eventId/hash + spool Wolverine → handedOff. Queda após commit e antes da marcação Mongo reusa recibo com o mesmo hash; divergência suspende. HandedOff não significa publicado nem consumido. Consumer receipt/WorkItem prova efeito, broker confirm prova somente aceite pelo broker. Reenvio conserva eventId/dispatchId; no rollback não há recibo órfão. Documentos pendentes não são removidos por TTL independente.

Compatibilidade é explícita: documentos legados preservados, sem renumerar IDs; envelopes no broker são contratos legados distintos e não referências implícitas. Contrato desconhecido vai à quarentena até migração aprovada; nenhuma conversão heurística ou exclusão automática.

## Catálogo — Snapshot, Normalização e Candidatos (novo)

### CatalogSnapshot (visão publicada somente-leitura)

Carregado da revisão Published: revisionId, catalogVersion (semanticVersion), publishedAt, categories[], departments[]. Cada CategorySnapshot: code, name, description, departmentId, departmentCode, departmentName, enabled, problems[]. Cada ProblemSnapshot: problemId, categoryCode, name, description, synonyms[], positiveExamples[], negativeExamples[], inclusions[], exclusions[], productScopes[], displayOrder. DepartmentSnapshot: id, code, name, active. Snapshot é imutável e versionado; usado por classificação e administração para validação de allowlist.

### NormalizationPolicy (versionada, determinística)

version string, lowercase bool, removeDiacritics bool, collapseWhitespace bool, removePunctuation bool, protectedTerms[] (case-insensitive). Aplicada **somente a cópia** para busca/comparação; original e contentHash intocados. Versão da política invalida cache de candidatos e é auditada na classificação.

### CandidateResult (resultado de busca de candidatos)

candidates[] (CatalogCandidate: problem, category, department, lexicalScore, matchReason), totalMatches, truncated bool, truncationReason nullable, catalogVersion, revisionId. MatchReason: Lexical, Synonym, PositiveExample, Inclusion, ProductScope. Limites: maxCandidates, maxTotalChars, maxTotalTokens configuráveis. Top-K lexical ≈ recuperação, NÃO classificação.

## Transições

- received → analyzing após claim durável.
- analyzing → awaitingDispatch se classificação válida; → pendingReview se inconclusiva/schema inválido; → failed se falha operacional permanente ou orçamento esgotado.
- awaitingDispatch → forwarded junto com WorkItem; → pendingReview se destino inválido; → failed se operação falhar definitivamente.
- pendingReview → awaitingDispatch por revisão autorizada com versão esperada.
- failed → received (etapa análise sem resultado) ou awaitingDispatch (resultado válido preservado) por recuperação autorizada, nova geração.
- forwarded é terminal nesta versão. Falha de entrega do histórico não desfaz encaminhamento; sinaliza atraso operacional separadamente.

Tentativas transitórias mantêm estado da etapa e atualizam ProcessingOperation/handoff. Contratos com versões antigas não revertem estados. Leituras de histórico podem ter lacunas temporárias; resposta informa historyPending ao comparar sequência corrente com última sequência contígua projetada.

## Política e autorização

Política versionada vem de appsettings, validada no startup; snapshot/version em cada operação evita mudança retroativa no meio da tentativa. Identidade e escopos vêm de JWT confiável, não de dados livres no contato. Operador global trata pendências sem destino. Cliente não lê eventos internos; atendente só acessa seu departamento; sem acesso responde 404 indistinguível de inexistente.
