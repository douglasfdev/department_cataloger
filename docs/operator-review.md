# Revisão administrativa de contatos

## Acesso e uso

1. Aplique a migração **AddPersistedAiAnalysis** no ambiente desejado antes de iniciar API/workers atualizados. Ela adiciona apenas `contacts.AiAnalysisJson` (nullable); não executa IA nem preenche contatos antigos. Não foi aplicada ao banco do usuário durante a implementação.
   ```powershell
   dotnet ef database update --project src/adapters/LozefMesageCatalogService.Adapter.Infrastructure --startup-project src/adapters/LozefMessageCatalogService.Adapter.WebAPI --context CatalogDbContext
   ```
   Confira explicitamente a connection string antes de executar.
2. Abra `/review/` na mesma origem da API. A página estática é pública, **os dados e comandos exigem operador autenticado**.
3. Informe um JWT com `role=operator`. Apenas em Development sem JWT configurado, escolha Desenvolvimento e informe um sujeito para os cabeçalhos `X-Dev-*`. Isso não substitui autenticação de produção.
4. Conecte, consulte a lista (25 itens/página; pendentes por padrão) ou informe o protocolo. `/review/?contactId=<UUID>` abre o protocolo após conectar.
5. Compare a mensagem original, o resultado estruturado persistido da IA, a **Evidência de indexação** e a decisão vigente. A evidência mostra versão/revisão do catálogo publicado, número de buscas, correspondências, truncamento, IDs recuperados e o trecho exato citado para prioridade não normal. Consultas do modelo não são persistidas. Truncamento ou ausência de publicação impedem autoencaminhamento. Em `pendingReview`, abra o modal, selecione uma categoria ativa, prioridade `low|normal|high|urgent`, assunto de 1–200 caracteres e justificativa de 1–1000 caracteres. Confirme explicitamente.
6. Atualize para acompanhar o estado. Confirmar revisão solicita despacho, **não significa entrega confirmada**.

O simulador liga à revisão com o protocolo. O retorno usa `/simulator/?contactId=...`; a identidade do cliente deve continuar sendo a proprietária do contato, pois as verificações de ownership existentes permanecem. Não são transferidos tokens, identidade ou conteúdo entre páginas. Consultas/revisões não chamam IA; enviar pelo simulador pode chamar IA real conforme sua configuração.

## Diagnóstico de 403 no modo Desenvolvimento

A tela envia `X-Dev-Subject: demo-user` e `X-Dev-Roles: operator`; o token deve ficar vazio nesse modo. O handler precisa construir a identidade com `NameClaimType = "sub"` e `RoleClaimType = "role"`, assim como o JWT. Sem esse mapeamento, o ASP.NET procura o tipo padrão `ClaimTypes.Role`: autentica o sujeito, mas `[Authorize(Roles = "operator")]` retorna 403 **antes** de executar `EnsureOperator()`. O adapter de identidade já lê `role`, por isso testes que chamavam apenas o controller não detectavam o problema.

Após atualizar o código, pare **somente a sessão da WebAPI no Rider que você iniciou**, recompile e inicie novamente. Recarregar a página não atualiza o handler do servidor em execução. Abra `/review/`, escolha Desenvolvimento, deixe Token JWT vazio, informe `demo-user` e conecte. Não remova `[Authorize]` nem `EnsureOperator` para contornar o erro. Em ambiente com JWT configurado, use JWT válido com `role=operator`; os cabeçalhos de desenvolvimento não são aceitos. Fora de Development, a ausência de configuração JWT continua impedindo a inicialização.

## Contrato

- `GET /api/v1/operator/contact-reviews?pendingOnly=true&cursor=...`: lista restrita a operadores, paginação pelo cursor assinado existente.
- `GET /api/v1/operator/contact-reviews/categories`: categorias habilitadas de departamentos ativos (não hard-coded).
- `GET /api/v1/operator/contact-reviews/{id}`: texto original, snapshot `aiAnalysis`, classificação vigente, decisões humanas e `ETag: "<version>"`. Respostas sem cache. Não expõe payload bruto do provedor, prompts, tokens, IDs de worker ou dados de transporte.
- `POST /api/v1/contacts/{id}/review`: contrato existente, com `If-Match` **exatamente igual ao ETag consultado** e corpo `{ operationId, category, priority, subject, justification }`.
- `operationId` é um **novo UUID da intenção de revisão**, não o ID da operação Classify. Repetições da mesma tentativa usam o mesmo UUID, corpo e ETag. O modal congela o pedido em falhas de rede/5xx para permitir repetição exata, bloqueando submissões simultâneas. Não há retry automático de POST.
- `412`: versão obsoleta; atualizar e decidir novamente. `409`: estado/intent conflitante. `428`: falta If-Match. `422`: validação. `401/403`: autenticação/autorização. Os dados permanecem somente na memória; nenhum token no URL/storage/log.

## Persistência e limites

O resultado `ClassificationResult` é persistido atomicamente com a classificação guardada pela versão, inclusive resultados sem proposta. Revisão humana preserva esse snapshot e a mensagem original; os campos vigentes e o recibo humano ficam separados. Um resultado com `needsReview=true` e campos ausentes não é inventado como proposta. `aiAnalysis=null` significa **sem snapshot disponível**, inclusive contatos anteriores à migração; a tela não tenta reconstruí-lo da classificação humana ou de telemetria. Não há backfill nem chamada adicional ao modelo. Confiança exibida é autodeclarada, não calibrada.

A página não é uma conversa multi-turn: mostra o conteúdo original do contato persistido. Não há edição fora de `pendingReview` nem confirmação de entrega pela UI. A lista e detalhe usam PostgreSQL, não dependem do histórico Mongo. Retenção acompanha a linha do contato. O hash de idempotência agora vincula justificativa e ator, além dos campos anteriores: recibos antigos com o hash anterior não são replayáveis com esse código (retornam conflito), sem reaplicar decisões.

## Verificação segura

```powershell
dotnet test tests/LozefMessageCatalogService.UnitTests --no-restore
dotnet test tests/LozefMessageCatalogService.ContractTests --no-restore --filter FullyQualifiedName~ContactReview
node --check src/adapters/LozefMessageCatalogService.Adapter.WebAPI/wwwroot/review/review.js
```

Esses testes usam doubles em memória, sem contatos reais, serviços externos ou chamadas de IA. A suíte completa de integração requer stack isolada e não deve apontar ao banco do usuário. Não foi iniciada nenhuma instância WebAPI para esses testes; não há PID de servidor criado a encerrar. Nunca encerrar todos os processos `dotnet` (IDE/MSBuild podem usá-los).
