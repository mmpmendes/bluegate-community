# F1 — candidato local PK clustered DESC SQL Server

Base pública 9a53b58903d4c03680f3901e575f7dedc75b2951,
src a65091cdbd7cc93e0c6b9b22afdf7d38d9b7bee5. Prova nativa independente
17/17 em laboratório descartável.
Demonstra PK clustered nomeada DESC, rollback e commit, valores antigos
int íntegros, identidade da tabela, alteração do layout físico, índices,
estatística exata da PK, ACL observadas, origem, sentinelas e backup
restaurado. A fixture foi corrigida apenas na concatenação de collation.

O recorte local admite exclusivamente a direção DESC de uma PK named
clustered em heap independente ordinária, uma coluna int nativa NOT NULL,
dados únicos, SQL Server 2022. Mantém as políticas PK ASC e UNIQUE ASC,
não admite UNIQUE DESC. A direção de catálogo e de sys.index_columns
vincula-se a uma revisão nova separada; o digest histórico ASC mantém
a serialização anterior. A revisão local e o SQL tipado regenerado,
metadata/identidade/dependências, permissão efetiva ordinária,
estatísticas, writer distinto, locks/transação, autorização de backup e
janela de manutenção e guardas DDL mantêm-se obrigatórios. A observação
do multiset de valores na mesma transação conserva a prova anterior
pré/pós e o catálogo não selecionado. Não altera grants ou ownership.

Aviso explícito da revisão: heap para clustered é reorganização física,
não metadata-only. Requer tempo, log, disco e manutenção exclusiva.
Não afirmar ausência de reescrita, nem suporte a chaves compostas,
UNIQUE DESC, tipos distintos ou tabelas com dependências/opções especiais.

Build Release sem avisos/erros, 530 testes SQL offline e aplicação normal 29/29 em duas novas bases descartáveis. SQL exato e plano revisto, aviso de reorganização física, commit, recomparação igual, valores originais, identidade, ACL, sentinela, origem e backup restaurado inalterados. A conversão física é parte da operação, não se afirma ausência de reescrita. Controlos positivos no mesmo produto: PK ASC 28/28, UNIQUE ASC 28/28, CHECK intervalo 29/29. UNIQUE DESC continua não suportado. As fixtures locais não integram a PR. Não constitui aceitação integral de F1.
