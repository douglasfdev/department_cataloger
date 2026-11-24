# Quickstart — validação planejada do backend .NET 10

Backend e workers são integralmente .NET 10; não requerem Node.js/npm. O frontend será Nuxt, com Node.js apenas no projeto frontend, consumindo os contratos HTTP da API .NET. Este guia cobre o backend; a integração e a separação de responsabilidades estão descritas no [quickstart da raiz](../../quickstart.md#frontend-nuxt--integração-separada). As tarefas de interface ainda precisam de planejamento específico.

Este guia será executável após a implementação dos projetos, compose, migrations e scripts previstos no plano. Esses arquivos ainda não foram criados nesta fase; nenhum build, teste ou cenário abaixo foi executado. Rodar comandos da raiz do repositório em PowerShell.

## Pré-requisitos

SDK .NET 10, Docker com Compose, PowerShell, portas locais livres; PostgreSQL 17, MongoDB 8 replica set e RabbitMQ 4 management provisionados pelo futuro `deploy/compose.yml`. Catálogo de desenvolvimento deve conter financeiro ativo, categoria financeiro e usuário autorizado para esse departamento. Tokens CUSTOMER_TOKEN, AGENT_TOKEN e OPERATOR_TOKEN de emissor de desenvolvimento confiável; não versionar tokens. Provedor real/modelo somente para teste de contrato e precisão, não necessário para fixture.

## Preparação e execução

```powershell
dotnet restore .\LozefMessageCatalogService.sln
docker compose -f .\deploy\compose.yml up -d --wait
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:AI__Mode = 'Fixture'
# Definir ConnectionStrings__PostgreSQL, ConnectionStrings__MongoDB,
# Messaging__RabbitMQ__Uri e Identity__Authority/Audience com valores locais.
dotnet tool restore
dotnet ef database update --project .\src\adapters\LozefMesageCatalogService.Adapter.Infrastructure --startup-project .\src\adapters\LozefMessageCatalogService.Adapter.WebAPI
dotnet run --project .\src\adapters\LozefMessageCatalogService.Adapter.WebAPI --no-launch-profile -- --urls http://localhost:5080
```

Manifesto local de dotnet-ef e seed de catálogo serão entregues pela implementação. Inicialização deve provisionar índices Mongo e topologia conforme [contracts/configuration.md](contracts/configuration.md). Mongo precisa estar com replica set iniciado antes do healthcheck passar; não basta container em execução.

Em outro terminal:

```powershell
dotnet test .\LozefMessageCatalogService.sln
$base = 'http://localhost:5080/api/v1'
$headers = @{ Authorization = "Bearer $env:CUSTOMER_TOKEN" }
$body = @{ channel='chat'; sourceMessageId='e2e-duplicate-charge-1'; content='Fui cobrado duas vezes pela mesma compra.' } | ConvertTo-Json
$contact = Invoke-RestMethod -Method Post -Uri "$base/contacts" -Headers $headers -ContentType 'application/json' -Body $body
Invoke-RestMethod -Uri "$base/contacts/$($contact.id)" -Headers $headers
```

Repetir consulta até 30 s usando o futuro script `scripts/validate-e2e.ps1` com timeout explícito, não loop infinito. Resultado fixture esperado: forwarded, financeiro, high, assunto cobrança duplicada; dateTime=receivedAt do servidor, não horário inventado.

## US1 — recebimento, classificação e encaminhamento

1. Enviar contato acima: 202 com protocolo e Location, depois um WorkItem financeiro. Consultar `/departments/{id}/work-items` com AGENT_TOKEN conforme contrato.
2. Repetir corpo: 200 e mesmo id. Alterar texto mantendo sourceMessageId:409. Disparar 100 repetições concorrentes via script de validação e conferir um Contact/Dispatch/WorkItem.
3. Enviar texto vazio/branco e >10.000 caracteres:422; classificação com assunto >200 ou enum inválido deve resultar pendingReview, nunca item departamental.
4. Fixture ambígua e departamento desativado: pendingReview, histórico com motivo sanitizado. Ativar novamente não deve encaminhar sem revisão autorizada.
5. Validar claims: customerId não pode ser escolhido pelo corpo; identidade inválida 401.

## US2 — consultas e acesso

Preparar 10.000 contatos de diferentes departamentos com fixture de seed. Consultar filtros combinados, período e paginação de 100; resultados pertencem ao escopo, ordenação estável. Contato de outro cliente/departamento retorna 404 igual a inexistente. Cliente não recebe eventos internos. Parar Mongo: detalhes do contato continuam disponíveis, historyPending deve refletir estado conhecido; rota history retorna503, nunca histórico vazio apresentado como completo.

## US3 — revisão e recuperação

Com OPERATOR_TOKEN e ETag obtido em GET, revisar contato pendingReview usando operationId, categoria, priority, assunto e justification. Esperar awaitingDispatch→forwarded; verificar autor/valores antes e depois. If-Match ausente428; versão divergente412. Solicitação repetida com mesmo operationId retorna resultado anterior.

Fixture timeout/429 deve mostrar tentativas limitadas e falha isolada no prazo configurado. Corrigir fixture e chamar `/contacts/{id}/reprocess` com operationId e justificativa; mesmo protocolo, nova geração, um item. Repetir operação concorrentemente; sem segunda geração. Usuário sem papel recebe403; objeto fora de escopo404. Circuito aberto deve reduzir chamadas sem descartar contatos.

## Prova de consistência e recuperação

Executar testes de integração com fault injection nos pontos da tabela do plan.md: antes/depois de commit PostgreSQL, upsert Mongo, commit do spool Wolverine, confirmação Rabbit, resultado IA e commit WorkItem antes do ACK. Recomeçar processo e conferir invariantes de [data-model.md](data-model.md).

```powershell
docker compose -f .\deploy\compose.yml stop mongodb
# Aceitar contatos; confirmar staging pendente e nenhum aceite perdido.
docker compose -f .\deploy\compose.yml start mongodb
docker compose -f .\deploy\compose.yml stop rabbitmq
# Confirmar eventos Mongo e spool técnico preservados, sem forwarded falso.
docker compose -f .\deploy\compose.yml start rabbitmq
```

Dentro do orçamento automático, pendências retomam; após suspended, executar recuperação operacional autorizada e auditada definida pela implementação. Remover binding em ambiente isolado deve produzir captura unrouted/alerta e não marcar contato como encaminhado. Reconciliador identifica comandos sem efeito após120 s. Não apagar filas/bancos reais para simular falha.

## Qualidade e liberação

- Executar corpus de ≥200 mensagens aprovado com AI:Mode=Real e registrar provedor/modelo/prompt/catálogo; não usar fixture para alegar precisão de 90%.
- Medir SC-001/002 com 1.000 contatos a10/s; SC-004 com duplicações; SC-005 com100 contatos e falhas; SC-006 com100 consultas no catálogo10.000; SC-007 com matriz de permissões.
- SC-008: cinco representantes usam cliente HTTP documentado ou ferramenta operacional existente; quatro devem completar diagnóstico/recuperação sem ajuda em3 min. Se não houver ferramenta usável, registrar falha do critério, não presumir UI nova.
- Verificar JSON schema/tool contract, enum dinâmico, prompt injection e ausência de texto/segredos nos logs.
- Registrar resultados e versões em relatório de aceite; build e compatibilidade EF Core/Wolverine, confirmações+tracking, replay e retenção coordenada são gates antes de release.
- Limpeza do ambiente local: `docker compose -f .\deploy\compose.yml down` sem `-v`, preservando dados para inspeção. Expurgo destrutivo exige decisão explícita.
