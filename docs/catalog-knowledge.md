# Conhecimento do catálogo para classificação automática

A IA só consulta o **snapshot publicado** (`CatalogRevisionSnapshots` + ponteiro `CatalogPublications`). Rascunhos, tabelas administrativas vivas e fixtures não são usados na classificação. Sem publicação, o resultado é `catalog_not_published` e vai para revisão; nenhuma causa é inventada.

## Como popular e publicar

1. Prepare um JSON no formato de `scripts/data/catalog.seed.json`: `version`, `justification`, `categories` (com `departmentId` existente e `problemIds`) e `problems`.
2. Garanta que cada problema tenha conteúdo útil para busca lexical: `name`, `description`, `synonyms`, `positiveExamples`, `negativeExamples`, `inclusions`, `exclusions` e, quando aplicável, `productScopes`. Exemplos negativos e exclusões reduzem falsos positivos; inclusões distinguem causas parecidas.
3. Valide e importe pelo caminho administrativo real, nunca por SQL manual em produção. O seeder local faz dry validation implícita no import e publica pelo mesmo `ICatalogAdministrationPort` usado pela aplicação:
   ```powershell
   dotnet run --project src/tools/CatalogSeed -- --connection-string "<postgres>" --seed scripts/data/catalog.seed.json --actor "<operador>"
   ```
   Em produção, use o CRUD/import autenticado e publique com ator e justificativa. Editar tabelas publicadas diretamente não atualiza o snapshot congelado.
4. Confirme que a versão publicada é a esperada antes de habilitar classificação real. A publicação é atômica; uma revisão publicada nunca é alterada no lugar.
5. Faça um teste controlado com uma mensagem sem dados pessoais. A resposta deve trazer a versão atual e IDs existentes. Se não houver candidato, o esperado é revisão, não uma categoria improvisada.

Não execute essas etapas no banco do usuário sem aprovação explícita. Não há migração nova para esta funcionalidade: a indexação é derivada em memória do snapshot já persistido.

## Como a IA opera

1. O backend abre o snapshot publicado.
2. O modelo chama `search_catalog` com uma consulta textual limitada (até `Catalog:MaxSearchCalls`, padrão 3).
3. O servidor normaliza e pontua termos contra o índice determinístico do snapshot, aplica limites de candidatos/caracteres/tokens e devolve somente problemas habilitados de categorias/departamentos habilitados.
4. O modelo pode refinar a consulta. Ao final, chama `catalog_message` com a versão e os IDs recuperados.
5. O backend valida tool, argumentos, versão, par problema/categoria, evidência de prioridade, confiança e truncamento. Só então permite autoencaminhamento.
6. Evidência insuficiente, ambígua, truncada, sem publicação ou com múltiplas intenções fica em revisão. A decisão humana continua disponível e preserva a análise original.

## Limitações

- Busca lexical local, sem embeddings, vetores ou serviço pago. Não entende paráfrases fora dos termos/sinônimos/exemplos cadastrados.
- O score lexical é sinal de recuperação, não confiança calibrada nem prova de causa.
- IDs e departamentos nunca vêm da IA; o departamento é resolvido pelo catálogo.
- Consultas e conteúdo não vão para telemetria; apenas evidência estruturada limitada é persistida no resultado.
- A qualidade depende da curadoria do catálogo. Publicar problemas genéricos demais aumenta ambiguidade e revisão humana.
