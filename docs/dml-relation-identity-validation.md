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
da tupla de pg_class (xmin e ctid), rejeitando xmin inválido ou frozen. Não
usa relfilenode: uma reescrita legítima de armazenamento não é por si só
prova de substituição. Alterações à tupla de catálogo, incluindo manutenção,
podem invalidar a revisão mesmo que a tabela lógica seja a mesma. Voltar a
comparar é necessário; xmin frozen ou metadata invisível impedem o plano.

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

O seletor executa ambos os motores em contentores novos e etiquetados pelo
próprio harness. Estão previstos **10 cenários por motor**, identificados por
`CASE START`: `identity_unavailable`, `positive`, `before_source`,
`before_target`, `after_source`, `after_target`, `source_drift`, `rewrite`,
`visibility` e `locked`. PostgreSQL tem um **11.º cenário**, `race`. Estas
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

No SQL Server, `locked` observa o bloqueio com `sys.dm_tran_locks` e
`sys.dm_exec_sessions`, mas não prova substituição durante a espera. A
conversão do lock da tabela para `Sch-M` para DROP/CREATE pode competir com o
writer e com locks de estabilidade de esquema; não foi estabelecida uma
ordem verificável que garanta que o replacement termina enquanto o writer
espera. Essa corrida fica pendente, sem introduzir um hook na aplicação.

`source_drift` altera a origem antes de iniciar a aplicação e deve ser
rejeitado na revalidação. O contrato é aplicar o **snapshot revisto**: a
origem pode mudar depois da última leitura sem existir transação distribuída
ou promessa de frescura até ao commit. A alteração exatamente posterior à
última leitura não está testada: observar a libertação do lock de leitura não
impede que o writer avance ou faça commit antes da sessão concorrente alterar
a origem. Falta uma barreira externa comprovável que não altere o produto.
Continuam também pendentes uma rejeição Web especificamente por identidade
indisponível e cenários de colisão/freeze. Não foram executados testes reais
nesta alteração; os resultados acima são expectativas para a bancada isolada.
