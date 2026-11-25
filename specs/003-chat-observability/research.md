# Phase 0 — decisões técnicas e evidências

Data: 2026-11-24. Pesquisa estática; nenhum serviço/experimento de produto executado. Duas solicitações de pesquisa via `@agent` foram emitidas (telemetria e pipeline/auth); não houve resultado verificável nem ferramenta de spawn no catálogo do harness. As conclusões abaixo foram verificadas diretamente, não atribuídas a subagentes.

## R1 — Frontend e autenticação

**Decisão**: página nativa same-origin, polling 1 s, bearer JWT de cliente sintético em memória; nenhum token de operador, API key de IA ou signing key no browser. Endpoint de contexto valida identidade/configuração antes do envio. Operator usa consulta protegida separada, nunca o token do chat.
**Motivo**: uma tela e nenhuma memória conversacional; dispensa Node, bundler, CORS e servidor adicional. JWT já é suportado. DevelopmentHeader é falsificável por design e não é aceito como validação de segurança demonstrativa.
**Alternativas**: React/Blazor adicionam toolchain sem benefício; SignalR/SSE acrescentam recuperação de stream e auth, enquanto polling atende meta pequena; BFF/cookie exigiria sessão e proteção CSRF novas, desnecessárias ao demo interno.
**Fontes locais**: `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Infrastructure/AuthenticationSetup.cs`, `Controllers/ApiControllerBase.cs`, `Controllers/ContactsController.cs`, `Configuration/WebApiConfiguration.cs`; `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Security/IdentityAdapter.cs`. Pipeline mapeia controllers, não os endpoints minimal legados.

## R2 — Fonte de verdade operacional

**Decisão**: projetar contato/classificação/Dispatch/operação junto a ocorrências duráveis PostgreSQL. Uma sequência independente por contato cresce na mesma transação do fato. Não usar timestamps para resolver ordem; não reutilizar MAX de handoffs removíveis para o novo histórico.
**Motivo**: Mongo history assíncrono pode atrasar e não tem todas as tentativas; spans podem ser descartados. `GetContactHistory` hoje restringe papel mas não verifica ownership por contato; não habilitar esse histórico bruto para clientes.
**Alternativas**: reconstrução de Jaeger não atende SC-007; adicionar Elasticsearch ou event-sourcing completo duplica infra. Guardar apenas último erro apaga US2.2.
**Fontes**: `src/core/LozefMessageCatalogService.Core.Application/Queries/GetCatalog.cs`, `UseCases/ReceiveContact.cs`, `UseCases/ClassifyContact.cs`; `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/PostgreSQL/ContactQueryRepository.cs`, `ContactRepository.cs`; `src/adapters/LozefMessageCatalogService.Adapter.Workers/Workers/EventHandoffRelay.cs`.

## R3 — Pipeline real e reparos indispensáveis

**Decisão**: criar operação inicial junto ao aceite; alinhar scheduler à política central existente v1; tornar tentativas auditáveis; registrar início e terminalização; harmonizar payload produtor/consumidor e entrega pelo dispatchId original. Não alterar critérios de classificação. Duração do lease pode permanecer 30 s, com timeout IA 15 s da política, deadline de geração 120 s e no máximo 4 tentativas totais (3 retries, 2/10/30 s + jitter limitado).
**Motivo**: busca por `ProcessingOperation.Create` no código encontra criação em reprocessamento, não no receive; `ContactReceived` é informativo. Scheduler tem delays 2/10/30/60 e contagem na recuperação; `Claim` reinicia deadline. Esses comportamentos não comprovam a política documentada. `ClassifyContact` e `CatalogEventHandlers` discordam nos campos e o consumidor tenta recriar Dispatch. Essas são lacunas de implementação a corrigir/testar, não evidência de fluxo real já funcional.
**Alternativas**: simular classificação no frontend esconderia defeitos e violaria FR-002; contornar broker pelo chat criaria caminho diferente do canal existente; preservar bugs como se fossem regra impediria critérios de aceite.
**Fontes**: `src/core/LozefMessageCatalogService.Core.Application/Policies/OperationalPolicy.cs`, `UseCases/{ReceiveContact,ClassifyContact,ReprocessContact}.cs`, `src/core/LozefMessageCatalogService.Core.Domain/Contacts/ProcessingOperation.cs`, `src/adapters/LozefMessageCatalogService.Adapter.Workers/Workers/ProcessingScheduler.cs`, `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/Messaging/CatalogEventHandlers.cs`.

## R4 — IA real versus fixture e isolamento

**Decisão**: `OpenAiCompatible` explícito, endpoint/modelo/autorização fornecidos pelo responsável do ambiente. Reusar tool `catalog_message` v2 e catálogo publicado; falhar configuração desconhecida/Fixture em demo, sem fallback. Fixture fica restrito a testes e nunca comprova FR-002. Chamadas reais e entrega real acontecem apenas em recursos isolados de demonstração, com banner e confirmação; synthetic não significa no-op.
**Motivo**: `AiOptions.Mode` e DI hoje defaultam Fixture. Adaptador real envia conteúdo ao `/chat/completions`, resolve departamento no backend, valida allowlists e confiança mínima 0,85. Timeout default do adaptador é 30 s, diferente da política v1 de 15 s; alinhar antes de validar. Retorno incerto não autoriza destino.
**Alternativas**: provider específico novo não necessário; provider local pode reduzir saída externa, mas só é válido se suportar realmente o schema/tool e não for fixture. Não alegar acurácia ou garantir resultado de frases naturais.
**Fontes**: `src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/{DependencyInjection.cs,Configuration/Options.cs,AI/OpenAiCompatibleMessageClassifier.cs,AI/FixtureMessageClassifier.cs,AI/ResilientMessageClassifier.cs}`.

## R5 — OpenTelemetry e backend mínimo

**Decisão**: ActivitySource/Meter reutilizáveis, provider por processo, ASP.NET/HTTP instrumentados, spans manuais só nas fronteiras de negócio; contexto W3C persistido em metadados duráveis. Exportação OTLP batch limitada para Collector, traces Jaeger descartáveis; logs JSON locais protegidos com traceId/spanId; endpoint de métricas OTel Prometheus protegido reaproveitado. Sem servidor Grafana/Prometheus nesta fatia. Indicadores exatos por janela na API operacional consultam ocorrências committed; séries OTel têm limitações explícitas de restart/exportação.
**Motivo**: já existem SDK 1.4.0, instrumentação 1.6.0 e Prometheus RC, mas apenas WithMetrics configurado; não há tracing full pipeline. Jaeger evita construir viewer; Collector centraliza filtro e backpressure sem acoplar negócio. Contagem OTel in-memory sozinha não garante coincidência transacional após crash; o ledger é a referência SC-006.
**Alternativas**: export direto a Jaeger tem menos um container mas perde ponto de controle/diagnóstico; Aspire Dashboard adicionaria stack diferente; Grafana/Prometheus/Loki não necessários para janela pequena consultável. Não ativar features experimentais/unreleased do README main.
**Versões**: selecionar e fixar conjunto estável coerente na futura alteração de dependências, com restore/build e teste OTLP; isso é verificação técnica de entrega, não decisão de escopo em aberto. Não usar `latest` em imagens. SDK atual não é declarado validado com o desenho.
**Fontes oficiais consultadas**:
- https://github.com/open-telemetry/opentelemetry-dotnet/blob/main/docs/trace/README.md — ActivitySource, lifecycle, correlação e spans encerrados.
- https://github.com/open-telemetry/opentelemetry-dotnet/blob/main/src/OpenTelemetry.Exporter.OpenTelemetryProtocol/README.md — OTLP, batching, limites e variáveis; main inclui material não lançado, não presumir disponível.
**Fontes locais**: `src/adapters/LozefMessageCatalogService.Adapter.WebAPI/Configuration/WebApiConfiguration.cs`, csproj WebAPI/Infrastructure; `deploy/compose.yml`. URLs do site opentelemetry para getting-started/gateway retornaram 404 nesta consulta; usados READMEs oficiais acima, não resultados inventados.

## R6 — Segurança, retenção e garantias

**Decisão**: não coletar payloads, assuntos, bodies, headers de auth, SQL com parâmetros, mensagens brutas de exceção ou raciocínio do modelo. Allowlist de códigos e atributos, filtro antes de qualquer sink, revisão dos logs de bibliotecas. Sem baggage fornecido pelo usuário. Protocolo só em consulta protegida e metadados restritos, nunca metric labels. Não enviar correlação interna ao provider externo sem necessidade/autorização.
**Motivo**: erros de parsing concatenam ex.Message e workers logam exceções completas; só remover body do span feliz não atende SC-005. Default de retenção de contato 90 dias é configuração técnica, não aprovação de política de dados reais. Demo: dados sintéticos, telemetria descartável ao encerrar sessão e nunca maior que retenção do contato; logs protegidos removidos pelo procedimento de encerramento.
**Garantias**: at-least-once entre stores; receipts e fencing deduplicam efeitos locais, não chamadas IA; duplicação externa permanece possível após crash. Exporter é best-effort e nunca participa do commit de negócio. Nenhum ack antes de concluir a operação necessária.
**Alternativas**: redaction por regex apenas é insuficiente contra texto livre; auditoria em telemetry não é durável; exactly-once distribuído não é demonstrado.

## Resolução

Não há `NEEDS CLARIFICATION` pendente. Credenciais, catálogo isolado, endpoints e política de retenção aprovada para dados reais são pré-condições de ambiente (dados reais fora do escopo), não licença para inventar resultados. Todos os reparos e validações acima são planejados, não executados.
