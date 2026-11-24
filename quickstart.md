# Quickstart — backend .NET 10 e frontend Nuxt

## Stack e responsabilidades

- **Backend e workers:** C# / .NET 10, ASP.NET Core e Wolverine. Não utilizam Node.js, npm ou servidor Nuxt para executar regras de negócio.
- **Dados estruturados:** PostgreSQL 17.
- **Eventos e outbox:** MongoDB 8. Outbox garante entrega recuperável; **não significa event sourcing**.
- **Mensageria:** RabbitMQ 4.
- **Frontend:** Nuxt, utilizando Node.js e consumindo a API HTTP do backend .NET. Dependências npm ficam exclusivamente no projeto frontend.

## Estado da implementação

O repositório contém a estrutura inicial .NET 10. Endpoints de catalogação, workers, migrations, compose e scripts de validação descritos no plano ainda precisam ser implementados. Os exemplos de negócio abaixo representam o contrato planejado, não funcionalidades já verificadas.

Plano: [plan.md](specs/001-catalogar-mensagens/plan.md). Tarefas de backend: [tasks.md](specs/001-catalogar-mensagens/tasks.md). Validação detalhada: [quickstart da feature](specs/001-catalogar-mensagens/quickstart.md).

## Pré-requisitos do backend

- SDK .NET **10**.
- PowerShell para os exemplos deste guia.
- Docker com Compose para os serviços planejados, ou serviços PostgreSQL, MongoDB e RabbitMQ provisionados separadamente.
- Para a integração completa: MongoDB em replica set, credenciais dos serviços e emissor de identidade confiável conforme [contrato de configuração](specs/001-catalogar-mensagens/contracts/configuration.md).

**Node.js e npm não são pré-requisitos do backend.**

## Restaurar, compilar e iniciar o backend

Na raiz do repositório:

```powershell
dotnet --version # Deve indicar SDK 10.x
dotnet restore .\LozefMessageCatalogService.sln
dotnet build .\LozefMessageCatalogService.sln --no-restore
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --project .\src\adapters\LozefMessageCatalogService.Adapter.WebAPI --no-launch-profile -- --urls http://localhost:5080
```

Esses comandos usam a estrutura existente; executar a aplicação inicial não implica que os endpoints planejados já estejam disponíveis. Se o middleware exigir HTTPS localmente, usar o perfil HTTPS do projeto e ajustar a URL base dos exemplos.

## Configurar e validar a jornada após implementação

Topologia RabbitMQ, limites, retries, circuit breaker e seleção de IA devem estar em `appsettings.json`/options validadas. Connection strings, chave de IA e demais segredos devem vir do ambiente ou de um cofre, nunca de arquivos versionados. Consultar [configuration.md](specs/001-catalogar-mensagens/contracts/configuration.md) para nomes e requisitos.

O guia da feature contém os comandos previstos para compose, migrations e validação. Só executá-los quando seus arquivos tiverem sido implementados. O modo Fixture de IA é exclusivo de desenvolvimento/testes e não comprova precisão de um modelo real.

Com a API implementada e `CUSTOMER_TOKEN` definido no ambiente:

```powershell
$base = 'http://localhost:5080/api/v1'
$headers = @{ Authorization = "Bearer $env:CUSTOMER_TOKEN" }
$body = @{
    channel = 'chat'
    sourceMessageId = 'quickstart-cobranca-001'
    content = 'Fui cobrado duas vezes pela mesma compra.'
} | ConvertTo-Json

$contact = Invoke-RestMethod -Method Post -Uri "$base/contacts" -Headers $headers -ContentType 'application/json' -Body $body
Invoke-RestMethod -Method Get -Uri "$base/contacts/$($contact.id)" -Headers $headers
```

Resultados esperados:

1. Novo envio retorna `202` e protocolo após persistência durável.
2. Processamento assíncrono registra categoria, prioridade, assunto e departamento; `dateTime` vem do recebimento registrado pelo backend.
3. `forwarded` significa um item disponível na caixa departamental, não apenas uma publicação no broker.
4. Repetição idêntica retorna o mesmo protocolo; conteúdo diferente com a mesma chave de origem retorna `409`.
5. PostgreSQL contém os dados estruturados; MongoDB contém eventos/outbox. Staging e spool técnicos no PostgreSQL protegem as transferências, sem assumir transação distribuída entre bancos.

Detalhes de autenticação, respostas e consultas em [http-api.md](specs/001-catalogar-mensagens/contracts/http-api.md).

## Frontend Nuxt — integração separada

O frontend será Nuxt e utilizará uma versão Node.js LTS compatível com a versão Nuxt escolhida. Não fixar Node.js 18 a partir do guia antigo. O projeto frontend e seu lockfile ainda precisam ser definidos; não executar `npm install` ou `npm start` na raiz do backend.

Quando o frontend existir, instalar suas dependências e executar o script de desenvolvimento **dentro de seu diretório**, conforme seu `package.json` e gerenciador escolhido. A versão Node/Nuxt e os comandos exatos devem ser registrados no quickstart desse projeto.

Requisitos da integração:

- Consumir os endpoints versionados `/api/v1` do ASP.NET Core; manter classificação, persistência, mensageria e autorização no backend .NET 10.
- Configurar a URL da API no runtime config do Nuxt, sem expor chaves de IA ou credenciais de banco/broker no bundle público.
- Definir o fluxo de autenticação do frontend com o emissor confiável do backend; autorização de cliente/departamento continua obrigatória na API.
- Para chamadas diretas entre origens, configurar CORS no ASP.NET Core com allowlist explícita da origem frontend. Não usar liberação irrestrita como substituto de autenticação.
- Tratar aceite assíncrono, consulta do protocolo, falhas e pendências conforme os contratos, sem presumir classificação concluída ao receber `202`.

A definição Nuxt atualiza a direção da solução; telas, autenticação frontend, implantação e tarefas da interface precisam de planejamento próprio. A lista de tarefas existente continua sendo de backend.
