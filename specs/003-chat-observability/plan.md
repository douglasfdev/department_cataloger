# Implementation Plan: Simulador mínimo e observabilidade do fluxo de IA

**Branch lógica (setup-plan)**: `003-chat-observability` | **Branch Git efetiva**: `main` (não alterada) | **Date**: 2026-11-24 | **Spec**: [spec.md](spec.md)

**Input**: `specs/003-chat-observability/spec.md`. Planejamento encerrado na Phase 1; não é entrega de software.

## Summary

Uma página HTML/CSS/JavaScript sem framework, servida pela WebAPI na mesma origem, envia contatos sintéticos pelo caso de uso existente e consulta a evolução durável em PostgreSQL a cada segundo. Classificação usa exclusivamente o adaptador OpenAI-compatible real no modo demonstrativo. Categoria, prioridade e departamento proposto nunca significam entrega; encaminhamento exige transação confirmada com item na caixa departamental isolada.

Instrumentar API, scheduler, IA, handoff PostgreSQL→Mongo, outbox→RabbitMQ e consumidores com OpenTelemetry, correlação W3C e logs estruturados sanitizados. Collector + Jaeger local fornecem inspeção de traces; métricas OTel reutilizam o endpoint Prometheus existente, protegido. A consulta operacional agregada por janela vem dos registros duráveis para contagem exata, não de incrementos em memória sujeitos a perdas. Não adicionar Grafana/Prometheus server nesta fatia: não há requisito de dashboard histórico analítico.

## Technical Context

**Language/Version**: C#/.NET 10, SDK `10.0.115`; HTML/CSS/JavaScript nativos.
**Primary Dependencies**: ASP.NET Core 10, EF Core 10.0.4, Npgsql EF 10.0.0, MongoDB.Driver 3.1.0, Wolverine 6.65.1, Polly 8.5.0, JWT bearer; OTel atual heterogêneo (SDK 1.4.0, instrumentações 1.6.0, Prometheus 1.3.0-rc.2). Planejar atualização coordenada para releases estáveis compatíveis, OTLP exporter e validação de lockfiles na implementação; não pressupor compatibilidade já verificada.
**Storage**: PostgreSQL autoritativo; MongoDB documentos/eventos + outbox existentes; RabbitMQ transporte de referências. Histórico operacional novo em PostgreSQL, não event sourcing novo. Jaeger descartável, com retenção máxima da sessão de demonstração.
**Testing**: projetos existentes `tests/LozefMessageCatalogService.UnitTests`, `ContractTests`, `IntegrationTests`; acrescentar cobertura de estado, autorização, contratos, integração real e validação browser conforme riscos abaixo. Nenhum teste executado neste planejamento.
**Target Platform**: WebAPI/Workers .NET, containers Linux e navegador moderno; desenvolvimento PowerShell/Windows.
**Project Type**: serviço web com interface estática embutida; não criar aplicação SPA ou novo serviço de negócio.
**Performance Goals**: SC-001 a SC-007 são metas, não resultados; polling 1 s em primeiro plano (uma requisição em voo, sem sobreposição), ≥95% das mudanças visíveis em ≤5 s após disponibilidade de consulta em 30 contatos. Não prometer latência da IA.
**Constraints**: dados sintéticos; autenticação real JWT; nenhum segredo privilegiado no browser; conteúdo 1–10.000 caracteres; isolamento de destinos/filas/bancos/provider; limites existentes de política operacional, sem retry infinito; indisponibilidade observacional não bloqueia negócio; sem acurácia.
**Scale/Scope**: cinco demonstradores, lotes de 10/20/30 contatos definidos na spec; uma tela, consulta de protocolo, indicadores operacionais básicos e viewer externo de traces. Sem atendimento humano, gestão do catálogo, nova recuperação DLQ, avaliação humana ou ordenação financeira.

## Constitution Check

Constituição aprovada **v1.0.0**. Adoção não equivale à conformidade retroativa.

| Princípio / gate | Antes da Phase 0: implementação inspecionada | Após Phase 1: desenho e pendência de entrega |
|---|---|---|
| I. Portas/adaptadores e regras centrais | Estrutura existente adequada; UI inexistente | PASS de desenho: UI sem regra de classificação; consultas/registro operacional por portas; OTel nos adaptadores/porta observacional, domínio sem SDK |
| II. Idempotência, retries, ack e garantias | Handoffs, fencing e receipts existem; início de classificação ausente no receive, divergências de política/eventos e terminalização identificadas | PASS de desenho, NÃO de implementação: correções mínimas obrigatórias abaixo; transações locais, at-least-once, falhas de janela explícitas; migrações futuras revisadas, jamais executadas aqui |
| III. Qualidade e validação | Nenhum build/teste desta sessão; não há evidência de conformidade global | PASS de plano: matriz em quickstart; entrega bloqueada até build, regressões, contratos, integração e critérios medidos; tarefas ainda devem ser especificadas antes de implementar |
| IV. Segurança e privacidade | JWT existente; histórico não verifica escopo do contato; modo Development aceita headers; métricas sem proteção explícita; logs de exceção podem vazar dados | PASS de desenho: negar por padrão, ownership em toda consulta, JWT no demo, allowlist de telemetria, isolamento e sanitização; estas lacunas bloqueiam demonstração até corrigidas |
| V. OTel e avaliação responsável | Apenas métricas OTel parciais, sem correlação durável ponta a ponta | PASS de desenho: contrato de sinais/correlação; indicadores separados de qualidade; nenhum painel de acurácia, portanto avaliação humana/cobertura fora desta feature |

Sem exceções constitucionais solicitadas. Gates documentais permitem planejar; gates de produto continuam pendentes. Não impor TDD, cobertura percentual arbitrária ou outro requisito que a constituição não exige.

## Phase 0 — pesquisa e lacunas necessárias

Decisões, alternativas e fontes em [research.md](research.md). Nenhuma decisão de negócio permanece sem padrão. Inspeção é estática, não certifica funcionamento:

1. `ReceiveContact` persiste contato/handoff mas não cria operação inicial; `ContactReceived` é informativo e scheduler só lê operações. Criar operação inicial no mesmo commit de aceite, com unicidade `(contact, classify, generation)`; não depender da entrega Mongo para começar.
2. Claim do scheduler não marca contato `analyzing`. `ProcessingOperation` mantém apenas último erro e resets de deadline; scheduler captura todas as exceções e depende de lease, diverge do `OperationalPolicy.Default` (4 tentativas totais, delays 2/10/30 s, deadline 120 s, timeout IA 15 s). Aplicar essa política central já declarada; persistir deadline uma vez por geração, contar tentativas no claim, distinguir falha transitória/permanente, registrar ocorrência e falha terminal do contato atomicamente. Preservar fencing e recuperação existente.
3. `ClassifyContact` emite campos insuficientes para consumidores (`catalogVersion`, `needsReview`, `confidence`, `expectedContactVersion`); consumidor cria outro Dispatch em vez de usar dispatchId. Corrigir contrato e único autor da classificação; consumidor de classificação apenas verifica/observa, não reaplica versão. Entrega usa Dispatch existente + inbox + confirmação no mesmo commit/receipt. Não marcar forwarded por evento desacompanhado de evidência.
4. Histórico Mongo tem lag, não cobre início/erros individuais e não autoriza contato. Nova consulta operacional PostgreSQL cobre proprietário e operadores; corrigir também escape pelo endpoint histórico antigo. Agentes sem departamentos não podem listar globalmente. Preservar APIs existentes, sem conceder roles elevadas ao demonstrador.
5. Logs atuais capturam exceções livres (inclusive parsing de IA), portanto revisar todas as saídas do fluxo antes de exportar. Não copiar payloads de eventos para traces. Não tratar subject resumido como metadado seguro.

Essas adequações são dependências mínimas de FR-002/003/005/009, não um projeto separado de refatoração geral. Não alterar política de classificação/revisão nem documentação DLQ prévia.

## Phase 1 — desenho

### Fluxo e garantias

- Browser cria sourceMessageId uma vez por intenção; reenvio manual incerto reutiliza identidade e bytes. Aceito só após HTTP 202/200. Mesmo texto como nova intenção recebe novo ID.
- Commit de aceite contém contato, operação inicial, ocorrência e handoff. Claim persiste tentativa e início; IA ocorre fora de transação. Commit de resultado verifica fencing/versão, registra classificação/revisão, ocorrência e Dispatch/handoff quando permitido.
- Retentativa mantém tentativa anterior; recuperação administrativa existente cria nova geração. Chat apenas consulta. Lease expirado vira `interrupted`/`lease_expired`, nunca sucesso inferido.
- PostgreSQL→Mongo→outbox→RabbitMQ é at-least-once, sem transação distribuída. Duplicatas de publicação/entrega esperadas; dedupe por eventId/consumer receipt, dispatchId e identidade de origem. Crash após chamada IA antes de commit pode gerar nova chamada/custo; não há exactly-once IA. Só vencedor de fencing aplica resultado.
- Consulta operacional ordenada por sequência durável; estado, classificação e entrega independentes; não é reconstrução de spans. Handoffs removidos após transferência não removem histórico operacional.
- Persistir contexto W3C junto a operação/handoff/document/reference como metadado opcional compatível com eventos legados; ativar consumidor antes do produtor. Protocolo permanece correlação de negócio, traceId é distinto e pode mudar por tentativa/recuperação.
- Falha de exportação pode perder traces/logs e métricas instantâneas; mostrar evidência indisponível/parcial. Nunca transformar ausência de spans em ausência de operação.

### UI e segurança

`/simulator/`: banner “dados sintéticos; IA real; destinos de demonstração”, entrada, enviar, novo contato, consultar protocolo, histórico da sessão e linha do tempo. Token JWT de identidade de teste não privilegiada fornecido externamente, somente em memória; não armazenar em local/sessionStorage, URL ou bundle. Não criar issuer/login administrativo. Página estática não contém dados; envio e todas as consultas exigem JWT. Limpar DOM, token, pendências e histórico ao sair/trocar sessão/401. Validar token pelo servidor em endpoint de contexto antes de habilitar envio, sem confiar em claims decodificados no cliente. CSP same-origin, texto via textContent, sem HTML proveniente de mensagem/modelo.

A demonstração requer configuração explícita `AI:Mode=OpenAiCompatible`, catálogo publicado, ambiente isolado e permissão `simulator` dedicada na identidade. Fixture permitido só em suíte de testes, identificado como fixture, recusado pelo modo demo. Sem fallback silencioso. Validar isolamento por configuração do servidor, não por `channel` enviado pelo browser. Avisar que chamada real transmite conteúdo sintético ao provider e pode ter custo; confirmação de ambiente antes de habilitar. Não há conectores produtivos permitidos.

### Estratégia de validação

- Unitários: transições, idempotência, retries e deadline, sanitização allowlist, normalização UI sem regressão, métricas/contagem distinta.
- Contratos: API existente + novas projeções, 401/403/404, schema dos eventos e compatibilidade opcional do trace context, versões e conflitos.
- Integração: PostgreSQL/Mongo/Rabbit reais isolados; transações/concorrência/receipt, janela de crash/lease, recuperação e provider real separado de fixtures.
- Browser/manual: cinco demonstradores, 30 resultados, 20 casos adversos, repetição/reconexão e tempo medido; UI sem privilégios/cross-session; inspeção de traces/logs/métricas com marcadores. Guia completo em [quickstart.md](quickstart.md).

## Project Structure

### Documentation (esta feature)

```text
specs/003-chat-observability/
  spec.md
  plan.md
  research.md
  data-model.md
  quickstart.md
  contracts/
    http-ui.md
    events-telemetry.md
```

### Source Code (impacto futuro, nenhum arquivo implementado nesta fase)

```text
src/core/LozefMessageCatalogService.Core.Domain/Contacts/
src/core/LozefMessageCatalogService.Core.Application/{Ports,UseCases,Queries,Policies}/
src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/{PostgreSQL,AI,Messaging,MongoDB}/
src/adapters/LozefMessageCatalogService.Adapter.Workers/Workers/
src/adapters/LozefMessageCatalogService.Adapter.WebAPI/{Controllers,Configuration,Infrastructure}/
src/adapters/LozefMessageCatalogService.Adapter.WebAPI/wwwroot/simulator/  # futuro
scripts/validate-chat-observability.ps1                                  # futuro
scripts/start-chat-demo.ps1                                             # futuro
scripts/stop-chat-demo.ps1                                              # futuro
deploy/chat-observability.compose.yml                                   # futuro overlay isolado
tests/LozefMessageCatalogService.{UnitTests,ContractTests,IntegrationTests}/
```

**Structure Decision**: manter nomes reais, inclusive `LozefMesage...` (grafia existente). Reutilizar `deploy/compose.yml` (Postgres 17.6, Mongo 8 replica set, Rabbit 4.0.3, secrets externos, portas loopback e volumes isolados); não usar stack raiz com senhas padrão. Sem novo projeto frontend.

## Complexity Tracking

Nenhuma violação aprovada. Histórico durável é necessário para estados intermediários/falhas independentes de sampling; Collector/Jaeger substituem viewer próprio. Servidor Prometheus/Grafana e armazenamento de logs novo não justificados nesta fase.

## Registro de execução do planejamento

Setup executado e JSON interpretado; metadados lógicos não mudaram branch Git. Skill graphify carregada; grafo não existe e não foi criado por se tratar de execução documental limitada. Pesquisa delegada solicitada por duas menções `@agent`; harness não disponibilizou ferramenta de spawn nem retornos verificáveis, então a pesquisa foi concluída diretamente, sem atribuir resultados a agentes inexistentes. `update-agent-context.ps1` não existe neste checkout; atualização automática de contexto não executada e nenhum arquivo de agente foi fabricado. Não houve implementação, migração executada, teste de produto, serviço iniciado, branch ou commit.
