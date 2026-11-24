# Eventos e entrega v1

Envelope JSON obrigatório: eventId UUID, type string, schemaVersion integer=1, contactId UUID, sequence integer>=1, occurredAt RFC3339 UTC, correlationId UUID, causationId UUID|null, payload object. EventId é estável por ocorrência e preservado entre handoff, Mongo, Wolverine e Rabbit; envelope Wolverine pode ter outra identidade, mas inbox de negócio usa eventId. Trace context em headers não concede autorização. Payload sem texto original ou credencial; consumidor carrega dados pelo contactId.

| Type | Payload obrigatório | Rota lógica / efeito |
|---|---|---|
| ContactReceived | contactVersion | catalog.classify / agenda operação classify uma vez |
| ClassificationCompleted | category, problemId, catalogVersion, priority, assunto, departmentId, contactVersion, confidence, reasonCode | auditoria apenas |
| ReviewRequired | reasonCode, contactVersion | auditoria apenas |
| DispatchRequested | dispatchId, departmentId, expectedContactVersion, catalogVersion, problemId | catalog.dispatch / cria item departamental transacional |
| DispatchConfirmed | dispatchId, departmentId, availableAt, contactVersion | auditoria apenas |
| ProcessingAttempted | stage, generation, attempt, outcome, reasonCode nullable | auditoria apenas |
| ProcessingFailed | stage, generation, reasonCode, contactVersion | catalog.failures / visibilidade operacional |
| ClassificationReviewed | reviewId, actorId, previousValues, newValues, contactVersion | auditoria apenas; justificativa na entidade protegida |
| RecoveryRequested | operationId, stage, generation, actorId, contactVersion | auditoria; processamento agendado transacionalmente |

**Compatibilidade de documentos:** a tabela acima descreve o alvo versionado. Documentos legados schemaVersion=1 não passam a exigir retroativamente problemId/catalogVersion/confidence/reasonCode. ClassificationCompleted e DispatchRequested com esses campos obrigatórios usam documento schemaVersion=2 e registro de consumidor explícito v2; a referência de transporte continua schemaVersion=1. Documento v1 não é promovido a classificação v2 confiável; manter leitura histórica e exigir revisão/revalidação antes de efeito novo. Versão desconhecida permanece em quarentena.

**Campos novos no payload v2 (catálogo versionado):**
- `problemId` (UUID|null): identidade estável do problema selecionado (CatalogProblem.Id).
- `catalogVersion` (string): versão semântica do snapshot do catálogo usado (ex: "2.1.0").
- `confidence` (number 0.0-1.0): score autodeclarado não calibrado da decisão (auditoria), nunca probabilidade validada.
- `reasonCode` (enum): `classified`, `unknown`, `ambiguity`, `multiple_intents`, `low_confidence`, `insufficient_context`, `candidate_truncated`, `candidate_absent`, `schema_invalid`, `injection_detected`, `extras_rejected`, `allowlist_violation`, `incoherent_fields`.

Todos os tipos persistem em Mongo; somente rotas acionáveis usam outbox de entrega. category e priority conforme contrato HTTP. Novos campos opcionais podem ser adicionados; renomear/remover/mudar semântica exige schemaVersion nova e coexistência. Versão desconhecida vai à quarentena, sem tentar executar payload. Ordem global não garantida: consumidor usa versão/estado e recupera atraso, nunca depende apenas da ordem Rabbit. Auditoria ordena por sequence.

## Transporte por referência — EventDocumentReference v1

O envelope acima continua sendo o documento de negócio persistido no Mongo, NÃO o corpo enviado ao RabbitMQ no novo fluxo. Corpo de transporte JSON estrito:

```json
{
  "documentId": "UUID",
  "eventId": "UUID",
  "eventType": "ContactReceived",
  "schemaVersion": 1,
  "storeAlias": "catalog-events",
  "correlationId": "UUID",
  "causationId": null
}
```

Todos os campos são obrigatórios (causationId admite UUID ou null); propriedades adicionais são rejeitadas. documentId = eventId = `_id` Mongo, todos UUID não vazios. schemaVersion refere-se ao contrato de referência e deve ser 1; versão do documento carregado é validada separadamente. eventType deve estar no registro permitido. storeAlias é chave de configuração confiável; não contém conexão, coleção arbitrária ou URL. Nunca incluir texto do contato, payload de negócio, nome CLR ou credenciais.

Protocolo: commit Contact+EventHandoff PostgreSQL → resposta 202; relay faz StoreAsync<T> majority no Mongo → marca staging transferred; dispatcher reivindica delivery por lease → salva referência no spool Wolverine e recibo eventId/hash no MESMO commit EF Core → marca Mongo handedOff; Wolverine publica com confirms/tracking; consumidor GetAsync<T> valida identidade/tipo/versão/hash do documento contra metadados persistidos e integridade do payload → registra recibo e efeito no mesmo commit PostgreSQL. Sem transação aberta durante IA. Falha antes/depois de cada fronteira deve ser recuperável com identidade estável.

A referência não carrega hash: hashConflicts são detectados pelo store/recibo e a integridade do documento é recalculada pelo consumidor, não presumida de um hash fornecido pelo cliente. Documento ausente implica retry limitado/quarentena; nunca ACK de sucesso nem busca por outro ID. Payloads genéricos suportam DTOs/JsonElement com serialização conhecida, sem resolver tipos CLR arbitrários.

Compatibilidade: documentos Mongo v1 existentes preservam `_id` UUID e envelope; validação de hash usa a serialização canônica vigente do documento, sem reescrita destrutiva. Mensagens legadas contendo envelope completo são identificadas por tipo de contrato/rota legado explícitos, nunca tratadas como referência por inferência. Até existir consumidor legado aprovado e testado, isolar/quarentenar com evidência e replay operacional controlado. Versão de referência desconhecida é quarentenada. Não prometer compatibilidade automática com consumidores antigos.

## Topologia

Exchange principal `catalog.events` tipo direct; routing keys catalog.classify, catalog.dispatch, catalog.failures. Filas `catalog.classify.v1`, `catalog.dispatch.v1`, `catalog.failures.v1`, duráveis quorum, com bindings explícitos. Exchange DLX `catalog.dlx` e fila `catalog.dead.v1`; alternate exchange `catalog.unrouted` fanout ligado a `catalog.unrouted.v1`. Toda nomenclatura é default em appsettings, não literal em handler.

Publisher confirmations E tracking devem estar habilitados; mandatory=false do transporte não é considerado prova de roteamento. Startup/monitor validam bindings e alternate exchange captura não roteadas. Contato confirmado somente após consumer receipt e WorkItem, não no confirm do broker. Reconciliador alerta comandos handedOff sem efeito por >120 s; reenvio preserva eventId e consumidor deduplica. Replay de evento expirado é recusado por validade do contato/purge.

## Erros e DLQ

- Envelope impossível de desserializar, versão desconhecida ou limite de entrega de transporte: DLQ técnica com envelope original e motivo sanitizado; acesso somente operacional, sem loop automático.
- Erro transitório de operação: agenda nextAttemptAt persistido; ACK da entrega só após esse agendamento. Restart recupera agenda, independentemente de novas mensagens.
- Orçamento esgotado: negócio failed + intenção ProcessingFailed no mesmo commit; depois ACK. `catalog.failures.v1` é fila operacional, não autorização para repetir automaticamente.
- Falha de persistência antes de agendar: não ACK; redelivery Wolverine/transporte com cooldown limitado e DLQ. Quando banco volta, reconciliador recupera contato sem operação agendada; não descartar mensagem aceita.
- Reprocessamento de negócio somente pelo contrato HTTP com justificativa. Reenvio técnico de envelope sem contato exige runbook e auditoria; sem exclusão automática da evidência antes de entrega confirmada.

## Ports de aplicação

IContactRepository e IUnitOfWork garantem transação negócio+handoff; IMessageClassifier retorna Classified ou NeedsReview, sem persistir; IDepartmentInbox aplica efeito transacional; IEventHistory consulta projeção Mongo; IOperationalPolicy fornece snapshot; IClock usa UTC. IEventHandoffStore/IMongoEventOutbox/ITransportOutbox são ports técnicos dos workers, não entidades do domínio. Domain não depende de Wolverine, EF Core, Mongo ou HTTP.

## Catálogo versionado — eventos de auditoria (novo)

Eventos administrativos de catálogo (não roteados para filas de negócio, apenas auditoria Mongo):

| Type | Payload | Descrição |
|---|---|---|
| CatalogRevisionCreated | revisionId, version, actor, justification, previousPublishedRevisionId | Rascunho criado |
| CatalogRevisionPublished | revisionId, version, actor, justification, supersededRevisionId, publishedAt | Publicação atômica (troca ponteiro) |
| CatalogRevisionArchived | revisionId, actor, archivedAt | Delete lógico (preserva snapshot) |
| CatalogImportCompleted | revisionId, actor, success, errors[], warnings[], dryRun | Importação JSON |

Esses eventos têm `delivery.route = null` e `delivery.status = "notRequired"`; não acionam trabalho departamental. Auditoria administrativa autoritativa é PostgreSQL, no commit da alteração; Mongo é projeção posterior via handoff recuperável. Não reutilizar envelope de contato com contactId fictício: documento administrativo schemaVersion=2 tem aggregateType="catalogRevision", aggregateId=revisionId, eventId, sequence por revisão, occurredAt, correlationId, causationId e payload sanitizado; não tem contactId. Consumidores registram explicitamente este tipo/schema. Não declarar esses eventos implementados sem armazenamento e testes correspondentes.
