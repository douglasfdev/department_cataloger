<!--
Sync Impact Report — material temporário para revisão; remover antes do commit.
Versão: template sem versão ratificada → 1.0.0 (adoção inicial aprovada pelo usuário).
Princípios preenchidos:
- Slot 1 → I. Arquitetura e separação de responsabilidades.
- Slot 2 → II. Confiabilidade e integridade dos dados.
- Slot 3 → III. Qualidade e validação.
- Slot 4 → IV. Segurança e privacidade.
- Slot 5 → V. Observabilidade e avaliação responsável da IA.
Seções adicionadas/preenchidas: Restrições e escopo das regras;
Fluxo de desenvolvimento e gates de qualidade; Governance.
Seções removidas: nenhuma; exemplos e placeholders do scaffold substituídos.
TODOs e placeholders adiados: nenhum.
Templates e comandos dependentes: não alterados; leem a constituição em runtime.
A adoção não certifica conformidade retroativa da implementação existente.
-->

# LozefMessageCatalogService Constitution

## Core Principles

### I. Arquitetura e separação de responsabilidades

- O domínio e os casos de uso DEVEM permanecer independentes das implementações de banco,
  mensageria, IA e interface de usuário.
- Integrações com infraestrutura DEVEM ocorrer por portas e adaptadores.
- Regras de classificação, prioridade e desempate DEVEM ser centralizadas e testáveis;
  NÃO DEVEM ser definidas exclusivamente no dashboard.

Essas regras mantêm o comportamento de negócio consistente entre interfaces e permitem
validá-lo sem depender dos serviços externos.

### II. Confiabilidade e integridade dos dados

- Processamento assíncrono DEVE prever idempotência, retentativas e recuperação de falhas.
- Mensagens só DEVEM ser confirmadas após a conclusão bem-sucedida da operação necessária.
- Garantias de entrega DEVEM ser documentadas. Atomicidade e entrega exatamente uma vez
  NÃO DEVEM ser declaradas sem comprovação técnica.
- Migrações e operações destrutivas DEVEM ser revisadas e autorizadas antes da execução
  em ambientes compartilhados.

A documentação das janelas de falha e das possíveis duplicações DEVE corresponder às
propriedades reais das integrações, evitando garantias que o sistema não oferece.

### III. Qualidade e validação

- Regras de negócio novas ou alteradas DEVEM ter testes automatizados.
- Alterações em contratos e integrações DEVEM ter testes compatíveis com o risco;
  a seleção desses testes e os riscos cobertos DEVEM ser registrados no plano.
- Correções de defeitos DEVEM incluir teste de regressão quando tecnicamente viável.
  Se inviável, a justificativa e a validação alternativa DEVEM ser registradas.
- O build e os testes relevantes DEVEM passar antes de uma entrega ser declarada concluída.
- Verificações não executadas e limitações de validação DEVEM ser explicitadas no relatório
  de entrega; resultados não observados NÃO DEVEM ser apresentados como aprovados.

### IV. Segurança e privacidade

- Segredos NÃO DEVEM ser versionados.
- Dashboards e ações de avaliação humana DEVEM ter autenticação e autorização apropriadas
  às operações e aos dados expostos, com permissões documentadas nos contratos.
- Logs, traces e métricas NÃO DEVEM expor conteúdo de chamados, credenciais ou dados
  pessoais sem necessidade documentada e proteção explícita.
- Identificadores individuais, como protocolos, NÃO DEVEM ser labels de métricas.
  Sua consulta DEVE ocorrer pela interface operacional protegida.

Essas restrições reduzem exposição de dados e evitam cardinalidade sem controle nas métricas.

### V. Observabilidade e avaliação responsável da IA

- A instrumentação DEVE usar OpenTelemetry, logs estruturados e correlação entre operações.
- Métricas DEVEM ter definição, unidade, período e cardinalidade controlada documentados.
- Confiança declarada pelo modelo NÃO DEVE ser tratada como taxa de acerto.
- A acurácia de encaminhamento DEVE usar avaliações humanas registradas como referência.
- A cobertura de avaliação DEVE ser exibida junto à acurácia. Ausência de avaliações
  DEVE ser indicada como ausência de dados, não como 0% ou 100% de acerto.
- A previsão original e a avaliação humana DEVEM ser registradas de forma auditável.

A separação entre previsão e avaliação permite medir qualidade observada sem confundi-la
com a autoconfiança do modelo ou ocultar a parcela ainda não avaliada.

## Restrições e escopo das regras

- Regras específicas de uma feature, como o desempate financeiro, DEVEM permanecer em sua
  especificação e ser verificáveis por seus critérios de aceitação.
- Esta constituição define princípios transversais; NÃO substitui especificações, contratos
  ou planos técnicos de cada feature.
- Pendências existentes DEVEM ser registradas e tratadas por prioridade de risco.
  A adoção desta versão NÃO constitui evidência de conformidade do sistema atual.

## Fluxo de desenvolvimento e gates de qualidade

- Cada feature DEVE ter especificação, plano e tarefas coerentes antes da implementação.
- O plano DEVE verificar conformidade com esta constituição antes e depois do desenho técnico.
- Cada verificação DEVE identificar princípios atendidos, pendências e eventuais exceções.
- Entregas incrementais DEVEM incluir critérios de aceitação e instruções de validação.
- Uma entrega NÃO DEVE ser declarada concluída enquanto seus gates obrigatórios não forem
  atendidos ou suas exceções não estiverem explicitamente aprovadas e documentadas.

## Governance

- Esta constituição rege as decisões transversais do projeto. Especificações, planos e
  revisões DEVEM verificar sua conformidade com os princípios aqui definidos.
- Alterações DEVEM ter aprovação explícita do responsável pelo projeto, registro da versão,
  data e descrição do impacto. Quando afetarem trabalho existente, DEVEM registrar o plano
  de adequação correspondente.
- O versionamento DEVE seguir SemVer: MAJOR para remoções ou redefinições incompatíveis de
  princípios; MINOR para novos princípios ou expansão material de orientação; PATCH para
  esclarecimentos e correções sem mudança semântica.
- Exceções DEVEM documentar motivo, escopo, riscos e aprovação. Uma exceção aprovada permite
  o avanço apenas no escopo autorizado e NÃO DEVE ser reportada como conformidade.
- Revisões de mudanças DEVEM verificar os princípios aplicáveis e registrar evidências de
  validação ou pendências. Débitos existentes NÃO DEVEM ser ocultados por uma nova aprovação.

**Version**: 1.0.0 | **Ratified**: 2026-11-24 | **Last Amended**: 2026-11-24
