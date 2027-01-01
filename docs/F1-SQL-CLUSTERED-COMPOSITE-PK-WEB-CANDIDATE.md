# F1 — PK clustered composta SQL Server (candidato em revisão)

Base pública `4e9c54b997e759ff0879a6a2c293bd8d6e4f4a9f`; produto testado `c8fe86e1d4cbb6e2e4cfa4e88f5cac8d5500b730`.

Uma PK explicitamente nomeada em SQL Server 2022 sobre duas colunas `int NOT NULL` nativas, exatamente as duas colunas da heap ordinária independente, na sua ordem ordinal ASC, DESC. Filegroup normal, tuplos únicos mas permitidos valores repetidos numa coluna isolada. Qualificação independente, não a generalização de qualquer chave composta. Revisão vincula ambas as colunas, direções, identidade, layout, estatísticas e SQL tipado exato. Mantém guardas do escritor distinto autorizado, complete metadata, dependências, locks, transação, backup e manutenção confirmados, condições posteriores de catálogo e dados. A prova de dados usa tuplos completos de largura fixa, não multiconjuntos independentes de colunas. Sem concessão de permissões pelo produto. A conversão física exige tempo, log, espaço e manutenção; não é metadata-only. Outras direções compostas, UNIQUE composta clustered, tipos diferentes e tabelas dependentes continuam fora do recorte.

## Evidência focada

- Nativa 17/17: rollback e commit sob lock, tuplos exatos (incluindo valores extremos e repetições em cada coluna), estatísticas/layout, identidade da tabela, origem, ACL, sentinela, backup restaurado e limpeza. SHA256 do log `b51665eb3250ab458b7a796a0c751ece75557349f6b6bee2fd5c3c4913d3257a`.
- Build locked Release sem avisos/erros; 1 059 unidades (21 Core, 90 Data, 404 PostgreSQL, 544 SQL Server).
- Web normal 29/29: seleção, aviso da reorganização física, SQL e hash revistos, confirmação, commit, recomparação igual, preservação do tuplo, identidade, catálogo/ACL, origem/backup e limpeza. SHA256 `68cd7d715ddd8e82104ed5372c09817b07764eef4313fa84906031dcd3af0321`.
- Controlos no mesmo produto: PK ASC 28/28, PK DESC 29/29, UNIQUE ASC 28/28, UNIQUE DESC 29/29; 114 verificações.

Fixtures em `tests/security/sql_clustered_composite_pk_ordinary_native.py` e `tests/security/sql_clustered_composite_pk_ordinary_web.py` usam exclusivamente laboratórios descartáveis novos próprios. Pré-requisitos: [guia de testes](TESTING.md). Não executar em bases reais. Não constitui aceitação integral, merge ou lançamento.
