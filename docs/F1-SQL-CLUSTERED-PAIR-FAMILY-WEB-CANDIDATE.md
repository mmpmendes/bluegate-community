# F1 — família PK/UNIQUE clustered de duas colunas (candidato em revisão)

Base pública `f189527f588a2cfc4c854dfdf50b78c30b385f7b`; produto testado `28854d03284f96f203e12e3059c84fcfd469d097`.

SQL Server 2022, constraint PK ou UNIQUE explicitamente nomeada, exatamente duas colunas nativas `int NOT NULL` de heap ordinária independente, ambas as ordens de chave possíveis e ASC/ASC, ASC/DESC, DESC/ASC, DESC/DESC. São 16 combinações distintas, com tuplos únicos mas valores repetidos numa coluna isolada. Metadados completos, filegroup normal, nenhuma outra chave/índice/dependência. O contrato não admite outras quantidades, tipos, opções especiais ou tabelas dependentes. Mantém a confirmação do backup e manutenção, escritor distinto e autorizado, identidade física, guardas de DDL, locks/transação, catálogo, preservação do tuplo completo e pós-condições. Não concede permissões pelo produto. A conversão física exige tempo, espaço e log; não é metadata-only.

### Descoberta de metadata e revisão

Na ordem de chave inversa, os ensaios reais SQL2022 mostraram que as linhas `sys.stats_columns` deste recorte mantêm a ordem física da tabela; `sys.index_columns.key_ordinal` preserva a ordem da chave. O array de catálogo bruto chega por `index_column_id`; o percurso tipado valida inteiros e ordena por `key_ordinal` explicitamente, sem mudar a definição bruta. V4 do hash de revisão composta vincula ambas as ordens e ambas as direções. Os hashes anteriores das chaves simples mantêm-se. Nas primeiras tentativas inversas, uma expectativa errada de estatísticas fez falhar a referência nativa, e o array bruto fez o produto recusar a revisão antes de qualquer escrita. Corrigimos as duas interpretações e repetimos as provas: não se removeu a validação de metadata.

### Resultados focados

- 16/16 casos nativos, **272/272** provas (rollback, commit, forma física, valores extremos, tuplos, identidade, ACL, origem, sentinela, backup restaurado e limpeza). Recibo SHA256 `f9a2eae5f2cbb0c4799a9d2038a55ff449fc33cfc28aa20c645a04c40e3a6423`.
- Build locked Release sem avisos/erros, **1 137** unidades (21 Core, 90 Data, 404 PostgreSQL, 622 SQL Server).
- 16/16 casos **464/464** pelo fluxo Web normal; seleção, aviso da reorganização, SQL e hash revistos, aprovação, commit, nova comparação igual, tuplos/identidade/ACL/origem/backup/objetos não selecionados preservados. Recibo SHA256 `1bd649d7bfd596ff1cbaa69236bb876a4fccc7544c767957302a76680e588fa4`.
- 114/114 controlos das quatro variantes simples na mesma árvore (PK ASC 28/DESC 29, UNIQUE ASC 28/DESC 29).

### Comando único da matriz

Depois dos pré-requisitos, aceitação de termos e build Release do [guia de testes](TESTING.md), executar `python3 -u tests/security/sql_clustered_pair_matrix.py native --workers 2` ou `python3 -u tests/security/sql_clustered_pair_matrix.py web --workers 2`. `DB_SECURITY_TMP` deve apontar para uma pasta dedicada a artefactos de teste. Cada caso usa dois contentores novos próprios rotulados, com limites de memória/espaço e limpeza. O executor gera recibo de contagens e SHA256 por caso. `--case` permite repetir apenas uma combinação. Não executar em bases reais. A prova de toda esta família continua focada e não constitui aceitação integral de F1, merge ou lançamento.
