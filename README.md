# Lozef Message Catalog Service

Sistema de classificação inteligente de mensagens de contato usando IA, com roteamento para departamentos (IAM/Portal/FIN/SUP/CANC), observabilidade completa e tratamento de falhas via DLQ.

---

## 📋 Visão Geral

O serviço recebe mensagens de contato, classifica automaticamente usando IA (modelo compatível OpenAI via 9router), publica eventos de classificação/dispatch/falha no RabbitMQ, e expõe dashboards operacionais para catálogo e métricas de IA.

### Arquitetura

```
┌─────────────┐     ┌─────────────────┐     ┌─────────────┐
│  Simulador  │────▶│  RabbitMQ      │────▶│  Workers    │
│  (Frontend) │     │(catalog.events) |     │  .NET 10    │
└─────────────┘     └──────┬──────────┘     └──────┬──────┘
                           │                    │
                    ┌──────▼──────┐     ┌───────▼───────┐
                    │  PostgreSQL │     │   MongoDB     │
                    │  (Catalog,  │     │  (Outbox,     │
                    │   Events,   │     │   Handoff,    │
                    │   Metrics)  │     │   Catalog)    │
                    └─────────────┘     └───────────────┘
                           │
                    ┌──────▼──────┐
                    │  Dashboards │
                    │  (Frontend) │
                    └─────────────┘
```

### Componentes Principais

| Componente | Tecnologia | Descrição |
|------------|------------|-----------|
| **API/WebAPI** | ASP.NET Core 10 | Endpoints REST, dashboards estáticos, health checks |
| **Workers** | Wolverine / .NET 10 | Processamento de classificação, dispatch, DLQ |
| **IA Classificação** | OpenAiCompatible (9router) | Modelo `nvidia/nemotron-3-ultra` via endpoint local |
| **PostgreSQL** | 17 | Catálogo publicado, eventos operacionais, métricas |
| **MongoDB** | 8 | Outbox, handoff, documentos de catálogo |
| **RabbitMQ** | 4 | Mensageria com DLX, quorum queues |
| **OTel** | Collector/Jaeger/Prometheus | Traces, métricas, logs estruturados |

---

## 🐳 Pré-requisitos

- **Docker** + Docker Compose v2
- **.NET 10 SDK** (preview)
- **9router** rodando localmente na porta 20128 (para IA)
- **Git** (opcional)

### Portas Utilizadas

| Serviço | Porta | Descrição |
|---------|-------|-----------|
| API | 5237 | HTTP (profile `http`, env `Development`) |
| PostgreSQL | 5432 | Banco principal |
| MongoDB | 27017 | Outbox/handoff |
| RabbitMQ AMQP | 5672 | Mensageria |
| RabbitMQ Management | 15672 | UI gestão (user: catalog / pass: catalog) |
| 9router | 20128 | Endpoint IA compatível OpenAI |
| OTel Collector | 4319 | OTLP receiver |

---

## 🚀 Início Rápido

### 1. Subir Infraestrutura

```bash
# Na raiz do projeto
docker compose up -d
```

Verifique saúde dos containers:
```bash
docker compose ps
# Todos devem estar "healthy"
```

### 2. Iniciar 9router (IA)

```bash
# Em terminal separado - necessário para classificação funcionar
# Ajuste conforme sua instalação do 9router
9router serve --port 20128
```

> **Nota**: O 9router deve estar acessível em `http://localhost:20128/v1`. **Configure no `appsettings.json` (ou variáveis de ambiente):**
> - `AI__OpenAiCompatible__ApiKey`: sua chave válida do 9router (não use a de exemplo)
> - `AI__OpenAiCompatible__Model`: seu modelo customizado (ex: `bomb_strategy`, `nvidia/nemotron-3-ultra-550b-a55b`, etc.)

### 3. Aplicar Migrations e Seed do Catálogo

```bash
# Migrações PostgreSQL (EF Core)
cd src/adapters/LozefMessageCatalogService.Adapter.WebAPI
dotnet ef database update

# Seed do catálogo publicado (versão 1.0.2)
cd ../../../src/tools/CatalogSeed
dotnet run

# Seed das categorias legacy (projeção categories) - idempotente
psql -h localhost -U catalog -d catalog -f ../../../scripts/data/categories.insert.sql
```

### 4. Executar a API + Workers

```bash
cd src/adapters/LozefMessageCatalogService.Adapter.WebAPI
dotnet run --profile http
```

A API estará disponível em: **http://localhost:5237**

---

## 🌐 Endpoints Principais

### API de Catálogo
| Método | Endpoint | Descrição |
|--------|----------|-----------|
| GET | `/api/v1/catalog/snapshot` | Snapshot publicado (departamentos + problemas) |
| GET | `/api/v1/catalog/departments` | Lista departamentos ativos |

### Métricas de IA
| Método | Endpoint | Descrição |
|--------|----------|-----------|
| GET | `/api/v1/metrics/ai/classification` | Métricas detalhadas de classificação |
| GET | `/api/v1/metrics/ai/summary` | Resumo KPI (auto-route rate, confiança, etc.) |

### Health & Observabilidade
| Método | Endpoint | Descrição |
|--------|----------|-----------|
| GET | `/health` | Health check básico |
| GET | `/health/live` | Liveness probe |
| GET | `/health/ready` | Readiness probe |
| GET | `/metrics` | Prometheus metrics (OTel) |

### Dashboards (Frontend Estático)
| URL | Descrição |
|-----|-----------|
| `/dashboard/` | **Catálogo por Departamento** - problemas ordenados por prioridade |
| `/metrics/` | **Métricas de IA** - KPIs, tabela departamentos, códigos motivo, distribuição confiança |
| `/simulator/` | **Simulador** - envia mensagens para `catalog.classify` (poll 1s) |
| `/review/` | **Revisão Manual** - interface para operadores revisarem `catalog_gap` |

### Telas do Frontend

#### `/dashboard/` — Catálogo por Departamento
- **Arquivo**: `wwwroot/dashboard/index.html` + `dashboard.js` + `dashboard.css`
- **Funcionalidades**:
  - Cards por departamento (SUP, FIN, CANC, CS) com status ativo/inativo
  - Categorias expandidas por departamento
  - Problemas listados com **ordenação por prioridade** (urgent → high → normal → low) e `displayOrder`
  - Badges: prioridade, código motivo (`reasonCode`), confiança mínima
  - Filtros: apenas departamentos ativos, filtro por prioridade
  - Auto-refresh 30s + botão "Atualizar"
  - **Fonte**: `GET /api/v1/catalog/snapshot`

#### `/metrics/` — Métricas de Eficiência da IA
- **Arquivo**: `wwwroot/metrics/index.html` + `metrics.js` + `metrics.css`
- **Seções**:
  - **KPI Cards**: Total contatos, Classificados, Roteamento Automático (%), Precisam Revisão (%), Catálogo Gap (%), Tempo médio classificação
  - **Tabela Por Departamento**: Total, Auto-routed, Revisão, Gap, Taxa Auto, Confiança média, Latência p50/p95
  - **Tabela Por Código de Motivo**: Distribuição de `reasonCode` (exact_match, catalog_gap, low_confidence, etc.)
  - **Distribuição de Confiança**: Barras horizontais (0-50%, 50-65%, 65-80%, 80-90%, 90-100%)
  - **Tabela Por Versão do Catálogo**: Contagem de contatos por versão do snapshot usado
  - Controles de período: presets (1h, 6h, 24h, 7d, 30d) + datas customizadas
  - Auto-refresh 30s + botão "Atualizar Agora"
  - **Fonte**: `GET /api/v1/metrics/ai/classification` + `/api/v1/metrics/ai/summary`

#### `/simulator/` — Simulador de Classificação
- **Arquivo**: `wwwroot/simulator/index.html` + `simulator.js` + `simulator.css`
- **Funcionalidades**:
  - Identidade de teste (persistida em localStorage)
  - Composer: textarea até 10k chars, contador de caracteres
  - Botões: Enviar, Novo contato, Consultar protocolo
  - **Poll 1s** aguardando `ClassificationOccurred` via handoff
  - Timeline de eventos observados (ContactReceived → ClassificationOccurred → DispatchRequested/ManualReviewRequested)
  - Exibição do resultado: departamento, categoria, problema, confiança, status, reasonCode
  - Link para revisão administrativa
  - JWT demo em memória (header `Authorization: Bearer <token>`)

#### `/review/` — Revisão Manual de Contatos
- **Arquivo**: `wwwroot/review/index.html` + `review.js` + `review.css`
- **Funcionalidades**:
  - Autenticação: modo JWT (token) ou Desenvolvimento (operador)
  - Lista de contatos pendentes de revisão (paginação)
  - Busca por protocolo (contactId)
  - Detalhes do contato: mensagem original, análise de IA persistida, evidência de indexação
  - Decisão humana: seleção de categoria ativa, prioridade (low/normal/high/urgent), assunto, justificativa
  - Confirmação publica `ManualReviewCompleted` → `DispatchRequested`
  - Modal de decisão com validação

---

## 🗄️ Banco de Dados

### PostgreSQL - Tabelas Principais

```sql
-- Catálogo Publicado (Snapshot imutável v1.0.2)
catalog_versions          -- Versões do catálogo
catalog_departments       -- Departamentos (SUP, FIN, CANC, CS)
catalog_categories        -- Categorias por departamento
catalog_problems          -- Problemas por categoria (7 no total)

-- Projeção Legada (para compatibilidade)
categories                -- FIN, SUP, CANC (TECH removido)
departments               -- Departamentos legados

-- Eventos Operacionais (Monotônicos)
operational_occurrences   -- Um registro por classificação processada
event_handoffs            -- Handoffs para sistemas downstream

-- Outbox MongoDB (coleções)
event_documents           -- Eventos publicados
handoff_documents         -- Handoffs pendentes/confirmados
catalog_events            -- Eventos de catálogo
```

### Snapshot 1.0.2 - Conteúdo

| Departamento | Código | Categorias | Problemas |
|--------------|--------|------------|-----------|
| Suporte Técnico | `SUP` | Acesso | Acesso IAM, Acesso Portal, Acesso Aplicativo |
| Financeiro | `FIN` | Pagamento | Falha no Pagamento, Cobrança Indevida, Estorno |
| Cancelamento | `CANC` | Produto | Cancelamento por Produto |
| Customer Success | `CS` | (sem categorias ativas) | — |

**Total**: 3 departamentos ativos, 7 problemas.

---

## 📨 Mensageria (RabbitMQ)

### Topologia

```
Exchange: catalog.events (direct)
├── contact.received     → Queue: catalog.classify
├── contact.classified   → Queue: catalog.dispatch
└── contact.failed       → Queue: catalog.failures (DLX: catalog.dlx)

Exchange: catalog.dlx (direct)
└── (dead letters)       → Queue: catalog.dlx

Exchange: catalog.alternate (fanout)
└── #                    → Queue: catalog.unrouted
```

### Filas

| Fila | Handler | Durável | Tipo | Retry | DLX |
|------|---------|---------|------|-------|-----|
| `catalog.classify` | classify | Sim | Quorum | 3x (2s,10s,30s) | catalog.dlx |
| `catalog.dispatch` | dispatch | Sim | Quorum | 3x | catalog.dlx |
| `catalog.failures` | failures | Sim | Quorum | 0 | catalog.dlx |
| `catalog.unrouted` | — | Sim | Quorum | 0 | — |

### Eventos Principais

| Evento | Rota | Descrição |
|--------|------|-----------|
| `ContactReceived` | `contact.received` | Nova mensagem recebida |
| `ContactClassified` | `contact.classified` | Classificação concluída |
| `ClassificationOccurred` | `contact.classified` | Detalhes da classificação (IA) |
| `DispatchRequested` | `contact.classified` | Solicita dispatch para downstream |
| `ManualReviewRequested` | `contact.classified` | Enviado para revisão humana (`catalog_gap`) |
| `ProcessingFailed` | `contact.failed` | **Falha após max retries → DLQ** |

---

## 🤖 Classificação por IA

### Fluxo

1. Worker consome `catalog.classify` (`ContactReceived`)
2. Busca candidatos do **snapshot publicado** (não da tabela `categories`)
3. Chama 9router com prompt estruturado + `stream: false`
4. Parser valida resposta (JSON com `department`, `category`, `problem`, `confidence`, `priority`, `reasonCode`)
5. Se problema não encontrado no snapshot → **catalog_gap** (vai para revisão)
6. Publica `ContactClassified` + `ClassificationOccurred` + `DispatchRequested` (ou `ManualReviewRequested`)
7. Se exceder **MaxAttempts=4** → publica `ProcessingFailed` → `catalog.failures` → DLQ

### Configuração IA (appsettings.json)

```json
"AI": {
  "Mode": "OpenAiCompatible",
  "OpenAiCompatible": {
    "Endpoint": "http://localhost:20128/v1",
    "ApiKey": "sk-3ec70d1c29fde9fd-nh4ovm-23eebda1",
    "Model": "nvidia/nemotron-3-ultra-550b-a55b",
    "TimeoutSeconds": 90,
    "MaxConcurrency": 4
  }
},
"Catalog": {
  "MaxSearchCalls": 3,
  "MinConfidence": 0.85,
  "MaxCandidates": 10
}
```

### Timeout

- **Produção**: 90s (configurável via `AI.OpenAiCompatible.TimeoutSeconds`)
- **Development**: 300s (override em `appsettings.Development.json`)
- **Correção aplicada**: Deadline proporcional a `MaxSearchCalls + 1` no loop, Polly cobrindo loop inteiro

### Prompt e catalog_gap

O prompt instrui a IA a retornar `reasonCode: "catalog_gap"` quando identifica a categoria mas **nenhum problema específico casa**. O parser valida: se `reasonCode == "catalog_gap"`, roteia para departamento correto mas mantém em `PendingReview` (não auto-route).

---

## 🔁 DLQ e Reprocessamento

### Fluxo de Falha

```
catalog.classify (tentativa 1) → falha
       ↓ retry 2s
catalog.classify (tentativa 2) → falha
       ↓ retry 10s
catalog.classify (tentativa 3) → falha
       ↓ retry 30s
catalog.classify (tentativa 4) → MAX ATTEMPTS
       ↓
Publica ProcessingFailed (CorrelationId = contactId, CausationId = operationId)
       ↓
Roteado para catalog.failures (via contact.failed)
       ↓
DLX catalog.dlx → catalog.dlx (dead letter queue)
```

### Configuração de Retry

```csharp
// OperationalPolicy.cs
MaxAttempts = 4  // 1 inicial + 3 retries
Backoff: 2s → 10s → 30s
```

### Reprocessamento Manual

```bash
# 1. Ver mensagens na DLQ
# RabbitMQ Management UI → Queues → catalog.dlx

# 2. Re-publicar para fila original (ex: catalog.classify)
# Use rabbitmqadmin ou script:
rabbitmqadmin -u catalog -p catalog -V catalog \
  publish exchange=catalog.events routing_key=contact.received \
  payload='{"contactId":"...","content":"...","subject":"..."}' \
  properties='{"correlation-id":"<contactId>"}'

# 3. Ou use o worker de reprocessamento (quando implementado)
# Worker lê catalog.dlq e republica nas filas originais
```

### Verificação de Falhas

```sql
-- Eventos de falha no PostgreSQL
SELECT * FROM event_handoffs 
WHERE event_type = 'ProcessingFailed' 
ORDER BY created_at DESC;

-- Operações que falharam
SELECT * FROM operational_occurrences 
WHERE status = 'Failed' 
ORDER BY created_at DESC;
```

---

## 📊 Dashboards

### 1. Catálogo por Departamento (`/dashboard/`)

- **Cards por departamento** (SUP, FIN, CANC, CS)
- **Problemas ordenados por prioridade** (critical → high → normal → low)
- **Badges**: prioridade, código motivo, confiança mínima
- **Auto-refresh**: 30s
- **Fonte**: `GET /api/v1/catalog/snapshot`

### 2. Métricas de IA (`/metrics/`)

| Seção | Métricas |
|-------|----------|
| **KPI Cards** | Total classificações, Auto-route rate, Avg confidence, Catalog gap rate, Avg latency |
| **Tabela Departamentos** | Total, Auto-routed, Review, Gap, Confiança média, Latência p50/p95 |
| **Códigos Motivo** | Distribuição de `reasonCode` (exact_match, catalog_gap, low_confidence, etc.) |
| **Distribuição Confiança** | Barras: 0.9-1.0, 0.8-0.9, 0.7-0.8, <0.7 |
| **Versões Catálogo** | Contagem por versão do snapshot usado |

**Fonte**: `GET /api/v1/metrics/ai/classification` + `/summary`
**Atualização**: 30s automático + botão "Atualizar Agora"

### 3. Simulador (`/simulator/`)

- Formulário: `contactId`, `subject`, `content`, `customerId`, `channel`
- Envia `ContactReceived` para `catalog.classify` via API
- **Poll 1s** aguardando `ClassificationOccurred` (via handoff)
- Exibe resultado: departamento, categoria, problema, confiança, status, reasonCode
- **JWT demo em memória** (header `Authorization: Bearer <token>`)

### 4. Revisão Manual (`/review/`)

- Lista itens em `PendingReview` (catalog_gap + baixa confiança)
- Operador seleciona problema correto do catálogo
- Publica `ManualReviewCompleted` → `DispatchRequested`

---

## 🔧 Configuração

### Variáveis de Ambiente Principais

| Variável | Padrão | Descrição |
|----------|--------|-----------|
| `ConnectionStrings__PostgreSQL` | `Host=localhost;Port=5432;Database=catalog;Username=catalog;Password=catalog` | Conexão PG |
| `ConnectionStrings__MongoDB` | `mongodb://catalog:catalog@localhost:27017/catalog?authSource=admin` | Conexão Mongo |
| `AI__OpenAiCompatible__Endpoint` | `http://localhost:20128/v1` | Endpoint 9router |
| `AI__OpenAiCompatible__ApiKey` | `sk-3ec70d1c29fde9fd-nh4ovm-23eebda1` | Chave API |
| `AI__OpenAiCompatible__TimeoutSeconds` | `90` | Timeout HTTP (300 em Dev) |
| `OTel__Endpoint` | `http://localhost:4319` | OTLP Collector |
| `Messaging__RabbitMQ__Host` | `localhost` | Host RabbitMQ |

### appsettings.json vs appsettings.Development.json

- **Produção**: `appsettings.json` (timeout 90s, sampling 1.0)
- **Development**: `appsettings.Development.json` sobrescreve timeout para 300s e log level Debug para IA

---

## 🧪 Testes Manuais

### Teste 1: Classificação Básica (Simulador)

1. Abra `http://localhost:5237/simulator/`
2. Preencha:
   - `contactId`: `test-001` (ou deixe vazio para gerar)
   - `subject`: `Problema de login`
   - `content`: `não consigo fazer login no sistema, dá erro 401`
   - `customerId`: `cust-123`
   - `channel`: `chat`
3. Clique **Enviar**
4. Aguarde ~2-5s (poll 1s)
5. **Resultado esperado**: `SUP` / `Acesso` / `Acesso IAM`, confiança ~0.95, `ApplyCompleted`, `AwaitingDispatch`

### Teste 2: catalog_gap (Revisão Manual)

1. No simulador, envie: `content`: "quero cancelar meu plano premium agora"
2. Se retornar `reasonCode: catalog_gap` → vai para revisão
3. Abra `http://localhost:5237/review/`
4. Localize o item, selecione `Cancelamento por Produto` (CANC)
5. Clique **Confirmar** → deve gerar `DispatchRequested`

### Teste 3: Falha de IA → DLQ

1. **Pare o 9router**: `Ctrl+C` no terminal do 9router
2. No simulador, envie qualquer mensagem
3. Aguarde ~45s (4 tentativas: 0s, 2s, 10s, 30s)
4. Verifique no RabbitMQ Management:
   - Queue `catalog.failures` deve ter 1 mensagem
   - Queue `catalog.dlx` (dead letter) deve receber a mensagem
5. No PostgreSQL:
   ```sql
   SELECT * FROM event_handoffs WHERE event_type = 'ProcessingFailed';
   ```
6. **Reinicie o 9router** e reprocesse (ver seção DLQ)

### Teste 4: Dashboards

1. `http://localhost:5237/dashboard/` → Deve mostrar 3 departamentos com 7 problemas
2. `http://localhost:5237/metrics/` → KPIs atualizados após classificações
3. Verifique auto-refresh (30s) e botão "Atualizar Agora"

### Teste 5: API Direta (curl)

```bash
# Snapshot do catálogo
curl http://localhost:5237/api/v1/catalog/snapshot | jq .

# Métricas IA
curl http://localhost:5237/api/v1/metrics/ai/summary | jq .

# Health
curl http://localhost:5237/health | jq .
```

---

## 📝 Scripts e Migrações

### Seed do Catálogo (Publicado)

```bash
# Ferramenta .NET que publica snapshot 1.0.2
cd src/tools/CatalogSeed
dotnet run
```

### Seed Categorias Legacy (Idempotente)

```bash
# PostgreSQL - upsert FIN/SUP/CANC, remove TECH
psql -h localhost -U catalog -d catalog -f scripts/data/categories.insert.sql
```

### Migrações EF Core

```bash
cd src/adapters/LozefMessageCatalogService.Adapter.WebAPI

# Criar nova migração
dotnet ef migrations add NomeMigracao

# Aplicar
dotnet ef database update

# Reverter
dotnet ef database update MigracaoAnterior
```

---

## 🔍 Observabilidade (OTel)

### Componentes

| Componente | Porta | Função |
|------------|-------|--------|
| **OTel Collector** | 4319 (OTLP), 8889 (Prometheus) | Recebe traces/métricas, exporta para Jaeger/Prometheus |
| **Jaeger** | 16686 | UI de traces distribuídos |
| **Prometheus** | 9090 | Métricas (scrape do Collector) |
| **Grafana** | 3000 | Dashboards (opcional, não incluso no compose) |

### Atributos Permitidos (Allowlist)

O Collector remove atributos sensíveis via **privacy filter**:

```
REMOVIDOS: content, subject, problem*, confidence, needsReview, 
           customer*, department*, traceId, spanId
MANTIDOS:  operationId, contactId, departmentCode, categoryCode, 
           problemCode, reasonCode, latencyMs, attemptCount
```

### Métricas Customizadas (System.Diagnostics.Metrics)

| Métrica | Tipo | Descrição |
|---------|------|-----------|
| `catalog.classification.total` | Counter | Total classificações |
| `catalog.classification.auto_routed` | Counter | Auto-roteadas |
| `catalog.classification.review` | Counter | Enviadas para revisão |
| `catalog.classification.gap` | Counter | catalog_gap |
| `catalog.classification.confidence` | Histogram | Distribuição confiança |
| `catalog.classification.latency` | Histogram | Latência classificação |
| `catalog.dispatch.total` | Counter | Dispatch solicitados |
| `catalog.failures.total` | Counter | Falhas processamento |

---

## 🐛 Troubleshooting

### Classificação retorna vazio / candidatos vazios

```bash
# Ver logs DEBUG
# Log level já configurado para Debug em:
# "LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL": "Debug"
# "LozefMesageCatalogService.Adapter.Infrastructure.AI": "Debug"

# Verifique se snapshot tem dados:
curl http://localhost:5237/api/v1/catalog/snapshot | jq '.departments[].categories[].problems'
```

### 9router retorna SSE (`data: [DONE]`)

**Corrigido**: Adicionado `"stream": false` no request body em `OpenAiCompatibleMessageClassifier`.

### Timeout na classificação

- Verifique `AI.OpenAiCompatible.TimeoutSeconds` (90s prod, 300s dev)
- Deadline interno = `TimeoutSeconds / (MaxSearchCalls + 1)` por chamada
- Polly `TimeoutPolicy` cobre loop inteiro

### Duplicate key em `event_handoffs`

**Corrigido**: `EventHandoffStore.CreatePendingAsync` agora chama `SaveChangesAsync` após adicionar.

### Max retries não respeitado

**Corrigido**: `ProcessingScheduler.ExecuteClassification` verifica `AttemptCount >= MaxAttempts` **antes** de executar, faz claim e falha a operação.

### CorrelationId errado em `ProcessingFailed`

**Corrigido**: `CorrelationId = contactId` (para handler achar), `CausationId = operationId`.

---

## 📁 Estrutura do Projeto

```
LozefMessageCatalogService/
├── docker-compose.yml              # Infra local (PG, Mongo, RMQ)
├── deploy/compose.yml              # Stack produção (secrets, keyfile)
├── scripts/
│   └── data/categories.insert.sql  # Seed categorias legacy (idempotente)
├── src/
│   ├── core/
│   │   ├── LozefMessageCatalogService.Core.Domain          # Entidades, value objects, events
│   │   ├── LozefMessageCatalogService.Core.Application     # Use cases, policies, queries
│   │   └── LozefMessageCatalogService.Core.Utils           # Helpers compartilhados
│   ├── adapters/
│   │   ├── LozefMessageCatalogService.Adapter.WebAPI       # API, dashboards, simulador, health
│   │   ├── LozefMesageCatalogService.Adapter.Infrastructure # PG, Mongo, RabbitMQ, AI, OTel
│   │   └── LozefMessageCatalogService.Adapter.Workers      # Workers (classify, dispatch, failures)
│   └── tools/
│       └── CatalogSeed/              # Publica snapshot do catálogo
├── specs/                            # Especificações por feature
│   ├── 001-catalogar-mensagens/
│   ├── 002-dlq-reprocess/
│   └── 003-chat-observability/
├── docs/                             # Diagramas, guias operacionais
└── tests/
    └── TEST_PLAN.md                  # Plano de testes
```

---

## 📄 Licença

Proprietário - Uso interno Lozef.

---

## 📞 Suporte

- **Issues**: Abra no repositório interno
- **Runbooks**: Ver `docs/operator-review.md`
- **Arquitetura**: Ver `docs/flow-diagram.mmd`, `docs/sequence-diagram.mmd`, `docs/state-machine.mmd`
