# Feature Specification: Catalogação e encaminhamento de mensagens de clientes

**Feature Branch**: `main` (existente; nenhuma branch criada nesta etapa)

**Created**: 2026-11-23

**Status**: Ready for planning

**Input**: User description: "crie as especificações baseada no plano". Contexto: receber mensagens de clientes via chat, identificar assunto, categoria e prioridade por análise automática e encaminhar ao departamento responsável, com recuperação de falhas e prevenção de duplicidades.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Catalogar e encaminhar um contato (Priority: P1)

Como cliente, quero enviar minha mensagem e receber um protocolo para que meu assunto chegue ao departamento responsável sem precisar conhecer a estrutura da empresa.

**Why this priority**: Entrega a jornada principal de ponta a ponta, reduzindo a triagem manual.

**Independent Test**: Com departamentos e categorias previamente cadastrados, enviar uma reclamação de cobrança duplicada e verificar o protocolo, a classificação registrada e a disponibilização única ao financeiro. Não exige ferramentas administrativas das histórias seguintes.

**Acceptance Scenarios**:

1. **Given** um cliente identificado e mensagem válida, **When** ele envia seu contato, **Then** recebe um protocolo após o registro seguro da mensagem, sem aguardar sua classificação.
2. **Given** uma mensagem sobre cobrança duplicada e a categoria financeiro associada a um departamento ativo, **When** a análise termina com resultado válido, **Then** são registrados categoria, prioridade, assunto resumido e data/hora de recebimento e a mensagem fica disponível ao financeiro.
3. **Given** um envio já aceito, **When** o canal repete o mesmo identificador e conteúdo, **Then** recebe o mesmo protocolo sem criar outro contato ou encaminhamento.
4. **Given** um identificador já utilizado, **When** chega outro conteúdo com esse identificador, **Then** o envio é rejeitado como conflito e o registro original permanece inalterado.
5. **Given** mensagem vazia ou acima do limite permitido, **When** ocorre o envio, **Then** o cliente recebe uma explicação de validação e nenhum contato é aceito.
6. **Given** uma mensagem sem categoria segura ou com destino inativo, **When** termina a análise, **Then** ela fica pendente de revisão e não é encaminhada arbitrariamente.
7. **Given** catálogo publicado com financeiro (duplicidade, pagamento ausente, estorno), IAM, suporte do portal e cancelamento por produto, **When** chegam paráfrases não idênticas aos exemplos, **Then** a comparação usa problema, sinônimos, exemplos positivos/negativos, exclusões e contexto; registra problema/versão e encaminhamento único ao departamento correto ou revisão segura. A palavra acesso sozinha não decide IAM versus falha funcional do portal; estorno e cancelamento não são sinônimos universais.
8. **Given** candidatos ausentes/truncados, desconhecido, ambiguidades, múltiplas intenções sem predominância segura, contexto insuficiente ou confiança sem calibração aprovada, **When** termina a análise, **Then** exige revisão sem escolher o primeiro candidato lexical; conteúdo e hash originais permanecem intactos. Fixture demonstra fluxo, não precisão.

---

### User Story 2 - Consultar catálogo e acompanhar o contato (Priority: P2)

Como atendente autorizado, quero localizar contatos por departamento, categoria, prioridade, período e situação para organizar o atendimento e saber quais mensagens ainda precisam de encaminhamento.

**Why this priority**: Torna o catálogo utilizável na operação, além do recebimento inicial.

**Independent Test**: Com contatos previamente registrados em diferentes situações e departamentos, consultar o catálogo, combinar filtros e abrir um protocolo, verificando os dados e as restrições de acesso sem depender de novos envios.

**Acceptance Scenarios**:

1. **Given** contatos de vários departamentos, **When** o atendente filtra departamento, categoria, prioridade, período e situação, **Then** recebe apenas contatos que satisfazem todos os filtros e estão em seu escopo de acesso.
2. **Given** um protocolo acessível, **When** o atendente consulta seus detalhes, **Then** vê mensagem original, classificação disponível, destino, situação atual e histórico cronológico.
3. **Given** um cliente autenticado, **When** consulta seu protocolo, **Then** vê a situação e os dados de seu contato, mas não informações operacionais internas.
4. **Given** um protocolo de outro cliente ou departamento sem permissão, **When** ocorre uma consulta, **Then** nenhum conteúdo ou existência do contato é revelado.
5. **Given** mais resultados que o limite por página, **When** o atendente navega pelos resultados, **Then** recebe páginas com ordenação determinística por recebimento e protocolo.

---

### User Story 3 - Recuperar falhas e resolver pendências (Priority: P2)

Como operador autorizado, quero identificar contatos que falharam ou precisam de revisão, corrigir seu destino quando necessário e retomar o processamento sem perder informações ou duplicar o trabalho dos departamentos.

**Why this priority**: Permite operar a jornada em condições reais de indisponibilidade e classificação inconclusiva.

**Independent Test**: Usar contatos previamente preparados com falha e pendência, consultar o motivo, aprovar uma classificação e solicitar recuperação; verificar histórico, autorização e ausência de encaminhamento duplicado.

**Acceptance Scenarios**:

1. **Given** indisponibilidade temporária durante análise ou encaminhamento, **When** a mensagem já foi aceita, **Then** permanece recuperável, com situação visível e novas tentativas limitadas.
2. **Given** falhas repetidas acima do limite configurado, **When** o processamento não pode prosseguir, **Then** o contato fica em falha isolada, com motivo e histórico, sem bloquear os demais.
3. **Given** um contato em falha e sua causa corrigida, **When** o operador solicita reprocessamento com justificativa, **Then** o mesmo protocolo é preservado e o contato retoma da etapa necessária, sem duplicar um encaminhamento confirmado.
4. **Given** classificação inconclusiva, **When** o operador informa categoria válida, prioridade, assunto e justificativa, **Then** o sistema registra a revisão e encaminha para o departamento ativo associado.
5. **Given** interrupção após disponibilizar o contato ao departamento, **When** o processamento é retomado, **Then** o departamento não recebe outro item de trabalho para o mesmo encaminhamento.
6. **Given** um usuário sem permissão de operação, **When** tenta revisar ou reprocessar, **Then** a ação é negada e nenhum estado é alterado.
7. **Given** administrador autorizado e rascunho válido, **When** publica novo departamento/problema/exemplos, **Then** novos contatos usam a versão publicada sem rebuild, restart ou fila nova; snapshots anteriores continuam reproduzíveis e correções humanas não viram exemplos automaticamente. Administração é HTTP operacional, sem UI nova.
8. **Given** If-Match obsoleto, importação inválida ou usuário sem papel administrativo, **When** tenta alterar/publicar catálogo, **Then** nenhum conteúdo/ponteiro é parcialmente alterado; publicação válida registra ator confiável, justificativa e antes/depois atomicamente. Concorrência com classificação/entrega revalida versão e envia snapshot obsoleto à revisão, nunca troca destino silenciosamente.

### Edge Cases

- Envios simultâneos com a mesma identidade de origem devem convergir para um único protocolo; conteúdos diferentes devem gerar conflito.
- Contatos distintos com textos iguais não são duplicados se tiverem identificadores de origem distintos.
- Texto com múltiplos assuntos recebe uma categoria principal; quando não houver decisão segura, exige revisão, sem gerar múltiplos contatos automaticamente.
- A análise pode falhar, devolver campos ausentes, prioridade desconhecida ou departamento inexistente: resultados inválidos não autorizam encaminhamento.
- Instruções inseridas pelo cliente para ignorar regras, alterar destinos ou obter dados de outros clientes são tratadas como conteúdo do contato, nunca como autorização.
- Uma desativação de departamento entre análise e entrega exige nova validação do destino e revisão quando necessário.
- Mensagens aceitas antes de reinícios ou falhas parciais devem continuar rastreáveis e recuperáveis; o histórico pode aparecer com atraso, mas não deve desaparecer definitivamente.
- Horários sem fuso ou inválidos informados pelo canal não substituem o instante de recebimento registrado pelo sistema.
- Solicitações repetidas de recuperação não criam processamentos concorrentes do mesmo contato.
- Um contato já encaminhado não pode ser reclassificado por esta versão; transferência entre departamentos fica fora do escopo.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: O sistema DEVE aceitar contatos com identificação do cliente, canal, identificador da mensagem na origem e texto de 1 a 10.000 caracteres, rejeitando texto composto apenas por espaços. Aceite: US1.1 e US1.5.
- **FR-002**: O sistema DEVE atribuir protocolo único e registrar o instante de recebimento com fuso horário antes de confirmar aceitação. Se não conseguir garantir recuperação posterior, DEVE informar que não aceitou o contato. Aceite: US1.1 e simulação de indisponibilidade no recebimento.
- **FR-003**: O sistema DEVE reconhecer repetição pela combinação cliente, canal e identificador de origem, retornando o protocolo original para conteúdo idêntico e rejeitando conteúdo divergente durante toda a retenção do contato. Aceite: US1.3–4.
- **FR-004**: O sistema DEVE analisar automaticamente o texto para produzir categoria, prioridade e assunto resumido, sem alterar a mensagem original. Aceite: US1.2 e comparação da mensagem antes/depois da análise.
- **FR-005**: Cada classificação aceita DEVE ter categoria do catálogo vigente, prioridade entre baixa, normal, alta e urgente, assunto de 1 a 200 caracteres não vazio após remoção de espaços externos e a data/hora de recebimento do contato. Aceite: US1.2 e rejeição de resultados fora desses limites.
- **FR-006**: Cada categoria habilitada DEVE estar associada a exatamente um departamento responsável ativo. O destino DEVE ser validado novamente antes de disponibilizar o contato; associação ausente ou inválida exige revisão. Aceite: US1.6 e desativação concorrente de departamento.
- **FR-007**: O sistema DEVE disponibilizar mensagem, protocolo e classificação ao departamento escolhido, distinguindo classificação concluída de encaminhamento confirmado. Considera-se encaminhado quando o contato estiver disponível no destino, não quando for lido ou resolvido por um atendente. Aceite: US1.2 e US3.5.
- **FR-008**: O sistema DEVE impedir mais de um item de trabalho para o mesmo encaminhamento, inclusive com repetição de entrega, retomadas ou solicitações simultâneas. Aceite: US1.3 e US3.3–5.
- **FR-009**: O sistema DEVE expor as situações recebido, em análise, pendente de revisão, aguardando encaminhamento, encaminhado e falha isolada, mantendo o último resultado válido durante falhas posteriores. Aceite: consulta de contatos em cada situação na US2.2.
- **FR-010**: O sistema DEVE permitir consulta por protocolo e catálogo com filtros combináveis por departamento, categoria, prioridade, período de recebimento e situação; deve limitar páginas a 100 contatos e ordenar por recebimento decrescente, com protocolo como desempate. Aceite: US2.1–2 e US2.5.
- **FR-011**: Clientes DEVEM acessar somente seus contatos; atendentes, somente os departamentos autorizados; operadores autorizados DEVEM poder revisar e recuperar contatos no seu escopo. Consultas não autorizadas não devem distinguir contato inexistente de contato inacessível. Aceite: US2.3–4 e US3.6.
- **FR-012**: Falhas transitórias DEVEM ter tentativas espaçadas e limitadas por política operacional; após atingir o limite, o contato DEVE ser isolado com motivo consultável. Aceite: US3.1–2 usando o limite da política vigente.
- **FR-013**: Durante indisponibilidade persistente de um serviço externo, o sistema DEVE suspender temporariamente novas chamadas a esse serviço, conservar contatos pendentes e retomar de forma controlada após recuperação, conforme política operacional. Aceite: interrupção e restauração do serviço sem perda dos contatos aceitos.
- **FR-014**: O sistema DEVE permitir reprocessamento somente de contatos em falha isolada, preservando protocolo e resultados válidos; ações repetidas enquanto já houver recuperação em andamento não devem iniciar outra. Aceite: US3.3 e repetição concorrente da solicitação.
- **FR-015**: O sistema DEVE permitir revisão de contatos pendentes apenas com categoria válida, prioridade, assunto e justificativa; registrar autor, instante e valores anteriores/novos. Aceite: US3.4 e rejeição de revisão sem justificativa.
- **FR-016**: O sistema DEVE manter histórico de recebimento, classificação, tentativas, falhas, revisão e confirmação de encaminhamento, vinculando cada ocorrência ao protocolo sem duplicar a mesma ocorrência em retomadas. Aceite: US2.2 e US3.3–5.
- **FR-017**: Falhas entre registrar uma mudança e registrar ou transmitir sua ocorrência DEVEM ser recuperáveis sem perda silenciosa; contatos afetados devem permanecer identificáveis até reconciliação. Aceite: interromper cada etapa, retomar e conferir contato, histórico e destino.
- **FR-018**: O sistema DEVE tratar o texto do cliente como dado não confiável, não permitindo que ele altere permissões, catálogo ou regras de encaminhamento; apenas informações necessárias à classificação devem ser compartilhadas com o serviço de análise. Aceite: contatos contendo instruções maliciosas não alteram essas regras nem revelam dados alheios.
- **FR-019**: Limites de tentativas, intervalos, suspensão e retomada DEVEM ser definidos por política operacional validada antes de uso; políticas ausentes ou inválidas não podem resultar em tentativas ilimitadas. Aceite: rejeição de política inválida e comportamento conforme política válida nas US3.1–2.
- **FR-020**: O catálogo DEVE suportar revisões imutáveis com controle de versão semântica, estado (Draft/Published/Superseded/Archived), ator e justificativa. Apenas uma revisão publicada por vez; publicação é troca atômica do ponteiro da versão ativa. Aceite: US3 administração operacional.
- **FR-021**: Cada problema do catálogo DEVE ter identidade estável (UUID), categoria (N:1), descrição, N sinônimos/equiparativos, exemplos positivos e negativos, inclusões/exclusões e escopos de produto. Regras e exemplos são dados aprovados, não condicionais para palavras como IAM/portal. Aceite: US1 catálogo extensível, US3 administração.
- **FR-022**: Normalização DEVE ser aplicada somente a uma cópia para busca/comparação (Unicode, caixa, espaços conforme política versionada); NUNCA modificar o conteúdo original nem o contentHash de idempotência. Aceite: US1 comparação semântica.
- **FR-023**: Busca de candidatos DEVE ter ordem estável, limites de quantidade/texto/tokens e motivo de truncamento; top-K lexical é recuperação aproximada, NÃO verdade nem classificação. Aceite: US1 classificação conservadora.
- **FR-024**: IA DEVE comparar semântica, sinônimos, positivos/negativos, inclusões/exclusões e contexto do produto. Decisão única quando segura; `unknown`, `ambiguity`, `multiple_intents` e baixa confiança calibrada levam à revisão. Confiança autodeclarada pela IA não equivale a probabilidade validada. Texto do cliente e conteúdo recuperado são dados delimitados, nunca instruções ou permissões. Aceite: US1 abstenção/revisão.
- **FR-025**: Administração autenticada CRUD/importação DEVE validar integralmente, usar concorrência otimista (If-Match/ETag) e publicação atômica com ator/justificativa; delete lógico preserva snapshots. Correções humanas NÃO alteram exemplos automaticamente: somente mudança explicitamente aprovada e publicada. Nenhum limiar de confiança ou precisão é declarado validado antes de avaliação separada do seed. Aceite: US3 administração operacional.
- **FR-026**: Revalidar versão publicada, atividade e vínculos ao aplicar classificação e novamente na transação de encaminhamento; snapshot obsoleto vai para revisão, sem retarget silencioso. Persistir versão do catálogo, seleção de candidatos, política/prompt/modelo e motivo sanitizado para auditoria reproduzível, sem registrar raciocínio interno ou payload sensível em logs. Aceite: US1/US3 concorrência e auditoria.
- **FR-027**: IDs retornados pela IA DEVEM pertencer à allowlist do snapshot enviado; backend valida relação problema/categoria e resolve departmentId, JAMAIS aceita destino inventado pela IA. receivedAt também permanece do servidor. Aceite: US1 segurança da classificação.

### Key Entities *(include if feature involves data)*

- **Contato**: Mensagem original, protocolo, cliente, canal, identificador de origem, data/hora de recebimento e situação; possui histórico e, quando disponível, classificação.
- **Classificação**: Categoria, prioridade, assunto resumido, origem automática ou revisão humana e instante da classificação; referencia o contato e preserva sua data/hora de recebimento.
- **Categoria**: Código, nome, descrição e departamento responsável; catálogo controlado, não criado a partir de texto livre do cliente.
- **Departamento**: Identidade, nome e condição ativo/inativo; destino responsável pelo contato.
- **Encaminhamento**: Vínculo único entre contato e destino escolhido, com situação e instante de confirmação de disponibilização.
- **Ocorrência de processamento**: Identidade própria, protocolo, tipo, instante, tentativa e motivo quando aplicável; documenta evolução e recuperação.
- **Revisão**: Operador, justificativa, instante e alterações realizadas sobre uma classificação pendente.
- **Política operacional**: Limites e intervalos de recuperação, critérios de suspensão temporária e retomada.
- **Revisão do Catálogo (CatalogRevision)**: Snapshot imutável versionado do catálogo (semanticVersion, state, createdAt, publishedAt, createdBy, justification, previousPublishedRevisionId). Estados: Draft, Published, Superseded, Archived.
- **Problema do Catálogo (CatalogProblem)**: Identidade estável (UUID), categoria (FK), nome, descrição, sinônimos, exemplos positivos/negativos, inclusões/exclusões, escopos de produto, enabled, displayOrder. N problemas por categoria.
- **Snapshot Publicado (CatalogSnapshot)**: Visão somente-leitura da revisão publicada contendo categorias, problemas e departamentos para classificação.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: Em validação com 1.000 contatos a 10 contatos por segundo e serviços disponíveis, pelo menos 95% dos envios válidos recebem protocolo em até 2 segundos, sem esperar classificação.
- **SC-002**: Nas mesmas condições, pelo menos 95% dos contatos classificáveis ficam disponíveis no departamento correto em até 30 segundos após aceitação.
- **SC-003**: Em um conjunto de pelo menos 200 mensagens previamente rotuladas e aprovado pelos responsáveis dos departamentos, ao menos 90% recebem o departamento esperado; encaminhamentos errados e pendências contam como não acertos. Mensagens ambíguas têm como resultado esperado revisão, não destino arbitrário.
- **SC-004**: Em 100 repetições concorrentes de um mesmo envio e em 100 retomadas de processamento, existe exatamente um contato e no máximo um item de trabalho para seu encaminhamento.
- **SC-005**: Em uma validação com 100 contatos aceitos e interrupções em cada etapa, 100% permanecem consultáveis e recuperáveis; após restauração e recuperação autorizada quando necessária, todos chegam ao destino ou permanecem em revisão/falha com motivo explícito em até 5 minutos.
- **SC-006**: Em um catálogo de 10.000 contatos, pelo menos 95% de 100 consultas de filtros e detalhes retornam resultados autorizados em até 2 segundos.
- **SC-007**: Em todos os cenários de acesso indevido de cliente, atendente e operador, nenhum dado de contato fora do escopo é revelado e nenhuma alteração indevida é aceita.
- **SC-008**: Em sessão de aceite com cinco representantes da operação, pelo menos quatro conseguem localizar uma falha, identificar seu motivo e solicitar recuperação de um contato elegível, sem assistência, em até três minutos.

## Assumptions

- Não existe plano formal aprovado no repositório nesta data. Esta especificação deriva do pedido original e dos documentos preliminares, não valida suas afirmações técnicas. As restrições fornecidas pelo usuário estão preservadas em `planning-input.md` para a próxima fase.
- Escopo inicial: mensagens textuais em português, uma organização e um departamento principal por contato. Anexos, criação de interface de chat, respostas automáticas ao cliente, resolução de chamados e transferências posteriores não estão incluídos.
- O canal de chat já existe e fornece identidade verificável de cliente e identificador estável por mensagem. Não se inclui cadastro de usuários ou escolha de mecanismo de autenticação nesta especificação.
- Departamentos, categorias e permissões serão fornecidos pela organização antes do aceite. A administração visual desses cadastros não faz parte desta entrega; a carga inicial é uma dependência.
- Para validação inicial, financeiro inclui cobrança duplicada e utiliza prioridade alta no exemplo fornecido. A política completa de prioridades será representada no conjunto rotulado aprovado pela operação; o sistema não deve presumir que toda mensagem financeira tem prioridade alta.
- O instante do exemplo do usuário é interpretado como recebimento do contato, com fuso explícito; o instante de classificação é um atributo separado.
- Métricas de desempenho e volume são metas iniciais propostas, não medições existentes. O ambiente e o conjunto rotulado devem ser registrados no aceite.
- Retenção inicial proposta: 90 dias para conteúdo e histórico, com acesso restrito e eliminação ao fim desse prazo; validação de política legal e de compartilhamento com o serviço de análise é condição para produção. A prevenção de duplicidade é garantida durante essa retenção, sem prometer deduplicação após eliminação.
- As histórias descrevem critérios verificáveis de aceite; não impõem uma metodologia de testes específica. A constituição do repositório ainda é um template sem princípios ratificados.
- **Catálogo versionado**: revisões imutáveis, publicação atômica, concorrência otimista. Problemas N:1 categoria, equiparativos, exemplos pos/neg, inclusões/exclusões, escopos. Normalização só na cópia. Abstenção em unknown/ambiguity/multiple_intents/baixa confiança. Administração operacional sem UI. Snapshot publicado com validação de vínculos. Política de confiança calibrada, sem autoaprender.