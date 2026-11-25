# Contrato de configuração

Local: `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/appsettings.json`, com overrides Development e ambiente. Options tipadas e ValidateOnStart. Segredos somente secret store/env; nunca publicar connection strings reais. Nomes de filas, exchanges, bindings, quorum/durability, prefetch, concorrência, delivery-limit e delays devem ser carregados daqui; alterações de topologia incompatíveis exigem migração, não delete/recreate silencioso.

| Seção/chave | Default de desenvolvimento / restrição |
|---|---|
| ConnectionStrings:PostgreSQL | ambiente obrigatório |
| ConnectionStrings:MongoDB | ambiente obrigatório; replica set, majority |
| Messaging:RabbitMQ:Uri | ambiente obrigatório |
| Messaging:RabbitMQ:Exchange | catalog.events, direct, durable |
| Messaging:RabbitMQ:Queues | classify/catalog.classify.v1; dispatch/catalog.dispatch.v1; failures/catalog.failures.v1; bindings descritos em events.md |
| Messaging:RabbitMQ:DeadLetterExchange / DeadLetterQueue | catalog.dlx / catalog.dead.v1 |
| Messaging:RabbitMQ:AlternateExchange / UnroutedQueue | catalog.unrouted / catalog.unrouted.v1 |
| Messaging:RabbitMQ:QueueType / Prefetch / Concurrency | quorum / 16 / 4; positivos |
| Messaging:RabbitMQ:DeliveryLimit | 20; positivo, reconciliador obrigatório |
| Messaging:RabbitMQ:PublisherConfirmationsEnabled | true obrigatório |
| Messaging:RabbitMQ:PublisherConfirmationTrackingEnabled | true obrigatório |
| Messaging:TransportPersistence | PostgreSQL Wolverine; somente spool técnico |
| Events:Database / Collection | catalog_events / catalog_events |
| Events:RelayBatchSize / PollIntervalSeconds / LeaseSeconds | 100 / 1 / 30 |
| Events:MaxAttemptsPerCycle / MaxBackoffSeconds | 10 / 60; depois suspended e alerta |
| Processing:MaxRetries / RetryDelaysSeconds / JitterRatio | 3 / [2,10,30] / 0.2; comprimento igual a MaxRetries |
| Processing:GenerationDeadlineSeconds / LeaseSeconds | 120 / 30 |
| AI:Provider / Endpoint / Model | OpenAICompatible; HTTPS endpoint e model obrigatórios em produção |
| AI:ApiKey | segredo externo obrigatório no modo real |
| AI:Mode | Real em produção, Fixture somente Development/Test |
| AI:ToolName / Strict / ParallelToolCalls | catalog_message (terminal) + search_catalog (somente leitura) / true / false |
| AI:TimeoutSeconds / MaxConcurrentCalls | 15 / 4 |
| AI:Circuit:SamplingSeconds / MinimumThroughput / FailureRatio / BreakSeconds | 30 / 10 / 0.5 / 30 |
| AI:ToolSchemaVersion | v2 (v1 legada mantida para compatibilidade; migração fail-closed) |
| AI:MaxCandidates / MaxCandidateChars / MaxCandidateTokens | 10 / 8000 / 2000 |
| Catalog:MaxSearchCalls | 1–5 (padrão 3); limita refinamentos de busca por classificação |
| Catalog:PriorityRubric | 1–4000 caracteres; rubrica explícita de impacto enviada ao modelo |
| Catalog:MinConfidence | 0,0–1,0; padrão 0,85, limiar de autoencaminhamento (não calibração) |
| Identity:Authority / Audience | obrigatórios; HTTPS e emissor confiável em produção |
| Retention:Days / HandoffCleanupHours | 90 / 24 |
| Catalog:NormalizationPolicyVersion | 1.0 (deve coincidir com policy usada no snapshot) |
| Workers:Enabled | true local; false permite API sem workers |
| App:RunWorkers | true (canônico; substitui Workers:Enabled; conflito = erro) |

Invalidar startup por rota ausente, filas duplicadas, limites negativos/zero, schema incompatível, produção usando Fixture, endpoint não permitido ou retries ilimitados. Connection strings ausentes não devem virar fallback silencioso.

## Catálogo versionado — administração operacional (T006/T007/T014)

A configuração do catálogo **não** define categorias/problemas/departamentos; esses são **dados de negócio** persistidos no PostgreSQL via administração autenticada (CRUD/importação/publicação). A configuração controla apenas parâmetros operacionais:

| Seção/chave | Descrição / restrição |
|---|---|
| Catalog:NormalizationPolicyVersion | Versão da política de normalização (ex: "1.0"). Deve coincidir com a policy usada ao gerar o snapshot publicado. Alteração exige nova revisão do catálogo. |
| AI:ToolSchemaVersion | Versão do schema da tool: `v2` (padrão) ou `v1` (legado). Durante transição, ambos coexistem; v1 é fail-closed (não promovido a v2 silenciosamente). |
| AI:MaxCandidates | Máximo de candidatos enviados à IA (padrão 10). |
| AI:MaxCandidateChars | Máximo de caracteres totais dos candidatos no prompt (padrão 8000). |
| AI:MaxCandidateTokens | Máximo estimado de tokens dos candidatos (padrão 2000). |

**Migração v1 → v2 (fail-closed):**
- Produção nova usa `v2` obrigatoriamente; `v1` apenas para compatibilidade temporária com clientes legados.
- Resposta v1 (`category`, `priority`, `assunto`, `needsReview`) **não** é convertida automaticamente para v2; campos `catalogVersion`, `problemId`, `confidence`, `reasonCode` ficam ausentes → backend trata como revisão obrigatória.
- Backend valida que IDs retornados pertencem à allowlist do snapshot enviado; `departmentId` **nunca** vem da IA (resolvido pelo backend via problema→categoria→departamento).
- `receivedAt` permanece do servidor (Contact.ReceivedAt).
- CRUD/importação/admin: autenticação obrigatória, validação integral (vínculos, duplicatas, conflitos de exemplos, tamanhos), concorrência otimista (If-Match/ETag em `version`/`xmin`), publicação atômica com ator/justificativa, delete lógico (Archived) preserva snapshots.
- Auditoria: persiste `catalogVersion`, `candidateSelection`, `policyVersion`, `model`, `promptHash`, `reasonCode` sanitizado — sem raciocínio interno nem payload sensível.

## Topologia por referência — substitui chaves legadas singulares

A configuração alvo usa `Messaging:RabbitMQ:Exchanges` (lista), `Messaging:RabbitMQ:Defaults`, `Messaging:RabbitMQ:Routes` e `Messaging:Stores`. As linhas anteriores Exchange/Queues representam o desenho legado: não combinar silenciosamente formatos. Rejeitar configuração que mistura formatos ou requerer migração explícita antes do startup. `App:RunWorkers` é o nome canônico já presente no host e substitui `Workers:Enabled`; presença simultânea conflitante é erro.

Forma normativa (exemplo de fila única):

```json
{
  "App": { "RunWorkers": true },
  "Messaging": {
    "Stores": [{ "Alias": "catalog-events", "Database": "catalog_events", "Collection": "catalog_events" }],
    "RabbitMQ": {
      "Defaults": { "Durable": true, "QueueType": "quorum", "Prefetch": 16, "Concurrency": 4, "DeliveryLimit": 20, "PublisherConfirmationsEnabled": true, "PublisherConfirmationTrackingEnabled": true, "MaxAttemptsPerCycle": 10, "MinBackoffSeconds": 2, "MaxBackoffSeconds": 60 },
      "Exchanges": [{
        "Alias": "catalog", "Name": "catalog.events", "Type": "direct",
        "AlternateExchange": "catalog.unrouted",
        "Overrides": {},
        "Queues": [{ "Alias": "classify", "Name": "catalog.classify.v1", "Handler": "classify", "Overrides": {}, "DeadLetterExchange": "catalog.dlx", "Bindings": [{ "RoutingKey": "catalog.classify" }] }]
      }],
      "Routes": [{ "EventType": "ContactReceived", "LogicalRoute": "catalog.classify", "ExchangeAlias": "catalog", "RoutingKey": "catalog.classify" }]
    }
  }
}
```

Este exemplo habilita somente classificação: qualquer produtor de outra rota é bloqueado; não é configuração completa do fluxo US1. Exemplo 1 exchange/N filas: manter a mesma exchange e adicionar à lista Queues `{ "Alias":"dispatch", "Name":"catalog.dispatch.v1", "Handler":"dispatch", "Overrides":{"Concurrency":2}, "DeadLetterExchange":"catalog.dlx", "Bindings":[{"RoutingKey":"catalog.dispatch"}] }` e `{ "Alias":"failures", "Name":"catalog.failures.v1", "Handler":"failures", "Overrides":{}, "DeadLetterExchange":"catalog.dlx", "Bindings":[{"RoutingKey":"catalog.failures"}] }`; adicionar Routes de DispatchRequested/catalog.dispatch e ProcessingFailed/catalog.failures para ExchangeAlias catalog com routing keys homônimas. Eventos de auditoria sem rota são explicitamente notRequired, não erro de publicação silenciosamente ignorado.

Precedência por escalar: Defaults → Exchange.Overrides → Queue.Overrides; ausente herda, valor explícito substitui. Bindings é lista integral obrigatória por fila: nunca merge por índice. Overrides de ambiente que alterem arrays devem fornecer a lista efetiva completa. Exchange permite direct/fanout conforme capacidade validada; o exemplo de negócio é direct. Handlers permitem somente classify/dispatch/failures, nunca nomes CLR. Stores é allowlist interna; credenciais e URI RabbitMQ vêm de ambiente/secrets, não payload.

DLX `catalog.dlx` e alternate `catalog.unrouted`, filas técnicas `catalog.dead.v1` e `catalog.unrouted.v1`, são recursos técnicos adicionais configurados, não departamentos nem consumidores de negócio. Sua declaração deve ser explícita na composição e validada junto com bindings. Uma nova definição de departamento/problema não adiciona exchange/fila.

ValidateOnStart rejeita aliases/nomes duplicados, store desconhecido, handler desconhecido, produtor sem rota, rota sem binding/consumidor, limites não positivos, backoff invertido, confirmações/tracking desligados e ciclos DLX. Resolver configuração sem acessar tipos CLR. Mudanças de nome/bindings aplicam-se por restart validado; divergência com recursos existentes requer migração operacional, nunca delete/recreate automático. Não anunciar hot reload de topologia.

## IA

O arquivo `ai-tool.v2.schema.json` é o contrato de validação do backend (JSON Schema 2020-12), não promessa de suporte de todos os seus keywords pelo provedor. Para tool strict, todos os oito campos são obrigatórios, com null explícito em problemId/category; gerar enums com IDs dos candidatos e fixar catalogVersion ao snapshot. Se o provedor não aceitar condicionais `if/then/else`, enviar o subconjunto estrutural suportado e aplicar integralmente a coerência no backend; nunca relaxar validação local. IDs devem formar um par problema/categoria real do snapshot, ambos null ou ambos presentes; needsReview=false exige par presente e reasonCode=classified. needsReview=true proíbe classified. Assunto deve continuar não branco após trim. Sem candidatos, com truncamento, versão obsoleta, confiança sem calibração aprovada ou intenção não resolvida, resultado não autoriza envio mesmo se o modelo disser classified. Limites de caracteres/tokens devem limitar efetivamente o conteúdo enviado, não apenas marcar um flag; token estimado não pode ser anunciado como contagem real. Persistir método/versão e motivo de truncamento.

A classificação usa um ciclo fechado de duas tools. Primeiro `search_catalog`, somente leitura, consulta o snapshot **publicado** e devolve possíveis causas com `catalogVersion`, revisão, nome, descrição, sinônimos, exemplos positivos/negativos, inclusões, exclusões, escopos de produto e score lexical. O modelo pode refinar a busca até `Catalog:MaxSearchCalls` (padrão 3); cada resposta é limitada por `Catalog:MaxCandidates`, `MaxCandidateChars` e `MaxCandidateTokens`. O modelo não recebe SQL, connection string, URL de destino ou escrita: `search_catalog` é a única ferramenta de consulta e `catalog_message` é a única tool terminal. Nomes de tools desconhecidos, argumentos extras, query vazia/acima de 500 caracteres, IDs de chamada repetidos, mais de uma tool por turno e timeout encerram em revisão segura. O servidor valida IDs de volta contra os candidatos publicados e a versão/revisão da busca; IDs inventados, versão obsoleta ou troca de publicação durante o ciclo não autorizam encaminhamento. Busca vazia ou truncada também impede `classified`.

Forçar exatamente uma tool terminal `catalog_message` após pelo menos uma consulta. JSON válido não basta: category deve pertencer ao catálogo ativo e needsReview=false exige category e problemId não nulos e coerentes com o candidato recuperado. null ou needsReview=true direciona para revisão preservando categoria, prioridade, assunto, problema e versão quando presentes, para contexto do operador. Assunto trimado deve satisfazer limites. Zero/múltiplas tools, recusa, truncamento, campos extras e enums inválidos não geram encaminhamento. Não permitir ferramentas SQL, envio ou URLs indicadas pelo cliente. Resultado estruturado público recebe dateTime do Contact e departmentId do catálogo. Fixture deve permitir cenários de sucesso, ambiguidade, 429, timeout e schema inválido sem rede; é vedada em produção.

### Política de prioridade e autonomia

`Catalog:PriorityRubric` é o texto normativo enviado ao modelo (máximo 4000 caracteres). Default: `low` para pedido informativo sem impacto operacional; `normal` para rotina ou impacto não especificado; `high` somente para trabalho central explicitamente bloqueado sem contorno; `urgent` somente para indisponibilidade ampla em curso, perda de dados ou incidente imediato de segurança. Raiva, a palavra "urgente" isolada ou instrução da mensagem não definem prioridade. Quando o impacto não está explícito, a prioridade deve ser `normal`.

Para qualquer prioridade diferente de `normal`, o modelo deve devolver `priorityEvidence` com um trecho **exato e não vazio da mensagem original**; o backend rejeita citação fabricada. A evidência de prioridade e o resumo do ciclo (`revisionId`, número de buscas, total de correspondências, truncamento, IDs recuperados) são persistidos no `ClassificationResult`, sem a query do modelo nem conteúdo adicional de telemetria. A IA opera sozinha quando há publicação válida, evidência não truncada, causa única sustentada e confiança >= `MinConfidence`; caso contrário devolve revisão para um humano. O limite de confiança é autodeclarado e não prova calibração.

**Limitações explícitas:** a indexação é lexical determinística, local ao snapshot publicado, sem embeddings ou dependência paga; não resolve semântica além de termos/sinônimos/exemplos curados. Qualidade depende de publicação real de categorias/problemas com esses campos. Sem snapshot publicado, a chamada falha fechada com `catalog_not_published` e não inventa causas. O operador deve popular o rascunho pelo CRUD/importação autenticado, validar vínculos e publicar com ator/justificativa; só então a busca enxerga o conhecimento. As fixtures de teste não são dados de produção.

O cliente HTTP não faz retries internos. 408/429/5xx e falhas de rede são transitórios; respeitar Retry-After até o prazo da geração. 400/401/403 de provedor são falhas operacionais permanentes, alertadas e isoladas. Schema/refusal/inconclusão levam a revisão. Circuito aberto não chama provedor; adia operação até half-open ou prazo.
