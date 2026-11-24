# HTTP API v1

Base `/api/v1`. JSON UTF-8, timestamps RFC3339 UTC, UUIDs. Bearer JWT obrigatório; identity provider externo. Erros application/problem+json com status, title, code, traceId e erros de campo sem conteúdo sensível. 401 token ausente/inválido; 403 papel sem autorização de operação; 404 objeto inexistente ou inacessível; 409 conflito de identidade/estado/versão; 422 validação; 429 limite; 503 impossibilidade de aceite durável. Limitar corpo a 64 KiB (413). Segredos e stack traces nunca retornados.

## POST /contacts — US1

Cliente autenticado ou canal com delegação verificada. Corpo: `{ "channel":"chat", "sourceMessageId":"chat-123", "content":"Fui cobrado duas vezes" }`. customerId derivado de identidade confiável, não aceito arbitrariamente no corpo. channel 1–50; sourceMessageId 1–200; texto conforme data-model.md. Campos extras rejeitados.

Resposta 202 e Location `/api/v1/contacts/{id}`: `{ "id":"UUID", "status":"received", "receivedAt":"2026-11-23T14:00:00Z" }`. Repetição idêntica retorna 200 com mesmo id e estado atual, Location igual; conteúdo divergente na chave (customer,channel,sourceMessageId) →409 `source_message_conflict`. Aceite não depende de IA, Mongo ou Rabbit disponíveis, desde que PostgreSQL possa registrar negócio+handoff.

## GET /contacts/{id} — US1/US2

200: id, content, receivedAt, status, version, classification nullable, department nullable. Classificação (v2): 
```json
{
  "category": "financeiro",
  "problemId": "uuid-do-problema",
  "catalogVersion": "2.1.0",
  "priority": "high",
  "assunto": "cobrança duplicada",
  "dateTime": "2026-11-23T14:00:00Z",
  "classifiedAt": "2026-11-23T14:00:04Z",
  "source": "automatic",
  "confidence": 0.92,
  "reasonCode": "classified"
}
```
Campos `problemId`, `catalogVersion`, `confidence`, `reasonCode` são **novos em v2**; `category` permanece para compatibilidade. `departmentId` **não** é retornado na classificação (resolvido pelo backend via problema→categoria→departamento). `dateTime` = `receivedAt` do contato (servidor). Quando `needsReview=true` (pendente de revisão), `category`/`problemId` podem ser null e `reasonCode` indica motivo (`unknown`, `ambiguity`, `multiple_intents`, `low_confidence`, `insufficient_context`, `candidate_truncated`, `candidate_absent`, `schema_invalid`, `injection_detected`, `extras_rejected`, `allowlist_violation`, `incoherent_fields`).

Statuses: received/analyzing/pendingReview/awaitingDispatch/forwarded/failed. Priorities: low/normal/high/urgent. ETag corresponde à versão do contato. Cliente vê somente seu contato; razões internas, atores e histórico operacional omitidos. Atendente/operador autorizado recebe também failureCode sanitizado e historyPending.

## GET /contacts — US2

Somente atendente/operador. Filtros opcionais departmentId, category, priority, status, receivedFrom inclusivo e receivedTo exclusivo (RFC3339); AND entre filtros, intervalo invertido →422. pageSize padrão 25, 1–100. Cursor opaco assinado vincula filtros, escopo e última chave (receivedAt DESC,id DESC); inválido →422. 200 `{ "items":[], "nextCursor":null }`. Sem snapshot entre páginas; contatos novos não alteram a posição das chaves já percorridas. Aplicar autorização antes de filtrar/paginar.

## GET /contacts/{id}/history — US2

Atendente/operador autorizado apenas. pageSize 1–100 e cursor por sequence crescente. 200 `{ "items":[{"eventId":"UUID","type":"ContactReceived","sequence":1,"occurredAt":"...","details":{}}], "nextCursor":null, "historyPending":false }`. Mongo indisponível →503 nesta rota, sem derrubar consulta de estado. Expor somente projeção sanitizada dos eventos, não envelope bruto.

## GET /departments/{id}/work-items — US1/US2

Atendente do departamento ou operador global. pageSize/cursor com ordenação availableAt DESC,id DESC. Retorna dispatchId, contactId, availableAt, classification (inclui problemId, catalogVersion, confidence, reasonCode). Um item único por dispatchId; confirmação de broker não torna contato forwarded, apenas a criação deste item.

## POST /contacts/{id}/review — US3

Operador autorizado; If-Match obrigatório (428 se ausente, 412 se divergente). Corpo: operationId UUID, category (catálogo ativo), priority, assunto, justification (1–1000 trim). Somente pendingReview; category resolve departamento no servidor. 200 id/status/version; revisão e histórico gravados atomicamente. operationId repetido com mesmos parâmetros retorna resultado original; divergente →409. O recibo da operação é verificado antes de If-Match para retries idênticos. Destino/versão revalidado antes da entrega. **Correção humana não vira exemplo automaticamente** — só mudança explicitamente aprovada e publicada no catálogo.

## POST /contacts/{id}/reprocess — US3

Operador autorizado; If-Match e operationId UUID; justification 1–1000 trim. Somente failed; nova geração retoma etapa necessária, sem apagar resultado válido. 202 `{ "id":"UUID", "operationId":"UUID", "status":"received" }` ou awaitingDispatch. Mesmo operationId retorna resultado original (200), mesmo durante processamento; novo operationId com operação já ativa →409. Controle transacional impede duas gerações ativas. Reprocessar forwarded →409.

## Administração do Catálogo — US3 (autenticado, papel admin)

- `POST /admin/catalog/drafts` — Cria revisão rascunho. Body: `{ "version": "2.1.0", "justification": "..." }` → 201 `{ "revisionId": "uuid", "version": "2.1.0", "state": "Draft" }`.
- `GET /admin/catalog/drafts/{revisionId}` — Obtém rascunho.
- `PUT /admin/catalog/drafts/{revisionId}` — Atualiza conteúdo do rascunho (categories + problems). If-Match obrigatório. Validação integral (vínculos, duplicatas, conflitos, tamanhos).
- `POST /admin/catalog/drafts/{revisionId}/validate` — Valida integridade (dry-run). Retorna `CatalogValidationResult`.
- `POST /admin/catalog/drafts/{revisionId}/publish` — Publica revisão (troca atômica). Body: `{ "actor": "...", "justification": "..." }` + If-Match. 200 `{ "revisionId": "uuid", "version": "2.1.0", "state": "Published", "publishedAt": "...", "supersededRevisionId": "uuid" }`.
- `POST /admin/catalog/drafts/{revisionId}/archive` — Arquiva (soft delete). Body: `{ "actor": "..." }`.
- `POST /admin/catalog/import` — Importação JSON (dry-run ou commit). Body: `{ "payload": {...}, "actor": "...", "dryRun": true }` → `CatalogImportResult`.
- `GET /admin/catalog/snapshots` — Lista snapshots (Published/Superseded/Archived).
- `GET /admin/catalog/snapshots/{revisionId}` — Obtém snapshot publicado específico.

Contrato alvo (não evidência de endpoints implementados): todas as rotas admin exigem identidade confiável com papel explícito `catalog_admin` e escopo organizacional; operador de contatos não recebe permissão administrativa implicitamente. Ator é sempre derivado do JWT, nunca do corpo: os campos `actor` dos exemplos acima são removidos do corpo aceito. Campos desconhecidos são rejeitados. 401 sem autenticação, 403 sem papel, 404 para revisão fora do escopo. ETag forte contém versão bigint do rascunho; PUT/archive/publish e importação sobre rascunho existente exigem If-Match (428 ausente, 412 divergente). 409 é conflito de estado/versão semântica, não precondição HTTP.

PUT substitui integralmente departamentos/categorias/problemas do rascunho; criação e atualização de itens ocorrem neste recurso agregado, remoção é lógica. Nenhuma edição direta em revisão publicada. Importação inclui version, justification, departments[], categories[], problems[] e dryRun; commit cria rascunho, NÃO publica implicitamente. dry-run e commit usam a mesma validação integral; erro invalida todo o lote, sem efeitos parciais; dry-run não grava catálogo. Limite HTTP de 64 KiB continua aplicável. Publicação exige justificativa não branca e validação completa de vínculos/atividade, duplicatas, limites e conflitos de exemplos. Publicação, snapshot imutável, troca do ponteiro e auditoria PostgreSQL são um único commit com lock compartilhado com encaminhamento; Mongo recebe projeção recuperável posterior. Auditoria registra ator confiável, instante, ação, justificativa, versões e valores anteriores/novos com acesso restrito, sem payload em logs. Arquivar publicada é conflito: primeiro publicar sucessora. Nenhuma publicação altera contatos históricos ou gera exemplos automaticamente.

## Operação técnica

`GET /health/live` sem detalhes sensíveis; `GET /health/ready` verifica configuração, PostgreSQL e capacidade do papel configurado (worker depende de Mongo/broker; API pode estar pronta para aceite durável em degradação). `/openapi/v1.json` em desenvolvimento. Administração de catálogo, relays suspensos e purge é procedimento operacional autenticado, não rota pública de cliente; comandos administrativos serão definidos nas tarefas, com audit trail.
