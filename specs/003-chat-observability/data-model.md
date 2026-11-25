# Phase 1 — modelo de dados e estados

Desenho, não migração. Nomes abaixo lógicos; entidades atuais permanecem a referência. PostgreSQL é autoridade; Mongo/eventos e OTel são evidências adicionais.

## Entidades e relações

| Entidade | Campos / validações | Relações e unicidade |
|---|---|---|
| Sessão de simulação (browser, efêmera) | token somente memória; identidade obtida do servidor; lista de intenções locais; estado de conexão; limpeza no logout/401/troca | Sem entidade de sessão persistente; histórico não atravessa identidades |
| Intenção local | sourceMessageId UUID, channel `simulator`, content 1–10.000 unidades de string .NET/JS, não só whitespace; bytes originais preservados, localStatus enviado/aceiteNãoConfirmado; contactId opcional | ID criado uma vez, reutilizado em retry; novo contato explícito cria outro ID. Somente memória; ao recarregar não reenviar automaticamente |
| Contact (existente) | Id/protocolo UUID, CustomerId confiável, Channel 1–50, SourceMessageId 1–200, Content, ContentHash, ReceivedAt UTC, Status, Version; categoria/prioridade/Subject/ClassifiedAt/source/departamento quando válidos | Chave única `(CustomerId, Channel, SourceMessageId)`; hash divergente →409. Conteúdo e assunto nunca copiados à telemetria |
| ProcessingOperation (existente, adequar) | Id, ContactId, Stage classify/dispatch, Generation ≥1, Status, AttemptCount, NextAttemptAt, StartedAt, DeadlineAt fixo por geração, LeaseOwner/Until, FencingToken, Version, PolicyVersion, LastErrorCode sanitizado | Uma por `(ContactId, Stage, Generation)`; nova geração só pela recuperação autorizada existente. Deadline não reinicia no retry |
| ProcessingAttempt (novo registro durável) | Id, OperationId, AttemptNumber ≥1, FencingToken, StartedAt UTC, EndedAt nullable, Outcome running/succeeded/failed/interrupted, ErrorCode allowlist nullable, DurationSeconds nullable ≥0, TraceId/SpanId opcionais | Único `(OperationId, AttemptNumber)`; claim e criação atômicos. Encerramento condicionado ao fencing. Crash sem conclusão fica running até recuperação registrar interrupted; não fingir duração exata da chamada após crash |
| OperationalOccurrence (novo) | Id UUID, ContactId, Sequence monotônica, Stage receive/wait/classify/ai/apply/dispatch, Kind started/completed/failed/retryScheduled/reviewRequired/deliveryConfirmed/interrupted, OccurredAt UTC servidor, OperationId/AttemptId opcionais, DurationSeconds nullable, SafeReasonCode, TraceId/SpanId opcionais | Único `(ContactId, Sequence)` e Id; sequência persistida independentemente do handoff; escrita junto à mutação de negócio. Sem payload bruto, assunto ou identificador de cliente |
| Classification (projeção existente) | Category, Priority low/normal/high/urgent, ProposedDepartmentId, ClassifiedAt, Source automatic/human, CatalogVersion/ProblemId quando registrados; ReviewReasonCode adicional durável | Pode existir mesmo se Dispatch falhar; não fabricar classificação para resultado inválido. Confiança não exibida no chat mínimo |
| Dispatch (existente, adequar projeção) | Id, ContactId, DepartmentId, ExpectedContactVersion, Status pending/confirmed/failed, ConfirmedAt nullable, SafeFailureCode nullable | Criado uma vez no resultado; consumidor usa Id original; confirmação exige DepartmentWorkItem correspondente, não apenas evento recebido |
| DepartmentWorkItem (existente) | Id, DispatchId, ContactId, DepartmentId, categoria/prioridade/assunto operacional, CreatedAt UTC | Único DispatchId; inbox do ambiente demo. Inserção + confirmação + receipt em transação PostgreSQL |
| TraceContext (metadado novo opcional) | traceparent W3C válido ou null; tracestate apenas allowlist interna limitada; sem baggage | Em Operation, handoff, documento Mongo e referência transportada; ausente em eventos legados inicia novo trace vinculado por correlação de negócio |

Ocorrências novas não substituem eventos de integração e não tornam o sistema event-sourced. Guardar referência de trace por tentativa permite recuperar múltiplos traces para um protocolo. IDs não são dimensões de métricas.

## Transições

### Negócio e apresentação independentes

| Fato confirmado | Estado de classificação/UI | Encaminhamento |
|---|---|---|
| Ação local, sem HTTP conclusivo | enviado / aceite não confirmado | não autorizado |
| Commit de receive | aceito (`received`) | não autorizado |
| Claim da operação confirmado | em classificação (`analyzing`) | não autorizado |
| Resultado válido e Dispatch criado | classificado (`awaitingDispatch`) | aguardando confirmação |
| IA/revalidação exige revisão | pendente de revisão (`pendingReview`) + motivo seguro | pendente de revisão / não autorizado |
| Inbox + Dispatch confirmed committed | classificado, contato `forwarded` | encaminhado (não atendimento concluído) |
| Erro transitório de tentativa | mantém estado confirmado e tentativa falha; próximo horário quando registrado | não inferir entrega |
| Esgotamento/deadline/permanente committed | falhou com etapa se classificação; preservar classificação válida se entrega falha | falhou na entrega quando aplicável |
| Nova geração por recuperação externa | estado da nova geração confirmado; preservar histórico anterior | conforme novo fato, sem apagar confirmação antiga |
| GET falha/conexão perdida | estado anterior + atualização indisponível | inalterado |

`classificado` é projeção de resultado persistido, não enum Contact novo obrigatório. Nenhuma regressão por timestamp/evento antigo; snapshot usa revision monotônica da projeção operacional (muda mesmo quando Contact.Version não muda). Cursor da timeline é separado da versão do contato. Eventos repetidos são deduplicados por ID. Revisão pode revogar autorização de entrega, mas nunca apagar ocorrência de entrega já confirmada.

### Operações/tentativas

Pending → Running (claim CAS + tentativa); Running → Completed ao aplicar resultado; Running → Pending com retry agendado e tentativa failed/interrupted; Running → Failed ao esgotar/permanente/deadline. Suspended indica intervenção, não conclusão. Política v1 central: timeout IA 15 s, deadline por geração 120 s, máximo quatro tentativas totais, delays 2/10/30 s com jitter limitado a 20%, concorrência máxima 4. Não inventar nova política de DLQ. Erros permanentes não geram retry ilimitado; definir via classe/código controlado, nunca por texto de exception.

## Consistência, retenção e falhas

- Aceite reúne Contact, operação inicial, ocorrência e handoff na mesma transação. Resultado reúne classificação/revisão, fechamento da tentativa/operação, ocorrências e Dispatch/handoffs. Entrega reúne inbox/Dispatch/receipt/ocorrência. Atualização perdedora do fencing não publica sucesso.
- Início/fim IA são fatos operacionais, não promessa de atomicidade entre serviço externo e banco. Crash entre resposta externa e commit pode exigir outra chamada; resultado externo sem commit não aparece como classificado.
- Query usa snapshot consistente e escopo antes de retornar dados. Índices por contato+sequência, operação+tentativa, estado+nextAttemptAt e tempo+tipo suportam consultas; não escrever migrações nesta fase.
- Retenção acompanha contato e elimina dependências na ordem revisada, preservando agregados apenas se política permitir. Default atual 90 dias não autoriza dados reais. Demo só sintético; traces descartados no encerramento, logs no máximo mesmo prazo. Não remover registros de negócio para “limpar telemetria”.
