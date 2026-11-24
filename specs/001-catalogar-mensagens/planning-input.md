# Insumos técnicos para o planejamento

Este arquivo preserva restrições explícitas do pedido original sem introduzir detalhes de implementação na especificação de negócio. Não é um plan.md aprovado.

## Restrições solicitadas

- Jornada: Cliente → backend → IA → Departamento.
- Backend com API publisher, RabbitMQ e Wolverine; configurações de filas, exchanges e demais parâmetros em appsettings, com segredos fora de arquivos versionados.
- Circuit breaker, idempotência, retry limitado e DLQ.
- Análise de IA com tool específica e saída estruturada contendo categoria, prioridade, assunto e data/hora. Exemplo original: {"category":"financeiro","priority":"high","assunto":"cobrança duplicada","dateTime":"23-11-2026 11:00"}. O contrato futuro deverá esclarecer fuso e representação interoperável; `high` corresponde à prioridade alta da especificação.
- PostgreSQL para dados de negócio; MongoDB para eventos com pattern outbox.
- Arquitetura hexagonal; avaliar Strategy, Factory, Builder, Observer, Adapter e Decorator em responsabilidades concretas, evitando classes sem necessidade.

## Direção atualizada de frontend e runtime

Backend e workers integralmente .NET 10. Node.js fica restrito ao frontend Nuxt, que consumirá a API HTTP .NET. Não usar npm para restaurar ou iniciar o backend. Esta feature e suas tarefas atuais cobrem o backend; o frontend requer planejamento de telas, autenticação, runtime config, CORS e implantação, sem duplicar regras de negócio no Nuxt.

## Questões técnicas obrigatórias para a fase plan

1. Definir fonte de verdade e protocolo recuperável entre PostgreSQL, MongoDB e mensageria. Não existe atomicidade automática entre esses bancos. A solução deve demonstrar recuperação em cada janela de falha de FR-017; se exigir outbox transacional adicional no PostgreSQL, explicitar a decisão e sua compatibilidade com o pedido.
2. Separar outbox (entrega confiável) de event sourcing (reconstrução do estado por eventos). Event sourcing não foi solicitado.
3. Usar garantias honestas: entrega pode repetir; efeitos de negócio precisam de deduplicação persistente. Uma restrição única isolada não garante exactly-once ponta a ponta.
4. Verificar versões e suporte efetivo do Wolverine para transportes, persistência e recuperação escolhidos, sem presumir integração MongoDB nativa.
5. Especificar contrato e validação da tool, catálogo permitido, resultado inconclusivo, segurança contra instruções no texto e minimização de dados enviados ao provedor.
6. Definir orçamento de retries, comportamento de circuit breaker, isolamento/DLQ e reprocessamento autorizado, sem multiplicar tentativas entre camadas.
7. Definir contratos de recebimento, consulta e operação; eventos versionados; confirmação do destino; políticas de acesso e retenção.
8. Substituir, na documentação da feature, orientações Node/npm dos documentos preliminares por comandos coerentes com a solução .NET, sem tratar o quickstart existente como validado.

## Documentos preliminares

`research.md`, `data-model.md`, `contracts/api-contracts.md`, `quickstart.md` e `completion_report.md` na raiz são legados preliminares e não prova de planejamento concluído. Não foram sobrescritos nesta etapa. O endpoint de streaming sugerido anteriormente não é requisito desta feature.
