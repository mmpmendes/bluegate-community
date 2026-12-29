# Testes

As suites executáveis `DbCompare.Core.Tests`, `DbCompare.Data.Tests`, `DbCompare.SqlServer.Tests` e `DbCompare.PostgreSql.Tests` usam dados sintéticos e não necessitam de BD. Ver os comandos de build/execução no README.

## Laboratório defensivo opcional (Linux x64)

O laboratório cria instâncias descartáveis e aleatórias de PostgreSQL 17 e SQL Server 2022 Developer, em redes próprias, sem publicar portas de BD. Usa relays locais, verifica os rótulos dos contentores e elimina somente os recursos próprios. Nunca ligar o harness a bases reais.

Requisitos: Docker local, Python 3.11+, SDK .NET 10, Node.js 18+, npm, socat e Chromium/Chrome para Playwright. O perfil de laboratório não corresponde à execução normal. O laboratório exige uma escolha explícita do próprio operador de executar estas imagens e respeitar respetivos termos, em particular a licença Microsoft SQL Server Developer **somente para desenvolvimento/teste não-produção**. Consulte [SQL Server Developer](https://www.microsoft.com/en-us/sql-server/sql-server-downloads) e [imagem PostgreSQL](https://hub.docker.com/_/postgres). O teste usa os digests indicados em `tests/security/run.py`, que devem estar disponíveis localmente; a pull das imagens é responsabilidade do operador após verificar os termos.

```sh
dotnet restore DbCompare.slnx --locked-mode
dotnet build DbCompare.slnx -c Release --no-restore
npm ci --prefix tests/browser-harness --ignore-scripts --no-audit --no-fund
# Instalar o Chromium do Playwright, ou configurar BLUEGATE_CHROME_EXECUTABLE
npm exec --prefix tests/browser-harness -- playwright install chromium
export BLUEGATE_LAB_TERMS_ACCEPTED=1
export DB_SECURITY_DOTNET="$(command -v dotnet)"
export NODE_PATH="$PWD/tests/browser-harness/node_modules"
python3 -u tests/security/run.py
```

O teste real valida identidade física, interfaces alternativas, visibilidade de clusters, dependências com cascata/RLS, triggers de DDL, prazo de revisão, planos não elegíveis e positivos, controlos Web e oráculos de dados sintéticos. Logs e evidências devem permanecer locais; não publicar segredos ou ligações reais. A integração contínua deste repositório executa apenas build e testes unitários em runner hospedado Linux, sem segredos, DBs, artefactos ou deployment.


### Catálogo SQL Server — schema/sequence e constraints manuais

O mesmo laboratório dispõe de um gate adicional, isolado, sem ligar a bases reais. Executa browser (seleção, dependência, SQL e download exatos, botão Aplicar indisponível para classes não elegíveis, fluxo de aprovação e fim de sessão), API e fixtures SQL Server Developer para schemas dbo-owned, sequências independentes (CREATE e ALTER configuração sem restart), DEFAULT literal, CHECK confiável (inclusive predicado de múltiplas colunas), PK/UNIQUE nomeado, incluindo clustered apenas em heap sem índices, FK NO ACTION, índice UNIQUE ordinário, widening finito e numérico com valores extremos preservados, bloqueios dependentes e regressão de criação simples de heap. O teste executa o SQL descarregado manualmente para classes export-only apenas na sua BD destino descartável e etiquetada, e utiliza o próprio fluxo de aplicação para classes elegíveis. Faz backup com CHECKSUM e restauro em base descartável separada antes de autorizar a aplicação. Verifica igualdade da definição observada, fonte/linhas existentes e diferenças não escolhidas intactas, comportamento DEFAULT e rollback de dois comandos após CHECK inválido. DEFAULT literal, CHECK confiável, keys nonclustered e FK NO ACTION restritas usam aprovação exata, writer distinto, lock e pós-condições de todos os objetos de catálogo. Ensaios reais recusam writer sem metadata, revisão obsoleta e trigger DDL de servidor criado após aprovação; um CHECK inválido reverte o DEFAULT previamente executado na mesma transação. Duplicados em UNIQUE e órfãos em FK falham e revertem, com linhas intactas. A mutação da tabela referenciada após aprovação bloqueia FK obsoleta. UI aplica CHECK e UNIQUE com confirmação e writer distintos. Clustered keys, índices autónomos fora do recorte UNIQUE comprovado, widening, schemas e sequências continuam export-only. O índice UNIQUE standalone int NOT NULL elegível neste gate aplica-se pela aprovação real. A criação de heap simples usa a política automática anterior.

```sh
# Após preparação do laboratório e build Release conforme acima:
BLUEGATE_CATALOG_P1_ONLY=1 python3 -u tests/security/run.py
```

O gate inclui ainda DROP manual restrito de schema vazio, sequência independente e view ordinária apenas no destino. Testa opt-in destrutivo, SQL descarregado correspondente ao SHA-256 revisto, aplicação automática recusada, destino físico diferente ou interface não revista recusada, alteração tardia de configuração/contador e objeto recusada, módulo novo após revisão e trigger DDL tardio recusados, dependências/objetos não elegíveis preservados e nova comparação após DROP manual. Os scripts de teste apenas executam no destino descartável demonstrado; nenhuma garantia de concorrência externa ou consumidores externos é inferida.

Sem a variável, a suite defensiva habitual dos dois motores mantém-se inalterada. O laboratório aceita opcionalmente DB_SECURITY_APP apontado para o DLL da publicação Docker Linux-x64 extraída localmente para testar os mesmos binários do contentor. Não publicar os binários, logs, credenciais ou cópias de imagens. O âmbito e os pré-requisitos de licença dos motores descartáveis acima mantêm-se.


### Catálogo SQL Server — módulos estáticos e trigger manual

Gate opcional nas mesmas instâncias descartáveis do laboratório (SQL Server apenas). Verifica a escolha de um procedimento chamador e fecho explícito da dependência do callee no browser, SQL apresentado/exportado exato, aplicação automática recusada e sessão encerrada. A API e o catálogo real verificam conjuntos de procedimentos novos, callee transitivo idêntico já presente, corpo compatível alterado e colisão de nome tardia. Uma criação nova usa CREATE e deve falhar sem sobrepor outro módulo. Casos dinâmicos, não qualificados, unresolved, EXECUTE AS, sistema, ciclos e owner explícito são negativos. Testa ainda trigger AFTER em heap ordinário com coleção conhecida vazia e bloqueios de replicação/trigger múltiplo. A operação manual do SQL descarregado ocorre apenas na BD descartável etiquetada. A execução de procedimentos e a ativação do trigger numa transação revertida servem como oráculos do resultado real; não são uma execução automática de módulos do produto.

```sh
# Após preparar o laboratório aprovado e compilar Release com restore locked:
BLUEGATE_SQL_MODULES_ONLY=1 python3 -u tests/security/run.py
```

Não combinar modos opcionais. O gate defensivo habitual continua inalterado sem variáveis de modo. Não publicar logs, connection strings, bases ou imagens; o repositório partilha apenas código e fixtures sintéticas.
### PostgreSQL — enum e dependências

Outro gate opt-in do laboratório, exclusivo PostgreSQL 17:

```sh
# Após a preparação normal das ferramentas e aceitação explícita da utilização
# de imagens de laboratório conforme acima:
BLUEGATE_PG_ENUM_ONLY=1 python3 -u tests/security/run.py
```

O browser seleciona schema/enum, verifica download SQL exato e que Aplicar está indisponível. A API testa seleção de uma tabela com fecho de dependências (schema, enum e colunas), SQL manual e comparação posterior de labels/ordem e tabela. Inclui identificadores com aspas e labels com apóstrofo, barra e texto semelhante a SQL (tratados como dados), preservação de tabela/linhas da origem e coluna nullable usando enum pré-existente. O gate inclui também adição ordenada de labels existentes (prefixo, meio e sufixo), literal com aspas semelhante a SQL, recusa de export obsoleto sem alterações parciais, re-comparação Equal e preservação independente de dados já existentes em ambas as bases. Fixtures negativas de ACL explícita, tipo pertencente a extensão, colisão de namespace, tipo diferente no destino, default em coluna, remoção/rename/reorder e entrada de default privileges do tipo. O SQL manual é executado exclusivamente no contentor destino descartável rotulado pelo próprio laboratório. A suite padrão defensiva permanece separada. Nunca usar ligações reais ou publicar logs/artefactos/credenciais.

### Catálogo SQL Server — criação manual de tabelas com constraints e identidade

Gate opt-in, exclusivamente no laboratório sintético isolado:

```sh
BLUEGATE_EXTENDED_TABLE_ONLY=1 python3 -u tests/security/run.py
```

A suite seleciona uma tabela nova como unidade atómica no browser, verifica SQL/download byte a byte e impede Aplicar. A API exporta e o executor de fixtures usa o script exato exclusivamente no contentor destino descartável rotulado pelo próprio laboratório. Verifica configuração IDENTITY sem copiar allocator nem dados, DEFAULT literal (inclusive apóstrofo em Unicode), CHECK trusted simples/entre colunas, PK/UNIQUE e índices de suporte. A comparação posterior verifica a tabela e os seus filhos; os oráculos SQL verificam linhas da origem, destino inicialmente vazio e comportamento de restrições. Casos negativos incluem defaults dinâmicos, CHECK untrusted, identidade NOT FOR REPLICATION, nomes de sistema, FK fora de âmbito, colisão tardia de tabela, configuração destino obsoleta e trigger DDL ativo. As suites padrão e de catálogo existentes continuam separadas.

Prova inicial nativa: SQL Server 2022 descartável, Chrome headless, 76 verificações concluídas (incluindo recompare da tabela e filhos, contador/dados de origem intactos, rollback de INSERT de teste, rejeição de colisão e trigger DDL e remoção dos recursos do laboratório). 197 verificações unitárias SQL Server, incluindo módulos estáticos da base anterior e os novos negativos. Repetir na revisão Docker final antes de publicar o ramo; este piloto nativo não substitui CI nem gate de imagem.

### SQL Server — criação automática de schema independente vazio

Gate opcional nas mesmas instâncias SQL Server descartáveis: `BLUEGATE_SCHEMA_AUTO_ONLY=1 python3 -u tests/security/run.py`. Prova positiva real com writer SQL user distinto, já owner observado e com CREATE SCHEMA, nunca db_owner/sysadmin/IMPERSONATE dbo. Verifica SQL mostrado/download exato, seleção de um entre vários, aplicação via API e Chrome, novo schema vazio com owner esperado, recompare igual, origem e não selecionados preservados. Writer sem CREATE falha/reverte sem criar schema; writer diferente rejeitado; dbo permanece export-only; objetos, tipos/XML, ACL, propriedades estendidas, defaults/reservas de schema, drift da origem, colisão tardia no destino e trigger DDL tardio (spy não é acionado) são negativos. Sessão encerrada e recursos próprios limpos. Nunca usar bases reais nem elevar um writer para contornar as guardas.

### SQL Server — criação automática de índice nonunique ordinário

Gate opcional exclusivamente SQL Server descartável: `BLUEGATE_INDEX_AUTO_ONLY=1 python3 -u tests/security/run.py`. Verifica browser/API, SQL revisto/download idêntico, writer distinto com ALTER, lock exclusivo, seleção de um índice entre dois, recompare da definição, preservação de origem, índices não escolhidos e linhas duplicadas. Filtro e INCLUDE permanecem manuais. A suite de regressão confirma revisão isolada com aviso do NULL e rejeição de um plano misto UNIQUE/nonunique; a execução da variante nullable fica na suite standalone separada. Os recortes elegíveis int NOT NULL e int nullable estão validados. Sem ALTER, CREATE falha/reverte. Numa seleção atómica de duas tabelas, o primeiro CREATE autorizado precede o segundo sem permissão: ambos os índices ficam ausentes e ambos os conjuntos de linhas intactos após rollback. Testa também drift de tabela, trigger DDL de servidor criado após aprovação (spy não acionado), código exacto e sessão efémera. Não usar bases reais nem aumentar direitos do writer para contornar guardas.


### PostgreSQL — aplicação automática de enum independente

Gate opt-in, exclusivamente PostgreSQL 17, após preparação normal do laboratório:

```sh
BLUEGATE_PG_ENUM_AUTO_ONLY=1 python3 -u tests/security/run.py
```

A interface Chrome verifica motivo de exportação manual em PT-PT para proprietário não comprovado, seleção individual, principal de escrita exigido, pré-visualização/download byte-exact, comandos tipados, confirmação, aplicação/commit e fecho. A API e oráculos independentes verificam tipo e array implícito, proprietário e ACLs, labels incluindo aspas/barras e texto semelhante a SQL, namespace completo, recomparação Equal e preservação da origem e objetos não selecionados. Casos negativos: colisões de tipo/array oculto, enum com array ou função dependente, colunas dependentes, owner de mesmo nome mas atributos elevados, writer diferente do proprietário, alteração de papel após revisão, falta de CREATE com rollback, stale catálogo, event trigger tardio (spy zero), ACL explícita, seleção mista e labels aditivos manual-only. Utiliza roles ordinárias distintas no laboratório e não eleva permissões da aplicação; tipos e roles de prova negativa vivem exclusivamente nos contentores descartáveis rotulados. A suite de enum manual anterior e a suite defensiva padrão permanecem separadas e obrigatórias no gate integrado. Não utilizar bases reais ou publicar logs/artefactos/credenciais.

### PostgreSQL — aplicação automática de índice btree simples

Gate opt-in exclusivamente PostgreSQL 17 descartável: `BLUEGATE_PG_INDEX_AUTO_ONLY=1 python3 -u tests/security/run.py`. Compara heaps ordinárias inteiras, owner e role já autorizados, API/Chrome com SQL e download exatos, writer distinto, lock de tabela e novo índice separado, recomparação igual, origem/índices não selecionados e linhas duplicadas preservados. Filtro, INCLUDE, expressão e seleção múltipla permanecem manuais, com explicações UI. O caso antigo de UNIQUE independente elegível é agora aplicado e recomparado; variantes não provadas permanecem manuais. Writer errado é recusado antes de locks exclusivos; alteração de tabela e event trigger tardio são recusados. Para provar rollback de DDL realmente tentado, apenas no contentor destino de teste, uma sessão administrativa mantém SHARE lock temporário em pg_class: permite leitura de catálogo mas bloqueia CREATE INDEX, provoca lock timeout no comando, ausência do índice e rollback, seguido de libertação do lock. Não utilizar bases reais, publicar artefactos/logs ou elevar writer para contornar guardas.

### PostgreSQL — criação automática de schema vazio independente

Gate opt-in exclusivamente PostgreSQL 17 descartável: BLUEGATE_PG_SCHEMA_AUTO_ONLY=1 python3 -u tests/security/run.py. Prova SQL revisto/download byte-exact, seleção individual, owner efetivo exigido, aplicação via API/Chrome por writer ordinário com CREATE na base (não superuser, CREATEDB ou CREATEROLE), novo namespace vazio/owner/ACL e recomparação, origem e restantes schemas intactos. Writer sem CREATE provoca rollback; owner diferente é recusado; schema com tabela/tipo/função, grants/comentário/default ACL, nome de papel reservado por $user, atributos elevados/mismatch ou seleções múltiplas ficam manuais. Alteração de search_path/default privilégios após preview, colisão e event trigger tardio rejeitam sem mutação; retirar configuração especial recupera elegibilidade comprovada. Cleanup total. Não usar bases reais, logs privados ou elevação de permissões.

### SQL Server — relaxamento NOT NULL de coluna inteira

Gate opt-in exclusivamente SQL Server descartável: `BLUEGATE_SQL_RELAXATION_ONLY=1 python3 -u tests/security/run.py`. A aplicação automática restringe SQL Server 2022 a uma coluna `int`/`bigint` existente sem dependências nem conversão de tipo, num heap equivalente e independente, com evidência nativa de independência e observação física. A comparação e exportação manual já comprovadas continuam disponíveis para os restantes recortes elegíveis, incluindo `tinyint`. Verifica-se seleção única, SQL/download e comando tipado exatos, writer existente distinto dos leitores, autorização explícita de backup e manutenção, alteração seletiva, recomparação, identidade da tabela, dados int/bigint preservados e futura inserção NULL numa transação revertida. Negativos: índice/default/CHECK/estatística/ACL, apertar NOT NULL, seleção mista/múltipla, endpoint fonte, leitor reutilizado, writer sem metadados ou ALTER, tipo ou fonte alterados após revisão, tabela substituída com a mesma definição, lock concorrente, módulo novo/dependência e trigger DDL tardio (spy zero); teste Chromium e cleanup. O fixture concede ALTER de base apenas ao writer sintético existente no laboratório; o produto nunca concede permissões. A [PR #40](https://github.com/mmpmendes/bluegate-community/pull/40) passou 163 verificações focadas, 4.875 verificações reais na regressão completa e 710 unitários. Nunca usar ligações reais ou executar sem backup e janela exclusiva.

### Candidato SQL Server 2022 — apertar NOT NULL

O mesmo seletor `BLUEGATE_SQL_RELAXATION_ONLY=1` inclui o candidato de aperto (não substitui os ensaios anteriores de relaxamento). Usar exclusivamente o laboratório descartável e Chromium. Provas previstas: seleção única int/bigint com comando e download exatos, origem/destino com direção correta, valores extremos bigint, heap vazia, identidade e dados preservados, rejeição nativa de futuros NULL, NULL preexistente ou inserido após revisão revertido sem preencher valores, tentativa com leitor/endpoint de origem recusada, lock concorrente e deriva de origem recusados, confirmação de revisão consumida, dependências/índices/default e tipos fora do recorte bloqueados, aplicação Chromium nos dois sentidos. Mantêm-se as guardas gerais de DDL/identidade e as limitações residuais documentadas. Compilação, testes unitários, execução real e CI deste candidato ainda pendentes; não contabilizar como resultados aprovados nem alterar estado da matriz.

### PostgreSQL — funções SQL-standard escalares

Gate opt-in exclusivamente PostgreSQL 17, após preparação normal do laboratório:

```sh
BLUEGATE_PG_ROUTINE_ONLY=1 python3 -u tests/security/run.py
```

A interface Chrome verifica seleção individual, `CREATE FUNCTION` estrito, pré-visualização e download byte-exact, aplicação indisponível e fecho. A API testa fecho/ordem de dependências, execução manual exclusivamente no contentor descartável rotulado, resultados de chamadas independentes e recomparação, origem errada recusada, callee equivalente alterado após revisão, colisão tardia sem replacement, trigger event tardio (spy zero), default ACL alteradas e preservação de objetos/dados não selecionados. Casos negativos incluem parâmetros renomeados que ocultariam colisão de assinatura, default de argumento, SQL de corpo string, BEGIN ATOMIC, procedure, custom ACL, SECURITY DEFINER, dependências não comprovadas e tipos custom. Não utilizar bases reais ou copiar logs/credenciais/artefactos.


### PostgreSQL — aplicação automática de CHECK literal restrito

Gate opt-in exclusivamente PostgreSQL 17 descartável: `BLUEGATE_PG_CHECK_AUTO_ONLY=1 python3 -u tests/security/run.py`. Prova a seleção individual e lote explícito, SQL tipado e download byte-exact, aplicação e recomparação, writer owner distinto ordinário, preservação da origem e dados/constraints não selecionados, validação real de linhas existentes e rollback atómico do lote (primeiro CHECK válido, segundo violado), nova aprovação após reparação explícita dos dados de teste. Expressão/cast, tipo não int4, índices/FK, ACL de coluna, comentário e NO INHERIT ficam manuais; NOT VALID não selecionável. Writer errado, alteração do catálogo, lock concorrente e event trigger tardio são recusados. Testa também a UI Chromium e cleanup integral. Não usar bases reais ou elevar privilégios.


### PostgreSQL — aplicação automática de DEFAULT literal int4

Gate opt-in exclusivamente PostgreSQL 17 descartável: `BLUEGATE_PG_DEFAULT_AUTO_ONLY=1 python3 -u tests/security/run.py`. Prova seleção de uma coluna modificada, SQL tipado/download exatos, owner efetivo e de sessão distinto dos leitores, aplicação e recomparação, fonte e diferenças não selecionadas preservadas. Oráculo independente confirma linhas antigas iguais inclusive NULL, apenas INSERTs sintéticos posteriores que omitem a coluna ou especificam DEFAULT usam o literal; valores e NULL explícitos preservados. Testa limites 0 e 2147483647. Função/cast/negativo/tipo não int4, default anterior/remoção, índice/FK/ACL de coluna/dependentes view/composite, outra coluna com default, alteração nullability e seleção múltipla ficam manuais. Stale source/destination, writer errado, lock concorrente e event trigger tardio são recusados; lock SHARE temporário em pg_attrdef do contentor descartável provoca timeout dentro do ALTER TABLE e rollback confirmado sem default, seguido de nova revisão explícita. UI Chromium e cleanup integral. Não usar em bases reais ou elevar permissões.


### PostgreSQL — alterar NOT NULL numa coluna independente

Gate opt-in `BLUEGATE_PG_NULLABILITY_AUTO_ONLY=1 python3 -u tests/security/run.py`. Verifica SQL e download exatos, seleção isolada, writer proprietário distinto, dados, OID e ficheiro físico da heap intactos, aceitação de NULL posterior e recomparação. Índice, CHECK, vista dependente, ACL de coluna, default, tipo fora do recorte e seleção mista ficam manuais ou bloqueados. SET NOT NULL valida as linhas existentes, reverte integralmente se encontrar NULL (inclusive inserido depois da revisão, sem alteração de catálogo) e exige nova revisão após correção explícita da fixture. A seleção mista SET/DROP não é elegível para aplicação automática; os dois sentidos recusam writer não proprietário e catálogo de origem/destino obsoleto. O oráculo verifica fonte, coluna não selecionada e dados do destino intactos. O ensaio cobre catálogos obsoletos, trigger tardio, concorrência, rollback bloqueado no catálogo e nova revisão após rollback. Chromium verifica aprovação nos dois sentidos e fim da sessão.

### PostgreSQL — aplicação automática de view de projeção direta

Gate opt-in exclusivamente PostgreSQL 17 descartável: `BLUEGATE_PG_VIEW_AUTO_ONLY=1 python3 -u tests/security/run.py`. Prova AST integral com nós/OIDs/ordinais observados, seleção de uma view e fecho de saídas, uma coluna e projeção reordenada, SQL tipado/download exatos, owner efetivo e de sessão distinto dos leitores, aplicação/recomparação e oráculo independente da definição/owner/ACL/rowtype/array, dados de base e origem intactos. Seleção de saída isolada, múltiplas views, alias, cast/expressão, join/filtro/agregação, ACL, comentário, owner distinto, RLS/índice, outra view dependente, função dependente do tipo composto, colisão de relation/type/array, array implícito renomeado e replacement ficam manuais; security barrier/invoker bloqueados. Writer sem CREATE causa rollback de DDL real; stale source/destination, writer errado, colisão tardia/default ACL/event trigger e concorrência rejeitados. Lock SHARE temporário em pg_class do contentor descartável induz timeout durante CREATE VIEW e rollback confirmado, seguido por nova revisão explícita. UI Chromium, cleanup integral. A regressão CHECK comprova também elegibilidade e definição intacta quando a heap já tem view direta existente; a view nova sobre heap com CHECK mantém-se manual. Não usar em bases reais ou elevar permissões.


### PostgreSQL — aplicação automática de UNIQUE independente

Gate opt-in exclusivamente PostgreSQL 17 descartável: `BLUEGATE_PG_UNIQUE_AUTO_ONLY=1 python3 -u tests/security/run.py`. Prova seleção de uma constraint sobre coluna integer já NOT NULL, SQL/download exatos, índice btree implícito não selecionável separadamente, owner efetivo e de sessão distinto dos leitores, aplicação/recomparação e oráculo independente da definição/flags/owner/NOT NULL/índice, linhas de origem/destino e diferenças não selecionadas intactas. Duplicados reais no destino induzem SQLSTATE 23505 e rollback sem constraint nem índice; reparação explícita dos dados sintéticos e nova revisão são necessárias antes de aplicar. Nullable/tightening, múltiplas colunas/seleções, NULLS NOT DISTINCT, DEFERRABLE, INCLUDE/fillfactor, tipos especiais, PK, índices/constraints/FK dependentes, ACL/comentário/view/rowtype e colisão de namespace permanecem manuais ou bloqueados. Writer errado, stale source/destination, late collision/default ACL/event trigger e lock concorrente recusados; lock SHARE em pg_class descartável causa timeout dentro de ALTER TABLE e rollback confirmado. UI Chromium e cleanup integral. Não usar em bases reais ou elevar permissões.


### SQL Server — aplicação automática de índice UNIQUE standalone

Gate opt-in exclusivamente SQL Server 2022 descartável: `BLUEGATE_SQL_UNIQUE_INDEX_ONLY=1 python3 -u tests/security/run.py`. Prova seleção única e SQL/download exatos (IGNORE_DUP_KEY=OFF), writer distinto com ALTER legítimo, lock, owner dbo herdado, definição/flags, pós-condições e dados existentes/source/unselected intactos. Duplicados reais causam SQL1505 e rollback sem índice; futuro INSERT duplicado também é recusado. Sem ALTER, falta de metadata server, source endpoint, drift, colisão tardia, ACL ou dependente estático novo, trigger DDL e lock concorrente são recusados/revertidos. Múltiplas chaves/DESC/INCLUDE/filtro, outros índices/constraints/FK, view/sinónimo, ACL de coluna, owner distinto/type especial, múltiplas seleções, IGNORE_DUP_KEY ON/opções especiais e replacement permanecem manuais ou bloqueados. Ensaio de identidade física: só na BD sintética de destino, backup COPY_ONLY, renomeação da original e restauro de clone lógico igual com DB_ID diferente no mesmo endpoint, revisão anterior recusada (`endpoint_changed`); original e clone sem o índice e linhas intactas. UI Chromium, cleanup de contentores/redes/backups próprios. Não executar este procedimento em bases reais ou elevar permissões.

## FK NO ACTION PostgreSQL 17 — integridade referencial e prova nativa

Gate opt-in exclusivamente para PostgreSQL 17 descartável: `BLUEGATE_PG_FK_AUTO_ONLY=1 python3 -u tests/security/run.py`. Prova seleção única e SQL/download exatos (NO ACTION nas duas direções), writer distinto ordinário e owner das duas tabelas, locks determinísticos em ambas, aplicação e recomparação, quatro triggers RI nativas e definição/flags, preservação da origem e linhas das duas tabelas. Confirma falha de INSERT/UPDATE órfãos na filha e UPDATE/DELETE referenciados na tabela pai, sem cascatas. Um órfão preexistente induz SQLSTATE 23503 e rollback sem constraint/triggers, writer sem REFERENCES legítimo induz 42501 e rollback. Nullable, múltiplas chaves/seleções, CASCADE, SET NULL, MATCH FULL, DEFERRABLE, índice/constraint/dependência adicional, ACL de coluna, comentário ou owner diferente ficam manuais ou bloqueados; RI desativadas não podem ser exportadas como se fossem enforcing, e o drift do modo RI é observado. Testa alteração tardia da tabela referenciada, do estado RI da origem, colisão de nome, event trigger, lock concorrente em cada tabela e timeout dentro de ALTER TABLE com rollback conhecido, nova revisão explícita, além de UI Chromium e cleanup integral. Prova de identidade física só no destino etiquetado do laboratório: renomear a base descartável, clonar via TEMPLATE com nome/endpoint lógicos idênticos mas OID de base diferente, rejeitar a revisão antiga sem alterar original/clone, limpar clone e restaurar nome original. Não executar este procedimento em bases reais ou elevar permissões.

Gate complementar `BLUEGATE_PG_FK_PK_AUTO_ONLY=1 python3 -u tests/security/run.py` repete os fluxos de aprovação, SQL byte-exact, duas relações bloqueadas, rollback 23503/42501/lock, mudanças obsoletas, trigger DDL tardio, clone físico e Chromium contra PK preexistentes. Oracle independente preserva os OIDs da PK e índice, definição, owner e flags de replica identity nas duas bases, incluindo depois do rollback e pelo fluxo UI. PK referenciada ausente ou diferente/DEFERRABLE, backing index com INCLUDE ou clustered, replica identity FULL, índice UNIQUE autónomo fora do recorte comprovado, outra chave/índice ou dependência ficam manuais ou bloqueados. Nem selecionar FK com dependência PK ausente nem selecionar exclusivamente essa PK autoriza criá-la automaticamente. Não criar PK numa heap existente por este caminho. A suite de FK sobre UNIQUE também cobre uma PK preexistente como caso adicional.

Para o recorte de [FK compostas](CAPABILITY-RESTRICTIONS.md#fk-composta-postgresql-17), executar os dois cenários em clusters descartáveis com o mesmo ambiente de testes e Chromium. Os resultados exatos de bancada estão registados abaixo.

```sh
BLUEGATE_PG_FK_COMPOSITE=1 BLUEGATE_PG_FK_AUTO_ONLY=1 python3 -u tests/security/run.py
BLUEGATE_PG_FK_COMPOSITE=1 BLUEGATE_PG_FK_PK_AUTO_ONLY=1 python3 -u tests/security/run.py
```

A chave usa `(code, id)` sobre colunas físicas `(id, code)`. A variante de destino com ordem inversa bloqueia a seleção. O par órfão `(20, 1)` combina valores que existem separadamente e deve provocar 23503 sem alterar linhas, chave ou triggers. O cenário PK inclui chave em falta. Os dois repetem os testes de writer, concorrência, revisão obsoleta, rollback, SQL exato e preservação dos objetos não selecionados. O gate complementar em ambos os modos verifica uma FK de três colunas com nomes distintos entre filha e pai, ordem exata, um tuplo inválido que combina valores existentes, preservação da chave/índice e dos dados, recusa de FK composta sobre índice UNIQUE autónomo e alteração tardia de nullability da segunda coluna da filha; estes casos adicionais foram aprovados nos dois modos no gate exato.

### Validação exata de FK composta PostgreSQL 17

Revisão de produto e fixtures `ef60893891caa53135fb7171e91910157c0401f5`, árvore `676f13ff176568ea3b451b66b60128e4bf70a8bf`, com imagem Linux x86-64 congelada da mesma revisão, PostgreSQL 17, SQL Server 2022 e bases sintéticas descartáveis. A compilação Release .NET 10 terminou sem avisos ou erros.

| Evidência | Resultado |
|---|---:|
| Testes unitários (Core, Data, PostgreSQL, SQL Server) | 762/762 |
| Gate focado FK composta sobre UNIQUE | 398/398 |
| Gate focado FK composta sobre PK | 435/435 |
| Gate focado total (um executor) | 833/833, 681,332 s |
| Regressão integral (26 modalidades; um executor PG e um SQL/base no máximo) | 6.151/6.151, 3.373,188 s |

Os dois modos focados foram repetidos dentro da regressão integral. As provas positivas e negativas de ordem, correspondência assimétrica de três colunas, integridade de tuplo, preservação da chave, exclusão de índice autónomo composto e alteração tardia de nullability foram verificadas em ambos. Revisões inaplicáveis mantêm-se recusadas, sem alteração de dados. O gate preservou inputs imutáveis, comprovou isolamento dos recursos próprios e concluiu sem recursos temporários remanescentes. Resumo focal SHA256 `7b0ce654f8eea5ba2c78ee0455eb4b34802123dfc3ee7032e064d4a78aeaef5d`; resumo integral SHA256 `774038c6364d414cf55bf03d381c36c5ed1f485da0a6459ec8ed64abaa18b01c`. Estes resultados não demonstram outras variantes de FK nem encerram [limites residuais de identidade DML](dml-relation-identity-validation.md) ou [observações DDL](DDL-TRIGGER-OBSERVATION-VALIDATION.md). A regressão não demonstra continuidade absoluta nem elimina a necessidade das condições operacionais de segurança. CI e integração são verificações distintas.

O gate complementar `BLUEGATE_PG_FK_INDEX_AUTO_ONLY=1 python3 -u tests/security/run.py` executa o mesmo fluxo com um btree UNIQUE autónomo preexistente. O catálogo confirma o OID do índice efetivamente referenciado pela FK, a ausência de constraint proprietária e a dependência automática na coluna pai. Os oráculos comparam OIDs, definição, owner, identidade de réplica e linhas antes e depois. O ensaio inclui índice ausente ou diferente, INCLUDE, DESC, NULLS NOT DISTINCT, clustering, replica identity explícita, outra chave candidata e alterações posteriores à revisão. Também confirma rejeições de órfãos futuros, rollback com órfãos preexistentes ou sem REFERENCES, concorrência nas duas tabelas e o percurso de aprovação em Chromium.

## PostgreSQL 17 — índice UNIQUE autónomo independente

Gate opt-in exclusivamente para bancos sintéticos descartáveis: `BLUEGATE_PG_UNIQUE_INDEX_AUTO_ONLY=1 python3 -u tests/security/run.py`. Prova seleção única e SQL/download byte-exact, writer owner distinto ordinário, ACCESS EXCLUSIVE, definição/flags, uma dependência nativa automática para a coluna, ausência de constraint/PK, identidade da heap e do índice de origem/replica identity intactas, origem e dados/índices/constraints não selecionados intactos. Duplicados existentes induzem SQLSTATE 23505 e rollback sem índice/linha/constraint; nova revisão após reparação explícita do fixture. Futuro INSERT duplicado é recusado. Numa coluna nullable, o gate confirma a preservação de múltiplos NULL com NULLS DISTINCT. Com NULLS NOT DISTINCT, dois NULL existentes causam rollback e um segundo NULL posterior é rejeitado. O gate composto valida a ordem das colunas, uma dependência nativa por coluna, valores repetidos numa única coluna e rollback por tuplo repetido com NULLS NOT DISTINCT. O gate verifica os bits nativos de ASC/DESC e a posição dos NULL por chave. Chromium confirma a direção, a posição e a política de NULL no SQL revisto e no download. Para um índice com INCLUDE, o browser mantém a aprovação oculta e apresenta o motivo de exportação manual. O gate verifica as opclasses nativas int2_ops, int4_ops e int8_ops, incluindo chaves compostas de tipos mistos, e preserva os extremos de smallint e bigint. Múltiplas seleções, INCLUDE/filtro/expressão/fillfactor, outro índice/constraint/FK/dependente, ACL de coluna, comentário/tipo/default especiais, clustered/replica identity ou replacement permanecem manuais ou bloqueados. Writer errado, late owner/ACL/mudança de tabela/nome/trigger, origem alterada, event trigger e lock concorrente são recusados; lock SHARE temporário em pg_class descartável causa timeout dentro de CREATE INDEX e rollback conhecido. Clone físico do destino descartável via TEMPLATE, mesmo nome/endpoint mas OID de base diferente, rejeitado (`endpoint_changed`); original/clone sem índice, dados e OIDs das heaps intactos. UI Chromium, cleanup integral. Não executar em bases reais ou elevar permissões.

**Recorte SQL Server nullable validado:** `BLUEGATE_SQL_UNIQUE_INDEX_ONLY=1 python3 -u tests/security/run.py` estende a prova nativa em tabelas sintéticas. Uma chave int ASC existente pode permanecer nullable; o índice não filtrado admite só um NULL. Comprova SQL revisto/download byte-exact incluindo aviso e IGNORE_DUP_KEY=OFF, writer/ALTER, lock e catálogo, preservação da coluna/heap/source/unselected e linhas, um NULL existente e primeiro NULL futuro aceites, segundo NULL futuro rejeitado, dois NULL preexistentes provocam SQL1505 e rollback, só nova revisão após reparação explícita do fixture, drift de nullability de destino e ordenação de origem, e Chromium. O recorte não cobre defaults, computed, composto, filtro/INCLUDE ou dependentes. A regressão nonunique cobre rejeição de seleção mista. [PR #42](https://github.com/mmpmendes/bluegate-community/pull/42), commit `fd6beaeaee2f1d83ec7022cfce1897e8877e5032`: 727 testes unitários, 460 + 100 verificações focadas reais e 5.024 na regressão integral de 22 cenários (909,938 s, quatro executores), CI [52552247217](https://github.com/mmpmendes/bluegate-community/actions/runs/52552247217) aprovado. SHA256 do resumo integral: `0bd27f1ddf0ccac6eed3333c1daca9c91ecae5ee73008f25a64fe2c1ff737108`.

**Recorte candidato UUID (gate por executar):** a mesma suite `BLUEGATE_PG_UNIQUE_INDEX_AUTO_ONLY=1 python3 -u tests/security/run.py` inclui casos UUID isolados; não foi ainda executada nesta revisão. Deve provar os valores UUID nativos extremos intactos, opclass padrão uuid_ops de pg_catalog, tipo/política de NULL e flags, dependência nativa única, owner e OIDs, SQL revisto e download byte-exact, isolamento de um índice, rejeição de writer errado e origem/destino obsoletos, rollback 23505 com duplicado preexistente e rejeição de novo duplicado; só depois de reparação explícita do fixture e nova revisão se volta a aplicar. UUID nullable, DESC, NULLS NOT DISTINCT, composto, default, INCLUDE ou UUID em payload permanecem manuais; Chromium prova caso bloqueado e commit do caso elegível. Executar na bancada descartável com ambos endpoints e logs de cleanup, seguida de regressão completa e CI; sem alterar produção. Não contabilizar como prova real antes de correr o gate.

### PostgreSQL — PRIMARY KEY lógica independente (candidato em validação)

Modo isolado preparado `BLUEGATE_PG_PRIMARY_AUTO_ONLY=1`: duas bases descartáveis PG17 e Chromium; confirma WAL não lógico, revisão/download exatos, owner legítimo distinto, criação atómica de constraint e btree interno, flags nativas, dados/origem/heap e objetos não selecionados preservados. O catálogo mantém `relreplident=d` e `indisreplident=false`; o índice primário passa a ser a identidade efetiva DEFAULT. A fixture inclui duplicados/rollback, revisão consumida, nova revisão após reparação explícita do fixture, drift de origem/destino, publicação, lock de tabela, nulabilidade, namespace, tipo, índice adicional e PK deferrable recusados. Testes unitários preparam casos sem evidência de WAL não lógico e de ausência de publicações; ambas são condições necessárias, sem alteração de configuração. Não executar em bases reais. A fixture e a compilação não foram executadas nesta preparação; classificação permanece por validar.
