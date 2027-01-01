# F1 — CHECK aritmético SQL Server (candidato em revisão)

Base pública `6a63fd08f0e8380a94c5a8508044836019bdcfb7`; produto testado `584ffe7f67881acd7ddd737be6176a30697a75e4`.

SQL Server 2022, exatamente um CHECK explicitamente nomeado, enabled e trusted, na única coluna nativa `int NULL` de heap ordinária independente e schema equivalente. A gramática tipada aceita `n + k`, `n - k`, `n * k`, ou `n % k` (k estritamente positivo para módulo), em comparação com literal inteiro por `=`, `<>`, `!=`, `<`, `<=`, `>`, `>=`. Ambos os literais entre −1 000 000 e 1 000 000, com parênteses e sinal simples. Não admite divisão, operações aninhadas, funções, casts, subqueries, outros tipos ou tabelas dependentes, ACL explícita ou seleção mista. A gate é independente, sem configuração pelo utilizador. Mantêm-se o catálogo e SQL revistos, escritor autorizado, backup/manutenção, locks/transação, DDL guards e pós-condições do caminho ordinário. `WITH CHECK` valida linhas existentes; nenhum dado alterado por este DDL. O SQL Server preserva a sua semântica de NULL e pode rejeitar comparações falsas e overflow aritmético presentes ou futuros; a revisão avisa destes efeitos.

## Evidência focada

- Seis casos representativos: `n+3<=11`, `n+(-3)>=-5`, `n-4>=-6`, `n*2<=16`, `n*(-2)>=-16`, `n%2=0`. **90/90** provas nativas de rollback/commit, constraint trusted, dados e catálogo/ACL/origem preservados, backup restaurado, inserções futuras compatíveis revertidas e limpeza. Recibo SHA256 `326d03aba89beb6e67a3e27dc31011b1b85f2fbc3ddbaad27a9f4377f787a9d2`.
- Build locked Release sem avisos/erros, **1 167** testes unitários (21 Core, 90 Data, 404 PostgreSQL, 652 SQL Server), incluindo gramática fora do âmbito e obrigatoriedade de `int NULL`.
- **180/180** pela aplicação normal Web, revisão e hash exatos, aviso, commit, recomparação igual, preservação independente dos dados/identidade/ACL/origem/backup e testemunho de dados futuros compatíveis revertido. Recibo SHA256 `921b5abf06f73d79b499849266e34259933c5be125100d9be8b83b76f7273832`.
- Controlo do CHECK de intervalo existente 29/29 no mesmo produto. A gramática anterior e o percurso dedicado bigint modulo não são substituídos.

Fixtures `tests/security/sql_arithmetic_check_ordinary_native.py` e `tests/security/sql_arithmetic_check_ordinary_web.py` usam apenas novos contentores próprios descartáveis e casos finitos via `BLUEGATE_ARITHMETIC_CHECK_CASE`. Seguir [guia de testes](TESTING.md). Não executar em bases reais. A prova de exemplos representativos não cobre todos os literais/predicados nem constitui aceitação integral, merge ou lançamento.
