# Feature Specification: Sistema Inteligente de Reprocessamento de DLQ

**Feature Branch**: `002-dlq-reprocess`

**Created**: 2026-11-24

**Status**: Ready for planning

**Input**: User description: "Sistema inteligente de reprocessamento de DLQ: serviço que pega mensagens da fila morta (DLQ) e coloca de volta na fila original de forma controlada por batch configurável via flag no banco de dados, evitando concorrência entre mensagens novas e antigas"

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Reprocessar mensagens da DLQ em batch controlado (Priority: P1)

Como operador do sistema, quero reprocessar mensagens que falharam e foram para a DLQ (Dead Letter Queue) de volta para suas filas originais, de forma controlada por batch configurável, para que eu possa recuperar falhas transitórias sem sobrecarregar o sistema.

**Why this priority**: Permite recuperação operacional de falhas sem impacto na performance das mensagens novas, essencial para operações de produção.

**Independent Test**: Com mensagens na DLQ (catalog.dlq), configurar batch size (ex: 10), acionar reprocessamento e verificar que exatamente N mensagens voltam para suas filas originais (catalog.classify, catalog.dispatch, catalog.failures) mantendo routing key, headers e payload originais.

**Acceptance Scenarios**:

1. **Given** mensagens na DLQ com `x-death` header indicando fila original e routing key, **When** o serviço de reprocessamento roda com batch size 10, **Then** até 10 mensagens são movidas da DLQ para suas filas originais respectivas.
2. **Given** batch size configurado como 50 no banco, **When** há 200 mensagens na DLQ, **Then** o serviço processa em múltiplas iterações de 50 até esvaziar ou atingir limite de tempo.
3. **Given** mensagem na DLQ sem `x-death` ou com fila original inexistente, **When** o serviço tenta reprocessar, **Then** a mensagem é ignorada/marcada como não reprocessável e logada para análise manual.
4. **Given** reprocessamento em andamento, **When** novas mensagens chegam à DLQ, **Then** elas não são incluídas no batch atual (apenas próximas iterações).

---

### User Story 2 - Configuração dinâmica de batch size via banco de dados (Priority: P1)

Como administrador, quero configurar o tamanho do batch de reprocessamento via flag/tabela no banco de dados (PostgreSQL), sem necessidade de restart da aplicação, para ajustar a velocidade de recuperação conforme a carga do sistema.

**Why this priority**: Flexibilidade operacional em produção sem deploy; permite reduzir batch em horários de pico e aumentar em janelas de manutenção.

**Independent Test**: Alterar valor na tabela de configuração, aguardar polling do serviço, verificar que próxima iteração usa o novo batch size.

**Acceptance Scenarios**:

1. **Given** tabela `dlq_reprocess_config` com coluna `batch_size = 10`, **When** serviço lê configuração, **Then** usa 10 como limite por iteração.
2. **Given** alteração para `batch_size = 100` via SQL, **When** próximo ciclo de polling ocorre (ex: 30s), **Then** serviço passa a processar batches de 100.
3. **Given** valor inválido (0, negativo, >1000), **When** serviço valida, **Then** usa valor default seguro (ex: 50) e loga warning.

---

### User Story 3 - Controle de concorrência e idempotência no reprocessamento (Priority: P1)

Como operador, quero garantia de que o reprocessamento não duplica mensagens nem causa race conditions entre múltiplas instâncias do serviço, para que cada mensagem da DLQ seja reprocessada exatamente uma vez por tentativa.

**Why this priority**: Evita duplicação de trabalho nos departamentos e inconsistências no catálogo.

**Independent Test**: Iniciar 2 instâncias do worker simultaneamente com mensagens na DLQ, verificar que nenhuma mensagem é movida duas vezes.

**Acceptance Scenarios**:

1. **Given** 2 instâncias do `DlqReprocessWorker` rodando, **When** ambas tentam pegar mensagens da DLQ, **Then** apenas uma consegue o lock/batch e a outra espera ou pula para próxima iteração.
2. **Given** falha na publicação de volta à fila original (RabbitMQ indisponível), **When** transação falha, **Then** mensagem permanece na DLQ para próxima tentativa (não é perdida).
3. **Given** mensagem reprocessada com sucesso, **When** mesma mensagem aparece novamente na DLQ (nova falha), **Then** pode ser reprocessada novamente (não bloqueia por ID único).

---

### User Story 4 - Observabilidade e auditoria do reprocessamento (Priority: P2)

Como operador, quero visualizar métricas e logs de quantas mensagens foram reprocessadas, de quais filas originais, taxa de sucesso/falha, para monitorar a saúde do sistema e auditar recuperações.

**Why this priority**: Visibilidade operacional essencial para troubleshooting e compliance.

**Independent Test**: Reprocessar batch, consultar logs estruturados e métricas Prometheus, verificar contadores por fila original e status.

**Acceptance Scenarios**:

1. **Given** reprocessamento de batch, **When** concluído, **Then** log estruturado com: timestamp, batch_size, mensagens_movidas_por_fila_origem, duracao_ms, erros.
2. **Given** métricas Prometheus expostas, **When** consultar `dlq_reprocess_total{fila_origem="catalog.classify", status="success"}`, **Then** contador incrementa corretamente.
3. **Given** falha parcial no batch, **When** loga erro, **Then** inclui message_id, fila_origem, erro_detalhado para debugging.

---

### User Story 5 - Filtro por fila original e age-based reprocessing (Priority: P3)

Como operador, quero poder filtrar quais filas originais reprocessar (ex: só catalog.classify) e definir idade mínima das mensagens na DLQ (ex: só mensagens há mais de 1 hora na DLQ), para evitar reprocessar falhas recentes que podem se resolver sozinhas.

**Why this priority**: Controle fino para evitar reprocessar mensagens que ainda estão em retry transitório.

**Independent Test**: Configurar filtro `original_queues = ["catalog.classify"]` e `min_age_minutes = 60`, verificar que apenas mensagens antigas dessa fila são movidas.

**Acceptance Scenarios**:

1. **Given** config `original_queues = ["catalog.classify", "catalog.dispatch"]`, **When** serviço roda, **Then** ignora mensagens de `catalog.failures` na DLQ.
2. **Given** config `min_age_minutes = 60`, **When** mensagem entrou na DLQ há 30 min, **Then** não é incluída no batch atual.
3. **Given** config vazia para ambos, **When** serviço roda, **Then** processa todas as filas e idades (comportamento default).

---

### Edge Cases

- DLQ vazia: serviço deve dormir/polling sem erro, não logar excessivamente.
- RabbitMQ indisponível durante reprocessamento: batch falha atomicamente, mensagens permanecem na DLQ.
- Mensagem na DLQ com `x-death` corrompido/ausente: ignorar, logar, não travar batch.
- Configuração de batch_size alterada durante iteração: aplicar na próxima iteração, não no meio.
- Múltiplas instâncias (scale horizontal): usar lock distribuído (PostgreSQL advisory lock ou tabela de lease) para evitar processamento duplicado.
- Mensagem reprocessada que falha novamente: volta para DLQ com `x-death` incrementado, pode ser reprocessada em batch futuro.
- Shutdown gracioso: finalizar batch atual, não iniciar novo, liberar lock.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: O sistema DEVE fornecer um BackgroundService (`DlqReprocessWorker`) que periodicamente verifica a DLQ (`catalog.dlq`) e move mensagens de volta para suas filas originais.
- **FR-002**: O sistema DEVE ler o tamanho do batch (`batch_size`) de uma tabela de configuração no PostgreSQL (ex: `dlq_reprocess_config`), com default seguro (50) se configuração ausente/inválida.
- **FR-003**: O sistema DEVE suportar filtro opcional de filas originais (`original_queues` array) e idade mínima na DLQ (`min_age_minutes`) via mesma tabela de configuração.
- **FR-004**: O sistema DEVE usar transação atomicamente: ler mensagens da DLQ + publicar nas filas originais + remover da DLQ, ou rollback completo em falha.
- **FR-005**: O sistema DEVE preservar headers originais da mensagem (`routing_key`, `content_type`, `headers`, `message_id`, `correlation_id`, `x-death` incrementado) ao republicar.
- **FR-006**: O sistema DEVE implementar lock distribuído (PostgreSQL advisory lock ou tabela `dlq_reprocess_lease`) para garantir que apenas uma instância processe por vez em deployments multi-instância.
- **FR-007**: O sistema DEVE expor métricas Prometheus: `dlq_reprocess_batch_total`, `dlq_reprocess_messages_moved_total{fila_origem, status}`, `dlq_reprocess_duration_seconds`, `dlq_reprocess_errors_total{tipo_erro}`.
- **FR-008**: O sistema DEVE logar structured logs (JSON) com: `batch_id`, `mensagens_processadas`, `mensagens_movidas_por_fila`, `duracao_ms`, `erros_detalhados`.
- **FR-009**: O sistema DEVE ter intervalo de polling configurável (`polling_interval_seconds`, default 30s) na tabela de configuração.
- **FR-010**: O sistema DEVE suportar habilitação/desabilitação via flag `enabled` na tabela de configuração (default: false para segurança).
- **FR-011**: O sistema DEVE tratar mensagens sem `x-death` header ou com fila original inexistente como "não reprocessáveis" — mover para fila de quarentena (`catalog.unroutable`) ou marcar com flag para análise manual.
- **FR-012**: O sistema DEVE garantir idempotência por batch: se mesma execução for tentada duas vezes (ex: retry de transação), não duplica mensagens nas filas originais.

### Key Entities

- **DlqReprocessConfig**: Configuração persistida no PostgreSQL: `id` (singleton), `enabled` (bool), `batch_size` (int, 1-1000), `polling_interval_seconds` (int, 10-3600), `original_queues` (jsonb array de strings, null=todas), `min_age_minutes` (int, 0-10080), `updated_at`, `updated_by`.
- **DlqReprocessLease**: Controle de concorrência: `worker_id` (guid), `acquired_at`, `expires_at`, `batch_id` (guid) — uma linha ativa por vez.
- **DlqReprocessAuditLog**: Auditoria opcional de cada batch: `batch_id`, `started_at`, `completed_at`, `total_messages`, `moved_per_queue` (jsonb), `errors` (jsonb), `worker_id`, `status` (success/partial_failure/failed).

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: Com 1000 mensagens na DLQ e batch_size=50, polling_interval=30s, o sistema reprocessa todas em ~10 minutos (20 batches) sem perda de mensagens.
- **SC-002**: Com 2 instâncias do worker rodando simultaneamente, zero mensagens duplicadas nas filas originais após reprocessamento completo da DLQ.
- **SC-003**: Alteração de `batch_size` via SQL é refletida na próxima iteração (≤ polling_interval) sem restart da aplicação.
- **SC-004**: Falha transitória no RabbitMQ durante reprocessamento (ex: 5s de indisponibilidade) resulta em rollback do batch; mensagens permanecem na DLQ e são reprocessadas na próxima iteração bem-sucedida.
- **SC-005**: Métricas Prometheus mostram contadores corretos por fila original e status (success/failed) após reprocessamento.
- **SC-006**: Logs estruturados permitem rastrear cada batch: quantas mensagens, de quais filas, duração, erros — em ferramenta de log aggregation (ex: Loki, Seq).

## Assumptions

- Infraestrutura existente: PostgreSQL 17, RabbitMQ 4 (quorum queues), WolverineFx 6.65+, .NET 10.
- DLQ já existe como `catalog.dlq` com `x-dead-letter-exchange` configurado nas filas principais (já implementado no feature 001).
- Mensagens na DLQ têm header `x-death` padrão RabbitMQ com `queue` (fila original), `reason` (rejected/expired/maxlen), `time` (timestamp), `count` (tentativas).
- Tabela de configuração será criada via EF Core migration no projeto Infrastructure.
- Worker roda no mesmo processo da API (via `App:RunWorkers: true`) ou como worker separado — configuração existente suporta ambos.
- Não há necessidade de UI para configuração; operações via SQL direto ou futuramente endpoint admin.
- Retenção de auditoria: 90 dias (alinhado com política de retenção de contatos).
- Escopo: apenas reprocessamento DLQ → filas originais; não inclui reprocessamento de mensagens já consumidas com sucesso (isso é feature de replay histórico).