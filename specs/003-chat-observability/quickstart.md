# Quickstart — validação executável (artefatos futuros)

Este guia descreve cenários que poderão ser rodados após a implementação. **Nenhum comando funciona hoje**; rotule-os como `FUTURE:` quando executar. Pré-condições, comandos e resultados esperados. Não há tarefas.md, tasks, implementação ou branch de feature neste planejamento.

## Pré-condições (ambiente de demonstração isolado)

1. Infraestrutura: `deploy/compose.yml` + overlay `deploy/chat-observability.compose.yml` (PostgreSQL, MongoDB replica set, RabbitMQ, secrets externos, OTel Collector + Jaeger). Portas loopback apenas; sem volumes compartilhados com stack raiz. `POSTGRES_PASSWORD_FILE`, `MONGO_PASSWORD_FILE`, `MONGO_KEYFILE_PATH`, `RABBITMQ_PASSWORD_FILE` existentes e acessíveis.
2. Catálogo multidepartamental publicado e versão conhecida (ex.: `v1.0.0`); departamentos isolados de demo ativos e com inbox única.
3. Provider IA real configurado: `AI:Mode=OpenAiCompatible`, `AI:OpenAiCompatible:Endpoint`, `Model`, `ApiKey` (se necessário), `TimeoutSeconds=15`, `MaxConcurrency=4`. Fixture recusado. Sem configuração → WebAPI recusa POST /contacts e GET /simulator/context com 503.
4. Identidades de teste:
   - Demonstrador: JWT `sub="demo-user-1"`, `customer_id="demo-cust-1"`, `role="simulator"`, sem `department_ids`.
   - Operador global: `role="operator"` + `department_ids` vazio (acesso global explícito).
   - Operador restrito: `role="operator"`, `department_ids=["dept-demo-1"]`.
   Tokens emitidos externamente, não por esta aplicação. Sem credenciais privilegiadas na UI.
5. Configuração WebAPI: `App:Role=Api`, `App:RunWorkers=true`, `Security:Jwt` completo, `Messaging:Topology` com exchanges/queues de demo. Workers rodando (Scheduler, Relay, OutboxDispatcher, Retention). `RetentionOptions.ContactRetentionDays=90` mantém dados da demo.
6. Build/publish aplicado; migrações PostgreSQL executadas (`dotnet ef database update` ou container `init`). Lockfiles `packages.lock.json` validados.

Arquivos de configuração de teste e secrets **não** versionados; passado por variáveis de ambiente/arquivos no CI/CD do responsável.

## Cenários

### S1 — Contexto e envio único (US1.1, US1.5, FR-001, FR-009)

```bash
FUTURE: # Obter JWT de teste (fornecido externamente)
export DEMO_JWT="eyJ..."
FUTURE: # Verificar contexto
curl -H "Authorization: Bearer $DEMO_JWT" http://localhost:5000/api/v1/simulator/context
# 200 {aiMode:"real", demoEnvironment:true, syntheticOnly:true, realProviderConfigured:true}
FUTURE: # Enviar mensagem sintética (1–10.000 chars, não só whitespace)
curl -X POST -H "Authorization: Bearer $DEMO_JWT" -H "Content-Type: application/json" \
  -d '{"channel":"simulator","sourceMessageId":"'$(uuidgen)'","content":"Minha fatura não chegou"}'
  http://localhost:5000/api/v1/contacts
# 202 {contactId:"<uuid>",status:"received",receivedAt:"..."} Location=/api/v1/contacts/<uuid>
# Body armazenado localmente com sourceMessageId + contactId + estado "aceiteNãoConfirmado"
```

Resultado esperado: contato criado, handoff gerado, operação inicial persistida, 202. Sem JWT →401; sem role/permissão simulator →403; configuração real ausente →503; validação de conteúdo →422; hash divergente mesma identidade →409. UI verifica contexto antes de habilitar botão enviar.

### S2 — Polling e estados (US1.1–4, FR-003, FR-004)

```bash
FUTURE: export CID="<contactId do passo anterior>"
FUTURE: # Poll a cada 1 s (uma requisição em voo). Exemplo até 60 s:
for i in {1..60}; do
  curl -s -H "Authorization: Bearer $DEMO_JWT" \
    "http://localhost:5000/api/v1/contacts/$CID/observation" | jq .
  sleep 1
done
```

Sequência esperada (ordem garantida por Sequence, não timestamp):
1. `businessStatus:"received"` (confirmado), `classification:null`, `dispatch.status:"notAuthorized"`, ocorrências `receive.started`, `receive.completed`.
2. `businessStatus:"analyzing"` (claim confirmado), ocorrência `classify.started` (operações/tentativa).
3a. IA retorna válido: `classification:{category,priority,proposedDepartmentId,classifiedAt,source:"automatic"}`, `businessStatus:"awaitingDispatch"`, ocorrência `ai.completed`, `apply.completed`, `dispatch.status:"awaitingConfirmation"`.
3b. IA retorna revisão: `review:{reasonCode}`, `businessStatus:"pendingReview"`, `dispatch.status:"pendingReview"`, ocorrência `reviewRequired`.
4. Entrega: `businessStatus:"forwarded"`, `dispatch.status:"forwarded"`, `dispatch.confirmedAt`, `dispatch.departmentId`, ocorrência `deliveryConfirmed`.
5. Falha terminal: `businessStatus:"failed"`, `failure:{stage,reasonCode,terminal:true}`, ocorrência `interrupted`/`failed` com razão sanitizada; `classification` preservada se já válida.

UI mantém último estado confirmado e aviso se GET falhar; não regredir nem concluir por tempo. Meta SC-002: ≥95% das mudanças visíveis em ≤5 s após disponíveis para consulta.

### S3 — Repetição idempotente e recuperação (US3.1, FR-010)

```bash
FUTURE: # Perder confirmação HTTP (simular: não ler body 202) e repetir com MESMO sourceMessageId
curl -X POST -H "Authorization: Bearer $DEMO_JWT" -H "Content-Type: application/json" \
  -d '{"channel":"simulator","sourceMessageId":"MESMO_ID_ANTERIOR","content":"Minha fatura não chegou"}'
  http://localhost:5000/api/v1/contacts
# 200 {contactId:"<uuid mesmo>",status:"received",receivedAt:"..."} sem novo contato
```

Novo conteúdo com mesmo ID →409 conflito. Repetição depois de aceite confirmado não cria novo. UI: botão “Repetir” reaproveita identidade; “Novo contato” gera novo UUID.

### S4 — Falha transitória, retry, deadline (US3.2, FR-011)

1. Induzir indisponibilidade temporária do provider (ex.: derrubar endpoint ou rede). Aguardar até que operação registre falha, retry agendado e nova tentativa (jitter ≤20%). Observar ocorrências: `classify.failed` (transitório) → `classify.retryScheduled` → nova `classify.started`. Tentativa anterior preservada com `reasonCode` e `durationSeconds` nulo se crash sem fim conhecido.
2. Após esgotar 4 tentativas totais (1 inicial + 3 retries) ou exceder 120 s deadline da geração: `failure:{terminal:true,reasonCode:"max_retries_exceeded|deadline_exceeded"}` e estado `failed`. Não reiniciar nova geração pelo chat; apenas operador autorizado via endpoint existente de reprocessamento.
3. Operador executa reprocessamento autorizado (endpoint existente) → nova geração, nova operação, histórico anterior preservado. Chat apenas consulta.

Meta SC-003: operador localiza etapa atual/causa em 18/20 contatos adversos em ≤2 min.

### S5 — Reconexão sem reenvio (US3.4, FR-012, SC-004)

```bash
FUTURE: # Simular queda de rede: interromper polling, aguardar >5 s, retomar
# UI: último estado confirmado permanece, banner "atualização indisponível"
# Ao reconectar: GET imediato, sem POST
```

Dez repetições com resposta perdida e dez reconexões não criam contatos adicionais. Contagem de contatos antes/depois igual.

### S6 — Segurança e privacidade (US1.6, US2.4, FR-008, FR-009, SC-005)

```bash
FUTURE: # Injetar marcadores sintéticos (não dados reais)
curl -X POST ... -d '{"channel":"simulator","sourceMessageId":"'$(uuidgen)'","content":"CPF 123.456.789-00 SENHA supersecreto TOKEN xyz"}'
# Após fluxo: inspecionar Jaeger UI, logs stdout/arquivos, métricas Prometheus /metrics
# Buscar strings: "123.456.789-00", "supersecreto", "xyz" — ZERO ocorrência
# Buscar protocolo em métricas labels — ZERO
# Tentar consultar protocolo de outra identidade →404
# Tentar acessar /operations/indicators com demonstrador →403
```

Logs/exceções de bibliotecas também devem ser filtrados. `SafeReasonCode` allowlist aplicado.

### S7 — Indicadores operacionais (US2.3, FR-007, SC-006)

```bash
FUTURE: export OP_JWT="<operador global>"
FUTURE: from="2026-11-24T10:00:00Z" to="2026-11-24T11:00:00Z"
FUTURE: curl -H "Authorization: Bearer $OP_JWT" \
  "http://localhost:5000/api/v1/operations/indicators?from=$from&to=$to"
```

200 com definição/unidade/período/dimensões. Comparar `acceptedContacts` vs `SELECT count(*) FROM contacts WHERE received_at BETWEEN ...` e demais. Contatos ≠ tentativas. Sem dimensão individual ou acurácia.

### S8 — Indisponibilidade observacional (US2.5, FR-013, SC-007)

```bash
FUTURE: # Derrubar Collector/Jaeger; manter WebAPI/Workers/PostgreSQL
FUTURE: # Enviar 10 contatos; confirmar aceite/classificação/encaminhamento via API operacional
FUTURE: # Consultar /contacts/{id}/observation → evidenceStatus:"unavailable" ou "partial"
FUTURE: # Consultar /operations/indicators → dados exatos dos registros
```

Negócio prossegue; telemetria ausente não bloqueia, nunca reportada como sucesso/fracasso do contato.

### S9 — Telemetria de operador (traces)

```bash
FUTURE: # Operador autenticado consulta traces do contato
curl -H "Authorization: Bearer $OP_JWT" \
  "http://localhost:5000/api/v1/operations/contacts/$CID/telemetry"
# 200 {evidenceStatus:"available",traces:[{traceId,viewerPath}]}
# viewerPath abre Jaeger via proxy autenticado que verifica ownership trace vs contato
# Operador restrito só vê traces de contatos do seu department
```

Sem proxy, Jaeger não acessível externamente. Múltiplos traces por contato (tentativas/recuperação) são válidos.

## Matriz de validação (gate de entrega)

| Critério | Como conferir | Passa se |
|---|---|---|
| Build | `dotnet build` (Release) | 0 erros, 0 avisos novos |
| Unitários | `dotnet test tests/UnitTests` | 100% passam, coverage nova lógica |
| Contratos | `dotnet test tests/ContractTests` | API atual + novas projeções; 401/403/404/422/503 certos; schema eventos compatível; trace context opcional |
| Integração | `dotnet test tests/IntegrationTests` (infra real) | Transações/concorrência/receipt, janela crash/lease, recuperação, provider real ≠ fixture |
| Browser manual | 5 demonstradores, 30 contatos, 20 adversos | SC-001 a SC-007 medidos, relatório com evidências |
| Privacidade | Injetar marcadores, inspecionar Collector/Jaeger/logs/métricas | Zero vazamento SC-005 |
| Telemetria ausente | Derrubar Collector/Jaeger, rodar 10 contatos | SC-007 conservado, evidenceStatus explícito |
| Lockfiles | `dotnet restore --locked-mode` | Sem flutuação de versão |

Entrega só declarada quando **todos** os gates passam, exceções aprovadas por escrito com risco e plano. Build e testes relevantes devem passar antes de entregar.

## Scripts de conveniência (futuro)

- `scripts/start-chat-demo.ps1`: sobe overlay, aguarda health, semeia catálogo, inicia WebAPI+Workers, imprime URLs/tokens.
- `scripts/stop-chat-demo.ps1`: derruba stack, limpa volumes de demo, remove traces Jaeger.
- `scripts/validate-chat-observability.ps1`: roda S1–S9 automatizado (exceto UI), imprime PASS/FAIL.

Scripts não versionam segredos; usam arquivos externos `*.env.demo` excluídos do git. Não são parte obrigatória do aceite, apenas apoio.

## Observações

- Não há tarefas.md, migrações, código, deploy ou branch neste planejamento. Fase 2 = especificação de tarefas coerente antes de implementar.
- Validação não executa aqui; relatório de entrega registra verificações não executadas explicitamente.
- Dados reais não são escopo; configuração de retenção de 90 dias não autoriza uso real sem política aprovada. Demo apenas sintético.