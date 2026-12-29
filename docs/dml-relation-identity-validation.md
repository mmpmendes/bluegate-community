# Identidade de tabela em planos DML: validação pendente

O manifesto inclui observações separadas de origem e destino; fazem parte do
seu hash e, consequentemente, do hash do plano. Não são comparadas entre
bases como definições lógicas. A pré-visualização e a execução recusam uma
observação ausente ou diferente. Após os locks, a execução consulta a própria
transação writer e também uma sessão nova para evitar depender apenas de um
snapshot PostgreSQL anterior à espera pelo lock. A origem é novamente
observada antes da mutação. Esta última leitura não protege a origem até ao
commit; continuam a existir snapshots independentes.

SQL Server usa object_id e create_date. PostgreSQL usa OID e a versão física
da tupla de pg_class (xmin e ctid), rejeitando valores visíveis de xmin 0, 1
ou 2. **Isto não deteta todas as tuplas frozen:** no PostgreSQL 17 o freeze
normalmente altera uma flag e preserva o xmin visível. Não
usa relfilenode: uma reescrita legítima de armazenamento não é por si só
prova de substituição. Alterações à tupla de catálogo, incluindo manutenção,
podem invalidar a revisão mesmo que a tabela lógica seja a mesma. Voltar a
comparar é necessário; xmin visível 0, 1 ou 2 ou metadata invisível impedem
o plano. A flag de freeze não é inspecionada pela proteção atual.

Estas observações **não são identificadores globais nem prova absoluta de
continuidade**. SQL Server pode reutilizar object_id e create_date tem
resolução limitada; PostgreSQL pode reutilizar OID, XID e posição da tupla,
incluindo casos extremos ou recriação na mesma transação. Não há marcador
durável criado na base. Este controlo reduz o risco de substituição comum,
mas não certifica ausência de colisões. Para garantias mais fortes exige-se
coordenação operacional ou um mecanismo de identidade durável autorizado.
Ainda não se declara este recorte validado em motores reais.

## Plano de integração real — apenas em bancada descartável e isolada

Executar separadamente para SQL Server 2022 e PostgreSQL 17, com leitores e
writer distintos e as permissões normais. Não usar dados ou bases reais.

1. Criar tabelas compatíveis com PK e linhas diferentes; comparar, selecionar
   uma célula e aplicar. Confirmar só a célula escolhida e o commit.
2. Após comparação, mas antes da revisão, substituir a tabela de destino por
   uma com o mesmo nome, esquema e dados. Exigir rejeição antes de DML; repetir
   para a origem e com substituição após revisão. Confirmar que todas as
   restantes linhas e objetos permanecem inalterados.
3. Instrumentar o teste com barreiras: iniciar apply depois de estabelecido o
   snapshot da writer, bloquear a aquisição do lock, substituir a tabela na
   transação concorrente e só então deixar o writer prosseguir. Confirmar
   rejeição por identidade ou erro seguro do motor, sem mutação nem commit.
   Verificar especialmente a segunda observação PostgreSQL com snapshot novo.
4. Repetir com reescrita legítima e com alteração de metadados; documentar
   aceitação ou invalidação conservadora. Exercitar OID/object_id igual com
   evidência de encarnação diferente, xmin frozen e visibilidade insuficiente.
5. Testar timeout, cancelamento e falha da observação após lock: confirmar
   rollback, libertação dos locks e inexistência de efeitos parciais. Verificar
   também que o plano aprovado não pode ser reutilizado depois da falha.

Os testes unitários usam observações sintéticas e não demonstram semântica de
locks, snapshots, permissões nem garantias de unicidade dos motores.

## Fixture de integração preparada — ainda não executada

Após a preparação e build Release do laboratório descritos em [TESTING.md](TESTING.md):

```sh
BLUEGATE_DML_RELATION_IDENTITY_ONLY=1 python3 -u tests/security/run.py
```

Para executar um só motor, incluindo quando o cenário de concorrência do outro
termina inconclusivo, acrescentar `BLUEGATE_DML_IDENTITY_ENGINE=SqlServer` ou
`BLUEGATE_DML_IDENTITY_ENGINE=PostgreSql` ao mesmo comando. O seletor continua
a criar e limpar exclusivamente recursos próprios etiquetados.

A classificação da evidência SQL tem cinco testes offline, sem motor ou
Docker: `PYTHONDONTWRITEBYTECODE=1 python3 tests/security/test_dml_relation_evidence.py`.
Estes testes validam a decisão perante entradas sintéticas e não demonstram
que os locks ou a substituição tenham ocorrido numa base real.

O seletor executa ambos os motores em contentores novos e etiquetados pelo
próprio harness. Estão previstos **11 cenários por motor**, identificados por
`CASE START`: `identity_unavailable`, `positive`, `before_source`,
`before_target`, `after_source`, `after_target`, `source_drift`, `rewrite`,
`visibility` e `locked`. O 11.º é `race` em PostgreSQL ou `sql_race` em SQL Server. Estas
contagens são de cenários, não do número de asserções `PASS`.

Os casos pós-revisão verificam os dados de ambos os lados, um objeto não
selecionado e a rejeição da reutilização da revisão. Antes da revisão não existe
uma revisão consumida para reutilizar: verifica-se que nenhuma foi emitida.
`identity_unavailable` consulta uma tabela existente e um nome inexistente
com a mesma conta leitora e exige o código exato `relation_identity_unavailable`
do guard. É uma prova direta do provider e do guard, não de uma aplicação
Web interrompida com identidade indisponível. `visibility` é um teste separado
de falta de metadata e pode falhar antes da consulta de identidade.

Em `race`, o detentor de SHARE mantém a transação aberta, observa-se o writer
real à espera do ACCESS EXCLUSIVE por `pg_locks`/`pg_stat_activity` e tenta-se
o DROP/CREATE na transação detentora. O resultado regista separadamente a
substituição, SQLSTATE do concorrente (incluindo `40P01` deadlock e `55P03`
timeout), rejeição por identidade e resultado do writer. Só se considera a
corrida demonstrada se a substituição concluir **enquanto o writer ainda está
à espera**, seguida de rejeição segura. Um timeout, deadlock ou substituição
tardia deixa a corrida por provar e falha o cenário após verificar os dados e
a revisão consumida. A API pode reduzir o erro do writer a `database_error`;
nesse caso não se infere o seu SQLSTATE. A fixture ainda não foi executada:
as regras de upgrade/fila de locks do motor podem tornar a interleaving
impossível com esta sequência, e uma falha não é prova de vulnerabilidade.

No SQL Server, `sql_race` identifica o SPID do detentor de X e o SPID do writer
à espera de X, regista separadamente o `Sch-S` concedido ao writer e observa
pedidos `Sch-M` do detentor com estado `WAIT` ou `CONVERT`. Tenta o DROP/CREATE
na transação detentora com timeout limitado e regista separadamente timeout
1222 e deadlock 1205. A regressão causal exige observar o mesmo writer à espera de X no
objeto original, confirmar exatamente um pedido de espera imediatamente antes
do COMMIT da transação detentora, confirmar o COMMIT da substituição e um novo
object_id, e obter rejeição explícita `relation_changed`. Exige ainda as
verificações independentes de dados inalterados, libertação de locks e revisão
consumida. Não aceita timeout, deadlock, dados escritos ou rejeição genérica.

A observação estrita do mesmo writer ainda à espera no objeto antigo **após**
o commit é uma medição temporal adicional, não a regressão causal: o COMMIT
liberta o lock e o writer pode concluir a rejeição antes da nova consulta.
No laboratório de 29/12/2026 observaram-se precisamente espera pré-commit = 1,
substituição confirmada com nova identidade, rejeição `relation_changed`,
dados intactos e ausência da espera pós-commit. A prova posterior ficou
inconclusiva e não é apresentada como aprovada. Para exigir essa medição
adicional, executar o seletor de SQL Server com
`BLUEGATE_DML_SQL_POSTCOMMIT_WAIT_PROOF=1`; esse cenário mantém a asserção
estrita original e deve falhar se a observação não for obtida.

A sequência pode não produzir a interleaving desejada: o writer mantém
`Sch-S` durante a consulta, compatível com X, mas o DROP exige `Sch-M`, que
conflita com `Sch-S`. Se o writer espera pelo X do detentor e este espera pelo
`Sch-S` do writer, há um ciclo; o motor pode escolher uma vítima de deadlock
ou um timeout pode terminar uma espera. A presença e o estado de cada lock
têm de ser observados, não presumidos. Consultar a [documentação de locks de
esquema](https://learn.microsoft.com/en-us/sql/relational-databases/sql-server-transaction-locking-and-row-versioning-guide?view=sql-server-ver16#schema-locks)
e os estados `WAIT`/`CONVERT` em [sys.dm_tran_locks](https://learn.microsoft.com/en-us/sql/relational-databases/system-dynamic-management-views/sys-dm-tran-locks-transact-sql?view=sql-server-ver16).
Sem execução real, não há prova de que a tentativa consiga a interleaving.

`source_drift` altera a origem antes de iniciar a aplicação e deve ser
rejeitado na revalidação. O contrato é aplicar o **snapshot revisto**: a
origem pode mudar depois da última leitura sem existir transação distribuída
ou promessa de frescura até ao commit. A alteração exatamente posterior à
última leitura não está testada: observar a libertação do lock de leitura não
impede que o writer avance ou faça commit antes da sessão concorrente alterar
a origem. Falta uma barreira externa comprovável que não altere o produto.
Continua pendente uma rejeição Web especificamente por identidade indisponível.
No fluxo de preview, `Inspect` precede `ObserveRelation`: se a tabela já não
existe ou não está visível, a inspeção pode falhar antes do guard. A remoção de
privilégios de catálogo pode produzir erro de permissão ou `catalog_visibility`,
que não são o código procurado. No PostgreSQL 17, [VACUUM FREEZE preserva o
xmin visível](https://www.postgresql.org/docs/17/routine-vacuuming.html), pelo
que não garante fabricar xmin 2. Não foi identificada uma sequência nativa,
determinística e segura que force a condição exata entre as duas consultas sem
hooks ou manipular catálogos; o probe direto existente não substitui esse teste
Web. A distinção entre valores especiais e a flag de freeze é também uma
limitação material da proteção que exige investigação própria, não uma
correção incluída neste commit. Cenários de colisão/freeze permanecem pendentes.
Não foram executados testes reais nesta alteração; os resultados acima são
expectativas para a bancada isolada.
