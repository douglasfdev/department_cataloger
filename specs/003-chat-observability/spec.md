# Feature Specification: Simulador mínimo de chat e observabilidade do fluxo de IA

**Feature Branch**: Não criada nesta etapa; diretório da feature independente da branch.

**Created**: 2026-11-24

**Status**: Ready for planning

**Input**: User description: "preciso que você crie além do que já temos, um recurso de observabilidade com OpenTelemetry, e faça um frontend de simulação mais básico possível, para vermos um usuário interagindo com o chat e o fluxo chegando na IA para analisar para onde vai."

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Simular um contato e acompanhar a análise real (Priority: P1)

Como demonstrador autorizado, quero escrever uma mensagem sintética em um chat mínimo e acompanhar sua classificação real, para mostrar como o contato chega à IA e qual destino é proposto, sem confundir a simulação da pessoa com uma análise fictícia.

**Why this priority**: Entrega a demonstração ponta a ponta solicitada, sem exigir um produto completo de atendimento.

**Independent Test**: Com identidade de teste autorizada, catálogo publicado e serviço real de análise disponíveis, enviar uma mensagem sintética na interface e conferir protocolo, histórico de estados e resultado contra o processamento registrado. Não depende de painel de métricas ou avaliação humana.

**Acceptance Scenarios**:

1. **Given** acesso autorizado e mensagem sintética válida, **When** o demonstrador envia o texto, **Then** vê sua mensagem no histórico, o estado enviado e, somente após confirmação do serviço, o estado aceito e o protocolo.
2. **Given** contato aceito, **When** o processamento inicia a chamada real à IA e recebe resultado válido, **Then** o histórico mostra em classificação e classificado, com categoria, prioridade e departamento proposto provenientes do serviço, sem classificação local inventada.
3. **Given** classificação concluída mas entrega ainda não confirmada, **When** o usuário consulta o resultado, **Then** vê destino proposto e encaminhamento aguardando confirmação; somente evidência de disponibilização no destino permite indicar encaminhado.
4. **Given** análise inconclusiva ou destino inválido/inativo, **When** o serviço exige revisão, **Then** a interface indica pendente de revisão e seu motivo seguro, sem inventar destino ou declarar encaminhamento.
5. **Given** texto vazio, somente espaços ou acima de 10.000 caracteres, **When** há tentativa de envio, **Then** a interface explica a validação e não apresenta aceite nem classificação.
6. **Given** sessão não autenticada ou contato fora do escopo autorizado, **When** ocorre envio ou consulta, **Then** o acesso é negado sem expor conteúdo nem existência de contatos alheios.

---

### User Story 2 - Localizar uma mensagem no fluxo observado (Priority: P2)

Como operador autorizado, quero partir do protocolo para encontrar a sequência correlacionada de recebimento, processamento, chamada à IA, resultado e eventual encaminhamento, para entender onde o contato está e quanto tempo cada etapa consome.

**Why this priority**: Torna o percurso demonstrável e diagnosticável, inclusive quando ele atravessa processamento assíncrono.

**Independent Test**: Submeter contatos sintéticos pelo canal existente, sem usar o novo chat, e localizar suas operações na consulta operacional protegida e nos registros de observabilidade. Conferir também volumes e durações agregados em uma janela de teste conhecida.

**Acceptance Scenarios**:

1. **Given** contato processado pelo canal existente, **When** o operador localiza seu protocolo, **Then** consegue seguir as operações relacionadas até a chamada à IA e seu resultado, com etapa, instante, duração quando encerrada e desfecho; etapas não ocorridas não aparecem como concluídas.
2. **Given** processamento assíncrono com duas tentativas, **When** o operador examina a sequência, **Then** ambas são correlacionadas ao mesmo contato e individualizadas, preservando a falha original e o resultado posterior.
3. **Given** janela de teste com quantidade conhecida de contatos e tentativas, **When** o operador consulta indicadores, **Then** vê volumes de aceites, classificações concluídas, falhas, retentativas e durações por etapa, com definição, unidade e período, sem chamar esses indicadores de acurácia.
4. **Given** texto sintético contendo marcadores que imitam dado pessoal e segredo, **When** o fluxo produz telemetria, **Then** esses marcadores, o texto original, assunto resumido, credenciais e conteúdo bruto enviado/recebido da IA não constam de logs, traces ou métricas; protocolos não aparecem como labels de métricas.
5. **Given** indisponibilidade do destino da telemetria, **When** um contato é processado, **Then** a classificação não depende desse destino para concluir e a ausência de evidência observacional não é apresentada como sucesso ou fracasso do contato.

---

### User Story 3 - Entender falhas sem repetir contatos indevidamente (Priority: P3)

Como demonstrador autorizado, quero distinguir falha de envio, espera e falha de processamento e acompanhar recuperações existentes, para não interpretar ausência de resposta como sucesso nem criar contatos duplicados ao tentar novamente.

**Why this priority**: Mantém a demonstração confiável em condições adversas, sem ampliar a interface para administração de recuperação.

**Independent Test**: Preparar um contato sintético em falha e outro em recuperação pelo mecanismo operacional existente; abrir seus históricos no simulador e verificar explicação, tentativas e estado final, sem depender da tela de indicadores.

**Acceptance Scenarios**:

1. **Given** resposta de aceite perdida após registro, **When** o demonstrador repete o mesmo envio, **Then** o mesmo identificador de origem é reutilizado e o protocolo original é recuperado, sem novo contato; até confirmação, a interface informa aceite não confirmado.
2. **Given** indisponibilidade temporária da IA, **When** ocorre falha e retentativa prevista na política vigente, **Then** a interface distingue tentativa falha de falha terminal, mantém o protocolo e mostra a nova tentativa sem apagar a anterior.
3. **Given** limite de tentativas esgotado, **When** a falha terminal é registrada, **Then** o contato aparece como falhou, com etapa e motivo sanitizado, sem resultado fictício e sem iniciar recuperação administrativa pelo chat.
4. **Given** perda de conexão ou atualização atrasada, **When** o usuário permanece na tela ou volta a consultar o protocolo, **Then** vê o último estado confirmado e aviso de atualização indisponível/desatualizada, sem regressão causada por eventos antigos nem conclusão por tempo decorrido.

---

### Edge Cases

- Cliques repetidos e repetição após resposta perdida preservam identidade do envio; textos iguais enviados intencionalmente como novos contatos recebem identidades distintas. Identidade repetida com conteúdo diferente gera conflito explícito.
- Resultado da IA inválido, vazio, ambíguo ou com destino inexistente respeita a decisão de falha/revisão do serviço; não há escolha arbitrária na interface.
- Uma classificação pode estar concluída enquanto o encaminhamento falha: manter resultado válido e indicar separadamente a etapa falha.
- Eventos atrasados ou repetidos não apagam estados confirmados nem duplicam ocorrências; novas tentativas mantêm vínculo com o histórico anterior.
- Tempo de espera excedido na tela não significa falha terminal do serviço; recuperação de conexão retoma consulta, não reenvia automaticamente o contato.
- Telemetria parcial ou ausente deve ser identificada como evidência indisponível, nunca preenchida com etapas inventadas.
- Texto que tenta mudar instruções, permissões ou destino é conteúdo não confiável e não concede privilégios.
- Troca de sessão ou tentativa de acessar outro protocolo não pode revelar dados fora do escopo nem conservar histórico visível da sessão anterior.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: O simulador DEVE oferecer uma tela mínima com entrada de texto, ação de envio, histórico da sessão e resultado/estado por contato, identificada como simulação com dados sintéticos. DEVE validar texto de 1 a 10.000 caracteres, excluindo conteúdo só com espaços. Aceite: US1.1 e US1.5.
- **FR-002**: Cada envio válido DEVE percorrer o serviço existente e sua integração real de IA; o simulador NÃO DEVE fabricar classificações nem apresentar respostas de teste como reais. Indisponibilidade da integração real deve ser explícita. Aceite: US1.2 e US3.3, comparando resultado exibido com o registro do serviço.
- **FR-003**: O simulador DEVE distinguir enviado (ação local sem aceite confirmado), aceito (registro confirmado com protocolo), em classificação (análise iniciada), classificado (resultado válido registrado) e falhou (falha terminal confirmada, identificando etapa). DEVE também representar pendente de revisão e atualização indisponível quando aplicáveis, sem substituir um estado confirmado por inferência temporal. Aceite: US1.1–4 e US3.1–4.
- **FR-004**: O resultado DEVE exibir categoria, prioridade e destino proposto disponíveis, separando-os do estado de encaminhamento: não autorizado/pendente de revisão, aguardando confirmação, encaminhado ou falhou. Encaminhado significa disponibilizado no destino, não atendimento humano concluído. Aceite: US1.3–4 e falha de entrega após classificação.
- **FR-005**: O histórico DEVE correlacionar protocolo, operações e tentativas, mostrando etapa, instante, desfecho, duração de etapas encerradas e motivo sanitizado de erro; DEVE preservar tentativas anteriores e ordenar ocorrências sem regressão por eventos atrasados. Aceite: US2.1–2 e US3.2–4.
- **FR-006**: A observabilidade DEVE cobrir recebimento, espera/processamento assíncrono, chamada à IA, aplicação do resultado e encaminhamento quando ocorrer, preservando correlação entre essas operações. O operador autorizado DEVE conseguir localizar a sequência a partir do protocolo em consulta protegida. Aceite: US2.1–2, incluindo espera e entrega pendente.
- **FR-007**: O sistema DEVE disponibilizar indicadores de contatos aceitos, classificações concluídas, tentativas falhas, retentativas e durações das etapas. Contatos e tentativas DEVEM ser contados separadamente; cada indicador DEVE documentar definição, unidade (contatos, tentativas ou segundos), período consultado e dimensões permitidas de cardinalidade limitada. Protocolos, identidades individuais e texto livre NÃO DEVEM ser labels de métricas. Aceite: US2.3–4 com contagens conhecidas e inspeção das dimensões.
- **FR-008**: Logs, traces e métricas NÃO DEVEM conter mensagens brutas, assuntos resumidos, dados pessoais, segredos, credenciais, conteúdo bruto das solicitações/respostas da IA ou raciocínio interno do modelo. Apenas metadados operacionais necessários e motivos sanitizados podem ser registrados. Aceite: US2.4, incluindo falhas e retentativas.
- **FR-009**: Envio, histórico, resultado e consulta operacional DEVEM exigir autenticação e autorização apropriadas. O demonstrador acessa apenas contatos da sua identidade de teste; o operador acessa apenas o escopo operacional autorizado. Credenciais privilegiadas NÃO DEVEM ser expostas na interface. Aceite: US1.6 e inspeção de sessão, conteúdo entregue à interface e acesso cruzado entre identidades.
- **FR-010**: Repetir um envio de aceite incerto DEVE preservar sua identidade para recuperar o mesmo protocolo; criar novo contato DEVE ser uma ação distinta. Conteúdo divergente com identidade reutilizada DEVE ser rejeitado como conflito. Aceite: US3.1 e testes de cliques repetidos/conflito.
- **FR-011**: A interface DEVE refletir retentativas e recuperação executadas pelo fluxo existente, respeitando seus limites e permissões, sem iniciar tentativas ilimitadas nem adicionar comandos administrativos de reprocessamento. Aceite: US3.2–3, inclusive recuperação autorizada externa ao chat.
- **FR-012**: Perda de conexão ou falha na consulta DEVE manter o último estado confirmado com aviso explícito de desatualização; restabelecer consulta NÃO DEVE reenviar o contato. Aceite: US3.4 e comparação da quantidade de contatos antes/depois da reconexão.
- **FR-013**: Indisponibilidade de exportação da telemetria NÃO DEVE impedir aceite ou classificação nem gerar sucesso fictício; a consulta de observabilidade DEVE explicitar evidência indisponível quando não puder recuperá-la. Aceite: US2.5 e comparação com estados confirmados do contato.
- **FR-014**: O simulador NÃO DEVE apresentar confiança do modelo ou taxa de conclusão como taxa de acerto. Não haverá indicador de acurácia nesta feature; eventual confiança exibida deve ser rotulada como declaração do modelo, não qualidade comprovada. Aceite: inspeção dos resultados e indicadores na US2.3, inclusive ausência de avaliações humanas.
- **FR-015**: Por exigência explícita do usuário e da constituição v1.0.0, a instrumentação DEVE usar OpenTelemetry, logs estruturados e correlação entre operações. Esta é uma restrição mandatória, não uma escolha adicional de arquitetura. Aceite: verificação da conformidade da instrumentação e rastreabilidade da US2.1–2 na entrega.

### Key Entities *(include if feature involves data)*

- **Sessão de simulação**: Contexto de interação de um demonstrador autenticado com identidade de teste e histórico visível restrito ao seu escopo; não equivale a memória conversacional da IA.
- **Contato simulado**: Mensagem sintética, identidade estável de origem, protocolo quando aceito, instante de recebimento e estado confirmado. Utiliza o fluxo de contato existente.
- **Resultado de classificação**: Categoria, prioridade, destino proposto, situação de revisão e instante; deriva do resultado validado pelo serviço e não comprova entrega nem acurácia.
- **Encaminhamento observado**: Destino e situação de disponibilização efetiva, independente da conclusão da classificação.
- **Ocorrência correlacionada**: Etapa, instante, tentativa, identificador de correlação, duração e desfecho sanitizado, associada ao contato sem copiar sua mensagem para telemetria.
- **Indicador operacional**: Medida agregada com definição, unidade, período e dimensões controladas; distingue volumes de contatos e de tentativas.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: Em sessão com cinco demonstradores autorizados, pelo menos quatro conseguem enviar uma mensagem sintética e identificar seu protocolo e estado confirmado sem assistência em até dois minutos após acessar a tela.
- **SC-002**: Em 30 contatos sintéticos processados com serviços disponíveis, 100% dos resultados exibidos correspondem aos registros do serviço; em pelo menos 95%, cada mudança confirmada fica visível em até cinco segundos de sua disponibilidade para consulta. Essa meta mede acompanhamento, não prazo da decisão da IA.
- **SC-003**: Em 20 contatos com ao menos cinco falhas transitórias e cinco casos de revisão, 100% têm etapas e tentativas ocorridas identificáveis e correlacionadas; um operador autorizado localiza a etapa atual ou causa de falha de pelo menos 18 deles em até dois minutos por contato.
- **SC-004**: Em dez repetições de envio com resposta perdida e dez reconexões, não surge contato adicional por repetição involuntária e nenhum encaminhamento pendente/falho é apresentado como confirmado.
- **SC-005**: Em todos os cenários de acesso indevido e de marcadores sensíveis, há zero exposição de contatos alheios ou credenciais na interface e zero ocorrência dos conteúdos proibidos nos registros observacionais coletados, inclusive em falhas.
- **SC-006**: Em uma janela de teste delimitada com 20 contatos e número conhecido de tentativas, os indicadores de volume coincidem com as ocorrências registradas, distinguem contatos de tentativas e mostram unidades/período; nenhum indicador individualiza pessoas ou protocolos ou declara acurácia.
- **SC-007**: Em dez contatos enviados durante indisponibilidade apenas da exportação observacional, todos conservam confirmação e resultado consultáveis conforme o fluxo de negócio, sem depender da restauração da exportação; a falta de evidência observacional permanece explícita.

## Assumptions

- Escopo: demonstração interna em português com mensagens textuais sintéticas e identidade de teste. A pessoa é simulada; o recebimento, a classificação pela IA e o encaminhamento que o fluxo existente efetivamente confirmar são reais no ambiente de demonstração, sem afetar filas produtivas.
- O chat mínimo não é um assistente generativo: não promete respostas conversacionais da IA, memória entre mensagens, anexos, atendimento humano, administração de catálogo, cadastro de usuários ou novo mecanismo de recuperação. Cada envio representa um contato independente.
- Dependências: catálogo publicado, integração real de IA autorizada e disponível, ambiente isolado de demonstração, permissões e mecanismos existentes de recebimento, consulta, classificação e recuperação. Esta especificação não certifica que essas capacidades já estejam implementadas ou conformes; lacunas necessárias ao fluxo devem ser identificadas no planejamento.
- A interface usa estados de negócio existentes como fonte de verdade. Telemetria auxilia diagnóstico e não substitui registro de aceite, resultado ou confirmação de entrega; o usuário pode observar estados intermediários pelo histórico mesmo quando o processamento for rápido.
- Os limites e regras de classificação, revisão, idempotência e recuperação permanecem os vigentes. Esta feature não redefine política de prioridade nem garante entrega exatamente uma vez. Garantias e janelas de falha reais deverão ser documentadas no planejamento, sem promessas além da evidência.
- Retenção dos contatos e históricos segue a política vigente do ambiente; telemetria não deve exceder essa retenção. Ausência de política aprovada impede uso com dados reais; a demonstração utiliza apenas dados sintéticos. O histórico não pode atravessar sessões de usuários distintos sem autorização.
- A consulta de observabilidade pode utilizar recursos operacionais protegidos existentes; não se exige um painel analítico novo nem visualização de traces desenhada dentro do chat. Frameworks, serviços de armazenamento, protocolos de integração e arquitetura não são escolhidos nesta especificação.
- OpenTelemetry é restrição expressa do pedido e da constituição v1.0.0, que prevalece sobre referências históricas a uma constituição ainda não ratificada. Logs estruturados, proteção de dados e cardinalidade controlada também são obrigatórios.
- Ficam explicitamente adiados: dashboard operacional de chamados aguardando atendimento, ordenação por prioridade e desempate financeiro, coleta de avaliações humanas e painel de acurácia/cobertura. A discussão anterior não criou essas features. Se avaliação de qualidade for especificada futuramente, exigirá referência humana auditável e cobertura, nunca confiança do modelo como acerto.
- As metas de sucesso são propostas de aceite para ambiente de demonstração, não medições realizadas nem promessa de implementação. Cenários controlados de falha podem usar indução de indisponibilidade, mas dados fictícios de classificação não substituem o teste ponta a ponta com IA real. Nenhuma decisão crítica de escopo permanece sem padrão explícito.
