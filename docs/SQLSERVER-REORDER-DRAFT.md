# SQL Server 2022 — revisão interna de reconstrução

Pré-visualização não executável através da comparação Web. A troca explícita da ordem ordinal de duas colunas
int NOT NULL numa heap dbo não é expressável por ALTER COLUMN. Sem pedido específico
de reordenação, a diferença de ordem não justifica uma reconstrução. A recusa de outra
operação nunca seleciona este plano. Uma seleção explícita da tabela produz uma revisão de leitura com comentários apenas; não há exportação de comandos de reconstrução ou Apply.

O modelo exige dois catálogos, observações físicas distintas e até 10 000 pares completos
do destino. Só aceita a inversão exata por nome, sem conversão nem mudança de definição.
O inventário combina verificações de heap, dependências, contexto de índices, ACL e
propriedade herdada de dbo. A reserva observada é opcional. Os oito bytes por par
excluem cabeçalhos, páginas, espaço temporário e log. A confirmação modelada não
autoriza execução. O preview lê no máximo 10 001 pares (a linha excedente invalida a revisão) do destino, por nomes e na ordem original, na transação de leitura que observa os catálogos. O identificador do plano vincula as observações e o resumo dos valores, sem exportar valores individuais. Ainda exige validação nativa no percurso Web. A revisão não certifica autorização de escrita nem backup.

## Objetivos de qualificação futura em bases descartáveis

- Confirmar a origem intacta e a nova ordem no destino com os valores originais
  associados ao mesmo nome, incluindo duplicados, extremos e tabela vazia.
- Medir espaço e log, confirmar backup recuperável e manutenção exclusiva, rever
  consumidores externos posicionais e a mudança de object_id.
- Exigir preservação de owner, permissões, dependências, valores e objetos não
  selecionados, com revalidação independente e rollback integral na transação
  comum. Confirmar a nova identidade física e a recomparação após commit.
- Manter indisponível enquanto faltarem prova de visibilidade e autorizações reais
  do motor, aquisição íntegra das linhas e garantias transacionais.

## Porque permanece indisponível a aplicação

A revisão selecionada não é uma operação executável. O percurso comum de Apply
exige autorização independente do leitor, identidade do principal de escrita,
revalidação nativa da definição e identidade física, bloqueio exclusivo, e
pós-condições da seleção e do catálogo não selecionado. A reordenação substitui
a identidade física da tabela; não é equivalente às alterações de coluna que
a preservam. O recorte nativo demonstrado numa base descartável não qualifica
automaticamente o percurso comum.

Antes de admitir a operação será necessário comprovar no mesmo percurso de
escrita: a autoridade efetiva já existente para a tabela e a criação no schema,
a independência completa incluindo permissões e referências do objeto antigo,
a vinculação explícita à mudança de identidade, a existência de backup
recuperável, a observação integral das linhas de destino sob os bloqueios da
transação aprovada, o espaço e log necessário, a correspondência multiconjunto
de pares por nome após a alteração, a observação de que o objeto novo é o
esperado e o catálogo restante permanece intacto, e a confirmação de rollback
ou commit. A pré-visualização não fornece por si só nenhuma destas garantias de
escrita.

## Observação da cópia de recuperação

A seleção de uma reordenação simples permite indicar uma ligação de leitura para uma cópia
independente que o operador restaurou previamente. São usadas as regras normais de ligação
e a identidade física da base deve ser distinta da origem e do destino. O Bluegate compara
a definição da tabela original do destino, incluindo esquema, colunas e ordem, e o
multiconjunto completo observado por nome (até 10 000 pares) usando transações de leitura.
O resumo vincula a observação à revisão sem publicar ou guardar credenciais, endereço ou
valores individuais da cópia. Uma divergência bloqueia a observação; não é ignorada.
A correspondência da tabela não certifica a origem do backup, a recuperação integral da
base ou a cobertura absoluta de permissões. Não habilita Apply. O contrato esperado de
pós-condição também permanece vinculado à revisão apenas não executável.

## Preparação transacional com reversão obrigatória (admissão nativa por operação)

O contrato separado de preparação exige a mesma revisão exata da recuperação,
consentimento específico `PREPARAR E REVERTER`, e um utilizador de escrita distinto
já autorizado. No percurso de execução, a preparação está limitada a uma tabela
auxiliar de nome reservado e comprovadamente ausente, com duas colunas `int NOT
NULL` na ordem revista e cópia por nome. O original não é renomeado, apagado ou
alterado. O multiconjunto e o catálogo observado são verificados antes da reversão.
A preparação nunca dispõe de um caminho para `COMMIT`: tanto no sucesso como na
falha, exige reversão confirmada e uma observação independente da ausência da
auxiliar, da definição, identidade e valores revistos do original e do catálogo.
Se a reversão ou confirmação independente falhar, o resultado fica indeterminado.

A revisão Web apresenta uma confirmação separada para tentar a preparação, nunca
para aplicar a reconstrução. A admissão depende de observação nativa fresca no
escritor: visibilidade de metadados e segurança, ausência de política RLS, direitos
CREATE TABLE/ALTER dbo/SELECT, sem CONTROL, espaço atualmente livre no filegroup
predefinido e no log (VIEW SERVER PERFORMANCE STATE efetivo exigido por `sys.dm_db_log_space_usage`; nenhuma suposição de
autogrowth). Qualquer recusa ou informação ausente impede a primeira escrita.
A reserva conservadora não garante que a operação não falhe; a reversão obrigatória
continua a aplicar-se. Um candidato experimental com este percurso foi validado
num ensaio real descartável SQL Server 2022: cópia de recuperação independente
restaurada e comparada, conta de escrita ordinária elegível, preparação revista,
resultado `rolled_back:trial_preparation_verified` com zero alterações e ausência
da auxiliar confirmada. As três bases conservaram os catálogos e dados observados.
Esta prova não é uma regressão integral deste candidato combinado e não qualifica
a reconstrução definitiva ou a preservação integral de ACL após substituição.

### Qualificação ordinária do percurso de preparação

A conta escritora existente tem de ser distinta das contas de leitura e não pode
ser sysadmin, db_owner ou ter CONTROL SERVER/DATABASE. São necessárias permissões
nativas efetivas CREATE TABLE na base, ALTER no schema dbo, SELECT na tabela
original e SELECT/INSERT na auxiliar criada; a operação não concede permissões.
Aplicam-se os requisitos de visibilidade de catálogo e triggers já existentes,
VIEW SECURITY DEFINITION e VIEW SERVER PERFORMANCE STATE (para observar o log
com a DMV nativa de SQL Server 2022). O leitor independente também tem de comprovar visibilidade
de metadados/segurança e a definição e linhas da tabela original. Não é aceite ACL
explícita aplicável ou política de segurança de linhas no recorte ordinário. A
observação de permissões é das atribuições visíveis, não prova direitos ocultos.

Na revisão normal, indicar a ligação de leitura da cópia efetivamente restaurada.
`POST /api/preview` devolve a revisão de tabela não executável e, quando ligada à
cópia independente, `review.preparation` com `trialHash`, `confirmation`, `rows`
e os comandos tipados da preparação. `review.eligible` continua falso. O pedido
separado `POST /api/reorder/prepare` contém `revisionId`, `reviewHash`, `planHash`,
`trialHash`, `confirmation`, `reviewed`, `backupConfirmed`, `maintenanceConfirmed`,
`preparationConfirmed`, `writer` e novamente `restoredBackup`. A preparação fica
consumida antes do despacho; não se guarda a ligação da cópia ou do escritor na
revisão. O servidor recalcula a revisão da recuperação e verifica a confirmação
específica. Só `rolled_back` com código `trial_preparation_verified` e zero
alterações, após confirmação independente do catálogo, dados e ausência da
auxiliar, representa sucesso da preparação. Uma recusa, uma falha ou resultado
indeterminado não é sucesso nem permite repetir automaticamente. A aplicação
normal continua indisponível; a substituição definitiva tem revisão separada (abaixo).

O diagnóstico da preparação admite apenas um rótulo fixo da etapa (preflight,
identity, trigger, lock, authority, space, create, copy, catalog, rollback ou
cleanup), um código conhecido de recusa, tipo reduzido de erro ou número nativo
SQL Server. Nunca inclui SQL, credenciais, mensagem da exceção ou stack trace.
O erro principal permanece registado antes da reversão; uma falha de reversão ou
limpeza independente continua a produzir resultado indeterminado.

No SQL Server 2022, a DMV [`sys.dm_db_log_space_usage`](https://learn.microsoft.com/sql/relational-databases/system-dynamic-management-views/sys-dm-db-log-space-usage-transact-sql) exige VIEW SERVER PERFORMANCE STATE. O servidor verifica essa autorização efetiva antes de consultar a DMV; a permissão apenas de base VIEW DATABASE PERFORMANCE STATE não é suficiente neste ambiente. A alternativa de VLF com privilégio apenas de base não foi qualificada no motor alvo. A ausência de autorização recusa antes da escrita; não se altera qualquer direito nem se assume capacidade. A reserva atual de ficheiros de dados e log permanece obrigatória.


## Substituição definitiva — candidato restrito em revisão

A revisão de preparação não autoriza a troca definitiva. A revisão separada
`review.reconstruction` exige que a ligação de leitura do destino seja a do
proprietário efetivo da base, sem impersonação, exclusivamente para observação;
a escrita continua a utilizar credencial ordinária distinta e sem CONTROL.
A seleção continua a excluir ACL explícita na tabela/coluna/schema selecionados,
dependências, módulos locais, triggers e RLS. Não se garante a cobertura
universal de permissões efetivas ou de reconstruções arbitrárias. Exige-se a
janela de manutenção exclusiva e a capacidade comprovada de rollback/restauro.

O escritor comprova visibilidade efetiva de metadados e segurança de base,
ALTER ANY ROLE, ALTER ANY USER, VIEW DEFINITION no schema e objeto selecionados,
e as permissões nativas de escrita já existentes. A observação do proprietário
independente é adquirida depois do lock original e antes do DDL; se bloquear,
não for visível ou divergir do escritor, a operação não prossegue. O escritor
repete as verificações de identidade, dados, dependências, ACL observadas e
catálogo em transação. A cópia auxiliar é criada e comparada pelo mesmo
percurso tipado da preparação; apenas depois é feita a substituição tipada na
mesma transação. A identidade física da tabela muda explicitamente, enquanto a
definição e o multiconjunto dos dados revistos são preservados. As observações
independentes pós-commit do proprietário e escritor são obrigatórias; qualquer
resultado indeterminado exige inspeção e nunca repetição automática.

`POST /api/reorder/replace` recebe a revisão exata e `finalHash`, confirmação
`RECONSTRUIR <base>`, `reviewed`, `backupConfirmed`, `maintenanceConfirmed`,
`replaceConfirmed`, `writer`, e a mesma ligação `restoredBackup` reintroduzida.
O Apply genérico permanece indisponível. Nenhuma credencial é conferida ou
persistida pela revisão. Num candidato local distinto deste integrado, a aplicação real no recorte foi validada através do Bluegate em três bases descartáveis: commit confirmado, uma alteração, recomparação igual, nova identidade física e ordem, dados e metadados protegidos observados intactos, origem e backup intactos, auxiliar ausente. Este resultado não substitui a validação integral da árvore combinada nem prova suporte fora do recorte.
