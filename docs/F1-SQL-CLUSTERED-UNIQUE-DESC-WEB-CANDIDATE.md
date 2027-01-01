# F1 — UNIQUE clustered DESC SQL Server (candidato em revisão)

Base pública `32f7060c25cec1931c2e25868d21ca2760163547`; árvore de produto testada `627afe0f61412fa59abf4df09ed5f465e9a6e194`.

Uma constraint UNIQUE explicitamente nomeada, clustered DESC, numa única coluna `int NOT NULL` nativa de heap ordinária independente SQL Server 2022. Filegroup normal, valores únicos, metadados/identidade/dependências/estatísticas completos. Cada direção e tipo de constraint tem qualificação própria. Mantêm-se o digest de revisão anterior para ASC, validação de direção nativa, SQL tipado exato, escritor distinto autorizado, locks e transação, backup e manutenção confirmados, guardas DDL e condições posteriores de catálogo e dados. Sem concessão de permissões pelo produto. A conversão reorganiza armazenamento: não é metadata-only; requer espaço, log, tempo e janela de manutenção. Não abrange chaves compostas, tipos diferentes, tabelas dependentes ou opções especiais.

## Evidência

- Referência nativa: 17/17 (rollback e commit, layout nativo, valores extremos, identidade, ACL, origem, sentinela, backup restaurado e limpeza). SHA256 do log `319e1c40250e5c5e05f20419710ee6f96ff3951939c9581013e6d085510ed62a`.
- Build Release locked: 0 avisos/erros. 1 050 testes unitários (21 Core, 90 Data, 404 PostgreSQL, 535 SQL Server).
- Aplicação normal Web: 29/29 (seleção, revisão, SQL/direção, aviso sobre conversão física, hash, confirmação, commit, recomparação igual, preservação de dados/identidade/ACL, origem/backup restaurado/objetos não selecionados). SHA256 `2c86cf8262cc3ec80025300d6ba42679b6ad61827f3ca0a5cc0383dcfb8fe84c`.
- Controlos positivos no mesmo produto: PK DESC 29/29 e UNIQUE ASC 28/28, sem alterar guardas anteriores.

Fixtures explicitamente selecionadas em `tests/security/sql_clustered_unique_desc_ordinary_native.py` e `tests/security/sql_clustered_unique_desc_ordinary_web.py` usam apenas novos laboratórios sintéticos próprios. Seguir os pré-requisitos do [guia de testes](TESTING.md). Não executar em bases reais. Prova focada, não aceitação integral, merge ou lançamento.
