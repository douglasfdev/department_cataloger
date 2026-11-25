# Contratos de eventos, sinais OTel e métricas — propostos

## Eventos de integração (existentes, alinhados)

Schema version atual; adicionar campos ao payload sem quebrar consumidores que ignoram propriedades extras. Não duplicar Delivery em Classification. Validação allowlist em consumidor.

| EventType | Payload extra / alterado | Notas |
|---|---|---|
| `ContactReceived` | `traceId?,spanId?` | Informativo; handoff criado em PostgreSQL. |
| `ClassificationOccurred` | `catalogVersion,needsReview,confidence,problemId?,traceId?,spanId?` | Fonte única de classificação. `needsReview=true` indica revisão ou configuração obsoleta. Confiança não calibrada. |
| `DispatchRequested` | `expectedContactVersion,dispatchId,traceId?,spanId?` | Versão para concorrência; não criar novo Dispatch no consumidor. |
| `DispatchConfirmed` | `dispatchId,departmentId,traceId?,spanId?` | Confirmado via inbox/receipt; resultado de negócio, não evento recebido. |
| `ProcessingFailed` | `stage,errorCode,generation,attemptNumber,traceId?,spanId?` | `stage`=classify|dispatch; erro sanitizado. |
| `ManualReviewRequested` | `reasonCode,traceId?,spanId?` | Ocorrência revisão já registrada em PostgreSQL. |
| `ManualReviewCompleted` | `dispatchId?,traceId?,spanId?` | Se autorizado entrega, DispatchId; senão permanece pendingReview. |

Todos os eventos usam `CorrelationId=contactId` e `CausationId` do evento anterior na mesma transação quando aplicável. Não usar protocolo como label de métrica. Handoff removido após transferência Mongo não remove ocorrência PostgreSQL.

## Sinais OpenTelemetry

### ActivitySource (único por processo, nome estável)

`LozefMessageCatalogService.WebAPI` — traces de controladores, validação, auth, middleware, handoffs, outbox, worker claims/classificação/entrega. Não criar ActivitySources por tipo de entidade.

| Operação | Span name (padrão) | Kind | Atributos essenciais | Sanitização |
|---|---|---|---|---|
| ReceiveContact | `contact.receive` | SERVER | `contact.id`, `customer.id`, `channel`, `sourceMessageId`, `operation.generation` | Sem content, contentHash, assunto, payload IA, corpo de erro |
| Claim operation | `operation.claim` | INTERNAL | `operation.id`, `contact.id`, `stage`, `generation`, `attemptNumber`, `fencingToken` | Sem LeaseOwner detalhe, sem conteúdo |
| ClassifyContact AI call | `ai.classify` | CLIENT | `contact.id`, `operation.id`, `attemptNumber`, `model`, `catalogVersion`, `ai.durationMs` | Sem prompt, response, category, problemId, subject, confidence, needsReview; apenas presença de chamada/duração. Erro permanente não loga body. |
| Apply classification | `contact.classify.apply` | INTERNAL | `contact.id`, `operation.id`, `category?`, `needsReview`, `dispatchCreated?` | Sem subject, problemId, confidence. |
| Dispatch create | `dispatch.create` | INTERNAL | `dispatch.id`, `contact.id`, `department.id` | Sem subject, categoria na entrega. |
| Inbox insert + receipt | `dispatch.inbox.insert` | INTERNAL | `dispatch.id`, `workItem.id` | — |
| Event handoff claim/transfer/suspend | `handoff.{claim,transfer,suspend}` | INTERNAL | `handoff.eventId`, `contact.id`, `sequence`, `outcome` | Sem payload evento. |
| Outbox publish | `outbox.publish` | PRODUCER | `event.id`, `exchange`, `routingKey?` | Sem payload evento, sem headers de auth. |
| Consumer receive/process | `consumer.process` | CONSUMER | `event.id`, `eventType`, `contact.id`, `outcome` | Sem payload, sanitizar erro. |

Regra: não adicionar atributos livres nas instrumentações de biblioteca; criar spans manuais nas fronteiras onde o domínio decide. `Activity.IsAllDataRequested` antes de `SetTag`. `Activity.Links` para vincular tentativas anteriores ao `ai.classify` da nova tentativa (pai não é `operation.claim` atual). `ActivityEvents` apenas para marcos raros (ex: review completed). Nenhum baggage. `traceparent` propagado via contexto W3C; armazenado opcionalmente em metadados duráveis para correlação pós-fato. Ausência no início inicia novo trace; não misturar protocolos W3C incompatíveis.

### Meter (único por processo)

`LozefMessageCatalogService.WebAPI` — métricas reutilizam endpoint Prometheus existente. Adicionar métricas com definição, unidade, cardinalidade limitada e períodos. Nenhuma dimensão de contato, protocolo, customer, identity, attempt, traceId ou conteúdo. Variáveis de ambiente para limites de atributos/cardinalidade.

| Metric name | Type | Unit | Descrição / definição | Dimensions (allowlist) | Cardinalidade máxima por demo |
|---|---|---|---|---|---|
| `contacts_received_total` | Counter | contacts | Contatos aceitos (commit receive) | `channel`, `result` (created|duplicate) | 50 |
| `contacts_classified_total` | Counter | contacts | Contatos com resultado válido confirmado no intervalo | `result` (auto|review|failed), `catalogVersion` (prefix truncado) | 100 |
| `processing_attempts_total` | Counter | attempts | Tentativas encerradas (succeeded|failed|interrupted) | `stage` (classify|dispatch), `result` (succeeded|failed|interrupted) | 20 |
| `processing_retries_total` | Counter | attempts | Tentativas de retry realmente iniciadas (não agendadas) | `stage`, `generation` (bucket 1|2|3|4+) | 20 |
| `processing_stage_duration_seconds` | Histogram | seconds | Duração de tentativas encerradas com fim conhecido | `stage` (classify|dispatch), `result` (succeeded|failed) | 10 buckets por etapa |
| `ai_classification_duration_seconds` | Histogram | seconds | Duração chamada IA (não inclui commit) | `result` (success|transient_error|permanent_error) | 10 |
| `handoff_transfer_duration_seconds` | Histogram | seconds | Duração handoff PostgreSQL→Mongo bem-sucedido | — | 10 |
| `outbox_publish_duration_seconds` | Histogram | seconds | Duração publicação outbox→RabbitMQ | `outcome` (published|failed) | 10 |
| `operational_records_observation_latency_seconds` | Histogram | seconds | Latência de escrita de ocorrência PostgreSQL após commit de negócio | — | 10 |

Não incluir `confidence` ou `needsReview` em métricas; não `accuracy`. `catalogVersion` prefix truncado a ex.: `v1` para limitar cardinalidade. Exemplares de duração não são taxa de acerto. Métricas não substituem consulta de registros.

### Logs estruturados

Logger factory OTel; `IncludeScopes=true`. `LogLevel` padrão `Information`; DEBUG nunca vaza erro bruto. Formato JSON; `traceId`, `spanId` (quando ativos), `contact.id` opcional, `operation.id` opcional, `event.id` opcional. Mensagem template sem interpolação de conteúdo livre. Nunca logar `content`, `contentHash`, `subject`, `assunto`, `prompt`, `response`, `problemId`, `confidence`, `needsReview`, headers de auth, SQL com parâmetros, stack trace completa de biblioteca externa, body de erro HTTP 4xx/5xx. Erros sanitizados via `SafeReasonCode` allowlist. Filtro de pipeline antes de qualquer sink/processor/export. Bibliotecas de terceiros não são isentas; mapear exceções conhecidas para códigos seguros e limitar propriedades.

## Backend mínimo de telemetria para demo

Coleta local: OTel SDK com batch processor (500 itens, 2 s, max queue 2000). Exportação OTLP HTTP protobuf para Collector no overlay `deploy/chat-observability.compose.yml`: `otlp=http://collector:4318`. Collector config: receivers `otlp`, processors `batch,memory_limiter,resource/resource_attributes_filter` (remove `content`, `subject`, `problem.*`, `confidence`, `needsReview`, `assunto`, `customer.*`, `department.*`, `traceId` como label; mantém `contact.id` como attribute, `contactId` não). Exporters: `jaeger` (thrift/http gRPC padrão) e `prometheus` (scrape endpoint no Collector). Jaeger in-memory, retenção ≤ sessão de demo (ex.: 4 h TTL, máximo 1000 traces), sem persistência. Prometheus no Collector não é servidor histórico; métricas OTel scrapeadas pelo Collector, não substituem endpoint Prometheus do ASP.NET Core existente.

Sem Grafana, Loki, Tempo, Prometheus server ou alerta. Viewer traces = Jaeger UI (`/jaeger` no overlay) restrita a loopback; Jaeger não recebe credenciais de negócio. Viewer acessado por proxy autenticado no WebAPI que verifica ownership trace vs contato.

Coleta falha → traces/logs perdidos. `evidenceStatus` reflete indisponibilidade; não bloqueia negócio. Desligar Jaeger/Collector durante execução ainda deve conservar estados operacionais (US2.5/SC-007). Não inventar spans que não chegaram ao Collector.

## Validação de privacidade e conformidade

- SC-005: injetar marcadores sintéticos (ex.: `CPF 123.456.789-00`, `SENHA supersecreto`, `TOKEN xyz`) em mensagens de teste, executar fluxo, inspecionar Collector/Jaeger/logs/métricas exportadas — zero ocorrência dos marcadores.
- SC-006: janela conhecida com contagens exatas de contatos aceitos, classificados, tentativas falhas, retries, durações; comparar indicadores vs registros PostgreSQL committed.
- SC-007: 10 contatos durante indisponibilidade apenas da exportação; confirmar aceite/classificação/encaminhamento em API operacional; consultar telemetria depois mostra evidenceStatus unavailable/partial, nunca ausência como sucesso.
- Aceite de conformidade não é build/teste desta fase; guia completo em [quickstart.md](quickstart.md).