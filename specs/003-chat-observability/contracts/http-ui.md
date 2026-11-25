# Contratos HTTP e UI — propostos, salvo indicação de existente

Base `/api/v1`; JSON camelCase; horários ISO-8601 UTC. HTTPS fora de loopback. Bearer JWT validado pelo servidor (`sub`, `customer_id`, `role`, `department_ids`). Nunca receber CustomerId do corpo. Respostas com dados: `Cache-Control: no-store`; erros ProblemDetails com código seguro, sem conteúdo/stack. 401 sem autenticação, 403 permissão ausente; consulta de protocolo inexistente ou fora do escopo sempre 404 indistinguível.

## Existente: POST /contacts

Corpo: `{channel, sourceMessageId, content}`. Chat usa `channel="simulator"`; não é fronteira de segurança. Validações no data-model. 202 novo, 200 replay com mesmo conteúdo; `{contactId,status,receivedAt}`, Location `/api/v1/contacts/{id}`. 409 identidade reutilizada com conteúdo divergente; 422 validação; 413 limite HTTP 64 KiB; 400 JSON inválido. Mesma identidade e hash conserva protocolo inclusive concorrência. Conflitos concorrentes devem ser mapeados consistentemente, não 500 genérico.

POST demo só permitido em ambiente explicitamente isolado, real provider configurado, identidade teste autorizada. Sem configuração real: 503 `demo_real_provider_unavailable`, nenhum fallback fixture. Se IA cair após aceite, o fluxo registra tentativa/falha normalmente: não desfazer aceite. Preservar canal existente e instrumentá-lo também.

GET `/contacts/{id}` existente continua retornando detalhe com ETag de Contact.Version. Cliente proprietário consulta detalhe; lista global não é habilitada ao demonstrador. `/contacts/{id}/history` existente permanece operacional, mas deve validar escopo por contato ANTES de acessar Mongo; não reaproveitar seus detalhes livres como timeline do chat.

## Novo: GET /simulator/context

Exige JWT e permissão `simulator` mais customer_id. 200 `{sessionSubject, aiMode:"real", demoEnvironment:true, syntheticOnly:true, dispatchTarget:"isolatedDepartmentInbox", realProviderConfigured:true}`; não retorna endpoints, secrets ou claims privilegiadas. `sessionSubject` só para delimitar sessão local, nunca label. Configuração não comprova saúde do provider; mensagem explica possibilidade de indisponibilidade/custo. Fixture/mode desconhecido/configuração não isolada →503, desabilitar envio. Token externo de teste não privilegiado permanece apenas em memória. Em Development sem JWT não habilitar esse endpoint de demo.

## Novo: GET /contacts/{id}/observation?afterSequence=0&pageSize=100

Proprietário de teste autorizado ou operador no escopo. Agente só com departamento autorizado; departamento vazio nega acesso. Operador global exige role explicitamente global; caso contrário restringir department_ids e não expor não roteados. A mesma regra deve proteger detalhe/histórico/observação. Não dar acesso ao Jaeger diretamente ao cliente.

200 snapshot consistente:
- `contactId`, `revision` (monotônica para toda projeção, não só Contact.Version), `confirmedAt`, `businessStatus` (wire existente).
- `classification`: null ou `{category,priority,proposedDepartmentId,classifiedAt,source}`; sem subject/confidence.
- `review`: null ou `{reasonCode}` sanitizado.
- `dispatch`: `{status:notAuthorized|pendingReview|awaitingConfirmation|forwarded|failed, departmentId?,confirmedAt?,failureCode?}`.
- `failure`: null ou `{stage,reasonCode,terminal}`; falha transitória em ocorrência não sobrescreve resultado.
- `occurrences`: `{id,sequence,stage,kind,occurredAt,operationId?,generation?,attemptNumber?,durationSeconds?,outcome,reasonCode?}`.
- `nextSequence`, `hasMore`, `historyComplete` (false para legado/incompleto), `telemetryEvidence`: `notRequested` para cliente; operador usa endpoint abaixo.

pageSize 1–100; cursor negativo/inválido →422. Paginar até hasMore=false. Conteúdo original já está no histórico local/detalhe autorizado, não replicado nesta resposta. PostgreSQL indisponível →503; manter último snapshot com aviso. Mongo/Jaeger indisponíveis não impedem resposta operacional.

## Novo: GET /operations/contacts/{id}/telemetry

Somente operador com escopo do contato. Autorizar antes de consultar backend. 200 `{contactId,evidenceStatus:available|partial|unavailable|notFound,checkedAt,traces:[{traceId,attemptId?,viewerPath?}]}`. Múltiplos traces por contato são válidos. `available` requer leitura efetiva, não mero traceId persistido; ausência não prova que processamento não ocorreu. Timeout limitado do backend retorna evidenceStatus unavailable, sem bloquear status de negócio. Não retornar URLs arbitrárias; viewerPath allowlist same-origin protegido. Proxy do viewer deve autorizar traceId contra contato, sem abrir pesquisa global para operador restrito. Viewer global somente operador global; nenhuma porta externa pública de Jaeger/Collector.

## Novo: GET /operations/indicators?from={UTC}&to={UTC}

Somente operador global do ambiente demo; demais 403. Intervalo `[from,to)`, from<to, máximo 24 h, timestamps obrigatórios; fora do limite 422. Fonte: registros PostgreSQL committed, não soma de logs.

200 `{from,to,source:"operationalRecords",acceptedContacts,classifiedContacts,failedAttempts,retryAttempts,stageDurations:[{stage,unit:"seconds",count,sum,min,max}],units:{acceptedContacts:"contacts",classifiedContacts:"contacts",failedAttempts:"attempts",retryAttempts:"attempts"}}`.

Accepted por ReceivedAt; classified conta contatos distintos com resultado automático válido confirmado no intervalo (revisão pendente excluída; reclassificação do mesmo contato conta uma vez no intervalo). FailedAttempts conta tentativas encerradas failed/interrupted naquele intervalo. RetryAttempts conta tentativas realmente iniciadas após a primeira da mesma geração (agendamento não conta; nova geração primeira tentativa não é retry). Durações por etapas encerradas no intervalo, sem duração fabricada para crash sem fim conhecido; null quando count=0. Não há porcentagem de acerto/confiança ou dimensão individual. Janela/definições visíveis ao operador.

## UI mínima e reconexão

- Entrada textarea, enviar, novo contato, consultar protocolo e sair. Mensagem sintética exibida como texto, nunca HTML; nenhuma resposta conversacional inventada.
- Enviar marca ação local; 202/200 confirmam aceite. Timeout de POST indica “aceite não confirmado”; botão repetir conserva identidade e conteúdo, não cria outra intenção. Nova intenção explícita recebe novo ID. Sem reenviar automaticamente após recuperar conexão.
- Poll a cada 1 s, uma requisição em voo, abortar ao sair; cursor por contato; mesclar ocorrências por ID/sequence e ignorar snapshots revision menor. Manter estado e aviso ao falhar. Ao retomar aba/rede, consultar imediatamente, sem POST.
- Refresh perde histórico efêmero/token; informar para consultar protocolo conhecido após reautenticação, não reproduzir envio desconhecido. Limpar todos os dados da sessão anterior antes de aceitar novo token. Meta SC-004 cobre dez reconexões e reenvios confirmáveis, não persistência secreta do token.
- Resultado mostra categoria/prioridade/departamento proposto, revisão, encaminhamento separado e tentativas. Falha de entrega conserva classificação. Tempo decorrido nunca produz estado terminal.
- Não há botões de review/reprocess/DLQ, administração, precisão, confiança ou ordenação financeira.
