# F1 — candidato em revisão de remoção de DEFAULT em int NULL

Base pública 226cc051b9a1bfbf1c9b2ca892a06b2af90be676. Prova nativa
independente 18/18, fonte 7581e6960a87e231755090d3bca37b9f097b9966,
int NULL DEFAULT ((7)): conjunto completo de valores/NULLs, extremos,
duplicados, rollback/commit, ausência nativa, identidade, ACL observadas,
estatísticas, sentinelas e backup restaurado, INSERT futuro omitido 7→NULL
com testemunhas revertidas. Não infere prova de qualquer tipo ou dependência.

O candidato tipado admite a variante independente de uma heap ordinária de
uma coluna int NULL, DEFAULT nomeado explícito e literal inteiro positivo
canónico ((1))–((2147483647)). Mantém sem alteração o SQL e regra de revisão
bigint NULL anterior, e separa a nova prova pelo tipo nativo do catálogo e
digest da revisão. O writer original exige tipo CLR int e usa GetInt32,
bigint usa GetInt64; o multiset canónico de no máximo 100000 valores preserva
NULL e multiplicidade, sem divulgar valores. A prova decorre na transação
serializável, com os locks, permissões efetivas, identidade, dependências,
metadados, ausência de estatísticas, triggers, confirmação de backup,
manutenção e aprovação destrutiva já existentes, e catálogo pós-condição.
Sem nova concessão de permissões nem executor alternativo. O plano confirma
a expressão exata do DEFAULT e o efeito futuro: registos existentes intactos,
inserções que omitem n passam a NULL. Artefacto standalone continua não
executável; o fluxo tipado normal é necessário.

Ainda fora do recorte: zero/negativos, NOT NULL, DEFAULT de sistema,
expressões/casts, outras colunas/tipos e dependências. Não afirmar
qualificação geral nem regressão integral.

Build Release sem erros/avisos e 520 testes SQL Server aprovados. Prova real pela aplicação normal: 30/30 verificações int e 30/30 controlo bigint anterior, commit/recomparação igual, preservação dos dados, identidade, ACL, estatísticas e backup restaurado; efeito de inserções futuras 7→NULL confirmado. Fixtures locais positivas não incluídas neste rascunho, executadas em laboratórios novos e descartáveis com build exato. Não constitui aceitação integral.
