# Testes

As suites executáveis `DbCompare.Core.Tests`, `DbCompare.Data.Tests`, `DbCompare.SqlServer.Tests` e `DbCompare.PostgreSql.Tests` usam dados sintéticos e não necessitam de BD. Ver os comandos de build/execução no README.

## Preencher NULL com DEFAULT existente

**Recortes funcionais validados localmente, em revisão.** As duas provas foram efetuadas em candidatos locais distintos, usando exclusivamente bases descartáveis; não são um resultado de CI, uma regressão integral do candidato combinado ou uma prova universal de suporte a DEFAULT.

| Motor e recorte | Prova funcional real | Preservação observada |
|---|---|---|
| PostgreSQL 17, única coluna `int4`, mesmo DEFAULT inteiro literal não negativo existente | Comparação e revisão pela interface normal, consentimento explícito, aplicação confirmada e nova comparação igual. Dois NULL foram preenchidos com o literal 7 e a coluna passou a NOT NULL. | Origem, valores não nulos e objetos não selecionados intactos; DEFAULT e identidades físicas observadas preservados. |
| SQL Server 2022, única coluna `int`, mesma constraint DEFAULT nomeada e literal determinístico existente | Comparação e revisão normal, escritor distinto ordinário já elegível, efeito exato aprovado e backup/restauro verificado, commit real e nova comparação igual. Dois NULL foram preenchidos com o literal 7 e a coluna passou a NOT NULL. | Origem, valores não nulos, catálogo e objetos não selecionados intactos; identidade da tabela e da constraint DEFAULT e atribuições de permissões observadas preservadas. |

Os dois caminhos são operações tipadas separadas do aperto de NOT NULL sem preencher valores. São necessários seleção única, limite de 10 000 linhas, autorização nativa, confirmação explícita da alteração dos dados e todas as guardas de identidade, catálogo, bloqueio, revisão e transação. A prova SQL Server não qualifica um perfil de aperto direto com ACL explícita relevante nem certifica cobertura integral de direitos efetivos. As provas de commit não substituem testes negativos, rollback, concorrência, regressão integral e CI do candidato final. [Recorte e restrições](CAPABILITY-RESTRICTIONS.md#preencher-null-com-default-existente).

## Reconstrução ordinal SQL Server (recorte em revisão)

Ensaios reais locais distintos em bases descartáveis: preparação de cópia tipada com reversão obrigatória (`rolled_back:trial_preparation_verified`, zero alterações); e substituição definitiva de uma heap dbo de duas colunas int NOT NULL em ordem inversa (`committed:reorder_final_verified`, uma alteração), com leitor proprietário real, writer separado ordinário, backup restaurado com cópia independente verificada e confirmação específica. O ensaio de substituição confirmou recomparação igual, ordem e identidade física nova, preservação do multiconjunto dos dados por nome (incluindo duplicados), metadados e atribuições de permissões observadas, origem, cópia restaurada e objetos não selecionados intactos, sem auxiliar. Requer seleção e escopo exatos; não qualifica ACL explícita aplicável nem outras estruturas. [Limites](SQLSERVER-REORDER-DRAFT.md). A prova não substitui validação de integração nem regressão integral do candidato final.


## Reconstrução ordinal PostgreSQL (recorte em revisão)

Prova funcional local através da comparação, revisão e rota dedicada de reconstrução, com três novas bases PostgreSQL 17.12 descartáveis e independentes, backup efetivamente restaurado, leitor ordinário e proprietário distinto. `committed:pg_ordinal_final_verified`, uma alteração; recomparação igual, nova identidade e ordem física, multiconjunto original (duplicados e extremos) preservado, mesma ACL e proprietário, objetos não selecionados, origem e cópia restaurada intactos, nenhuma auxiliar. Comandos apresentados separadamente e export deliberadamente bloqueado; sem Apply genérico. Seletor positivo independente: `BLUEGATE_PG_ORDINAL_PRODUCT_FINAL_ONLY=1 python3 -u tests/security/pg_ordinal_product_final.py` após os pré-requisitos do laboratório. A fixture exige recursos descartáveis e não usa bases existentes. [Limites](CAPABILITY-RESTRICTIONS.md#reconstrucao-ordinal-postgresql). A prova funcional não substitui a regressão integral e a qualificação de concorrência/rollback do candidato final.

## Alteração direta de nullability com ACL explícita

**Recorte funcional local, candidato em revisão.** Em SQL Server 2022 Developer, três bases sintéticas independentes e descartáveis: comparação, seleção única, revisão de SQL exato e execução do fluxo normal com writer ordinário separado e referência independente do proprietário real. As duas direções `NULL → NOT NULL` e `NOT NULL → NULL` produziram `committed:ok`, uma alteração cada, e nova comparação igual. Backups verificados, origem, tabela não selecionada, multiconjunto de valores, identidade física, ACL, roles e principals observados ficaram intactos, com igualdade entre as observações independentes e limpeza dos contentores. Build Release sem erros/avisos e 982 testes unitários aprovados no candidato combinado. [Limites](SQLSERVER-EXPLICIT-ACL-NULLABILITY.md). Não certifica outros perfis de permissões, concorrência adversa ou a regressão integral.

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

O mesmo laboratório dispõe de um gate adicional, isolado, sem ligar a bases reais. Executa browser (seleção, dependência, SQL e download exatos, botão Aplicar indisponível para classes não elegíveis, fluxo de aprovação e fim de sessão), API e fixtures SQL Server Developer para schemas dbo-owned, sequências independentes (CREATE e ALTER configuração sem restart), DEFAULT literal, CHECK confiável (inclusive predicado de múltiplas colunas), PK/UNIQUE nomeado, incluindo clustered apenas em heap sem índices, FK NO ACTION, índice UNIQUE ordinário, widening finito e numérico com valores extremos preservados, bloqueios dependentes e regressão de criação simples de heap. O teste executa o SQL descarregado manualmente para classes export-only apenas na sua BD destino descartável e etiquetada, e utiliza o próprio fluxo de aplicação para classes elegíveis. Faz backup com CHECKSUM e restauro em base descartável separada antes de autorizar a aplicação. Verifica igualdade da definição observada, fonte/linhas existentes e diferenças não escolhidas intactas, comportamento DEFAULT e rollback de dois comandos após CHECK inválido. DEFAULT literal, CHECK confiável, keys nonclustered e FK NO ACTION restritas usam aprovação exata, writer distinto, lock e pós-condições de todos os objetos de catálogo. Ensaios reais recusam writer sem metadata, revisão obsoleta e trigger DDL de servidor criado após aprovação; um CHECK inválido reverte o DEFAULT previamente executado na mesma transação. Duplicados em UNIQUE e órfãos em FK falham e revertem, com linhas intactas. A mutação da tabela referenciada após aprovação bloqueia FK obsoleta. UI aplica CHECK e UNIQUE com confirmação e writer distintos. Clustered keys, índices autónomos fora dos recortes UNIQUE comprovados, widening, schemas fora dos recortes elegíveis e sequências continuam export-only. O índice UNIQUE standalone int NOT NULL elegível neste gate aplica-se pela aprovação real. A criação de heap simples usa a política automática anterior.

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

Gate opcional nas mesmas instâncias SQL Server descartáveis: `BLUEGATE_SCHEMA_AUTO_ONLY=1 python3 -u tests/security/run.py`. Prova positiva real com writer SQL user distinto, já owner observado e com CREATE SCHEMA, nunca db_owner/sysadmin/IMPERSONATE dbo. Verifica SQL mostrado/download exato, seleção de um entre vários, aplicação via API e Chrome, novo schema vazio com owner esperado, recompare igual, origem e não selecionados preservados. Writer sem CREATE falha/reverte sem criar schema; writer diferente rejeitado; dbo permanece export-only na capacidade comprovada; objetos, tipos/XML, ACL, propriedades estendidas, defaults/reservas de schema, drift da origem, colisão tardia no destino e trigger DDL tardio (spy não é acionado) são negativos. Sessão encerrada e recursos próprios limpos. Nunca usar bases reais nem elevar um writer para contornar as guardas.

**Recorte dbo-owned validado em bancada:** o mesmo seletor prepara um login SQL owner legítimo sem sysadmin/CONTROL SERVER apenas na BD sintética de destino, antes de qualquer comparação (sem alterações de direitos pela aplicação). Requer evidência do dbo nativo e writer distinto já proprietário da DB com CREATE SCHEMA efetivo. A fixture verifica o writer ordinário rejeitado antes de escrever; fonte, não selecionado, proprietário exato e namespace vazio; ACL, conteúdo/tipo, propriedade estendida e default reservado ficam manuais ou bloqueados, drift da origem e colisão tardia rejeitados. Mantém as provas de rollback do writer ordinário sem CREATE e as guardas DDL anteriores. A fixture adicional dbo prepara a BD descartável em modo nativo READ_ONLY antes de qualquer nova comparação e revisão, com o mesmo owner legítimo. Exige revisão elegível, erro nativo SQL Server 3906 no estágio ddl_body após envio, estado rolled_back confirmado, revisão consumida, catálogo independente de ambas as bases intocado; restaura o modo original somente no laboratório e repete por nova revisão com commit e o mesmo owner. Se a falha ocorrer antes do envio ou o rollback for desconhecido, o teste falha: não se conta como rollback comprovado. O caso prova a recusa nativa de uma escrita, não a reversão específica de uma primeira mutação já executada numa seleção múltipla dbo; esse intercalar ainda não tem fixture determinística legítima. Seleção múltipla dbo-owned permanece apenas exportação manual e o gate verifica a rejeição de aplicação sem alterar nenhuma das bases. A aplicação não concede IMPERSONATE, CONTROL, db_owner, sysadmin nem altera owner ou roles. O recorte foi aprovado em 244 verificações deste modo. [Validação integral F1](#validação-integral-f1).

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

<a id="candidato-sql-server-2022--apertar-not-null"></a>

### SQL Server 2022 — apertar NOT NULL (validado)

O mesmo seletor `BLUEGATE_SQL_RELAXATION_ONLY=1` inclui o recorte validado de aperto (não substitui os ensaios anteriores de relaxamento). Usar exclusivamente o laboratório descartável e Chromium. Provas: seleção única int/bigint com comando e download exatos, origem/destino com direção correta, valores extremos bigint, heap vazia, identidade e dados preservados, rejeição nativa de futuros NULL, NULL preexistente ou inserido após revisão revertido sem preencher valores, tentativa com leitor/endpoint de origem recusada, writer ALTER-only sem UPDATE recusado antes do SQL, lock concorrente e deriva de origem recusados, confirmação de revisão consumida, dependências/índices/default e tipos fora do recorte bloqueados, aplicação Chromium nos dois sentidos. O diagnóstico descartável de 635994b confirmou rejeição nativa SQL229 por ausência de UPDATE (SELECT=1, ALTER=1, UPDATE=0), com rollback e dados/identidade/origem intactos. A fixture positiva separada provisiona de início os direitos legítimos no laboratório; o produto apenas observa os direitos já existentes. A correção requer recusa antes do SQL para o writer sem UPDATE, sem enfraquecer guardas. Mantêm-se as guardas gerais de DDL/identidade e as limitações residuais documentadas. A correção passou 286 verificações deste modo, testes unitários e regressão integral. CI e integração são etapas distintas. [Validação integral F1](#validação-integral-f1).

### SQL Server — alteração de DEFAULT nomeado existente, validada em bancada

Gate exclusivo SQL Server 2022 descartável e Chromium existente: `BLUEGATE_SQL_EXISTING_DEFAULT_APPLY_ONLY=1 python3 -u tests/security/run.py`.

**116/116 verificações reais** no candidato reconciliado `3f9080f9c5313b220d49c2246f2522f13af92c48` (89,7 s; recibo SHA-256 `87d64a9c713c79c763cb4a2a6d39cabf521e16df234314a9d1f1dc57ac1c25f6`), mais **442 testes unitários SQL** e build Release do Web/driver (manifesto SHA-256 `f98192375c65186be10f8375127b09a9f399956d2ec1e83b2604cddd3bf4b61b`). Código/184 ficheiros compilados intactos antes e depois; cleanup integral. A prova anterior isolada `09ab05ea3adcd7c10678489656dcc0ce78fef8d5` também passou 116/116, mas não substitui esta repetição.

O gate comprova seleção única e revisão (artefacto não executável autonomamente, par exato de comandos e hashes), inspeção de Comandos obrigatória e ausência de pedidos apply sem aprovação na UI. Duas aplicações aprovadas via API (1→2 e 2→2147483647), nova identidade de constraint observada, mesma coluna/tabela, linhas/origem/catálogo não selecionado preservados, INSERT futuro de prova revertido e recomparação igual. Rejeições sem mutação: confirmações ausentes, metadata/credenciais insuficientes, drift lógico/físico ou de permissões, lock concorrente, revisão consumida e variante int fora do recorte.

O driver descartável separado `BLUEGATE_SQL_EXISTING_DEFAULT_TYPED_ONLY=1` passou **30/30** em `bd9bc31ba4d62f66d7225ec9e6fa776dfd508f56`, incluindo rollback após cada comando e commit preservando origem/linhas/catálogo. É prova transacional do driver, não rollback pós-dispatch forçado pela API. As guardas gerais e a classificação `unknown` mantêm-se; o lock observado não demonstra exclusão de DDL global. Backup e manutenção exclusiva são obrigatórios. Consultar os [três recortes históricos de prova e limites](../tests/fixtures/sqlserver-existing-default/README.md) e as [restrições atuais](CAPABILITY-RESTRICTIONS.md#alterar-default-existente). O candidato final combinado ainda exige regressão integral e CI antes de merge. Nunca executar o laboratório em bases reais ou elevar permissões.

### PostgreSQL — funções SQL-standard escalares

Gate opt-in exclusivamente PostgreSQL 17, após preparação normal do laboratório:

```sh
BLUEGATE_PG_ROUTINE_ONLY=1 python3 -u tests/security/run.py
```

A interface Chrome verifica seleção individual, `CREATE FUNCTION` estrito, pré-visualização e download byte-exact, aplicação indisponível e fecho. A API testa fecho/ordem de dependências, execução manual exclusivamente no contentor descartável rotulado, resultados de chamadas independentes e recomparação, origem errada recusada, callee equivalente alterado após revisão, colisão tardia sem replacement, trigger event tardio (spy zero), default ACL alteradas e preservação de objetos/dados não selecionados. Casos negativos incluem parâmetros renomeados que ocultariam colisão de assinatura, default de argumento, SQL de corpo string, BEGIN ATOMIC, procedure, custom ACL, SECURITY DEFINER, dependências não comprovadas e tipos custom. Não utilizar bases reais ou copiar logs/credenciais/artefactos.


### PostgreSQL — aplicação automática de CHECK literal restrito

`<=` e `=` em `int4` continuam indisponíveis para aplicação automática. O ensaio de leitura abaixo valida a observação isolada em PostgreSQL 17. A ativação continua a exigir prova da forma e do proprietário da tabela, da revalidação sob lock e da aplicação transacional.

Gate opt-in exclusivamente PostgreSQL 17 descartável: `BLUEGATE_PG_CHECK_AUTO_ONLY=1 python3 -u tests/security/run.py`. Prova a seleção individual e lote explícito, SQL tipado e download byte-exact, aplicação e recomparação, writer owner distinto ordinário, preservação da origem e dados/constraints não selecionados, validação real de linhas existentes e rollback atómico do lote (primeiro CHECK válido, segundo violado), nova aprovação após reparação explícita dos dados de teste. Expressão/cast, tipo não int4, índices/FK, ACL de coluna, comentário e NO INHERIT ficam manuais; NOT VALID não selecionável. Writer errado, alteração do catálogo, lock concorrente e event trigger tardio são recusados. Testa também a UI Chromium e cleanup integral. Não usar bases reais ou elevar privilégios.

#### Observação de CHECK em modo de leitura

Após a preparação normal do laboratório e o build Release de Web e
`DbCompare.PostgreSql.Tests`, executar:

```sh
BLUEGATE_PG_CHECK_COMPARISONS_OBSERVER_ONLY=1 python3 -u tests/security/run.py
```

O driver de teste usa dois PostgreSQL 17 descartáveis. Confirma os operadores
e funções nativos e as árvores de expressão de `<=` e `=` em ambas as bases.
Cobre dez constraints fora do recorte, um OID ausente e um `search_path` não
canónico. O ensaio retira a permissão de leitura do catálogo após abrir as
ligações, confirma a recusa e repõe o privilégio. Compara os dados, constraints
e dependências antes e depois. O ensaio concluiu 41 verificações, incluindo a
remoção dos contentores e das redes que criou.


### PostgreSQL — aplicação automática de DEFAULT literal int4

Gate opt-in exclusivamente PostgreSQL 17 descartável: `BLUEGATE_PG_DEFAULT_AUTO_ONLY=1 python3 -u tests/security/run.py`. Prova seleção de uma coluna modificada, SQL tipado/download exatos, owner efetivo e de sessão distinto dos leitores, aplicação e recomparação, fonte e diferenças não selecionadas preservadas. Oráculo independente confirma linhas antigas iguais inclusive NULL, apenas INSERTs sintéticos posteriores que omitem a coluna ou especificam DEFAULT usam o literal; valores e NULL explícitos preservados. Testa limites 0 e 2147483647. Função/cast/negativo/tipo não int4, default anterior/remoção, índice/FK/ACL de coluna/dependentes view/composite, outra coluna com default, alteração nullability e seleção múltipla ficam manuais. Stale source/destination, writer errado, lock concorrente e event trigger tardio são recusados; lock SHARE temporário em pg_attrdef do contentor descartável provoca timeout dentro do ALTER TABLE e rollback confirmado sem default, seguido de nova revisão explícita. UI Chromium e cleanup integral. Não usar em bases reais ou elevar permissões.


### PostgreSQL — alterar NOT NULL numa coluna independente

Gate opt-in `BLUEGATE_PG_NULLABILITY_AUTO_ONLY=1 python3 -u tests/security/run.py`. Verifica SQL e download exatos, seleção isolada, writer proprietário distinto, dados, OID e ficheiro físico da heap intactos, aceitação de NULL posterior e recomparação. Índice, CHECK, vista dependente, ACL de coluna, default, tipo fora do recorte e seleção mista ficam manuais ou bloqueados. SET NOT NULL valida as linhas existentes, reverte integralmente se encontrar NULL (inclusive inserido depois da revisão, sem alteração de catálogo) e exige nova revisão após correção explícita da fixture. A seleção mista SET/DROP não é elegível para aplicação automática; os dois sentidos recusam writer não proprietário e catálogo de origem/destino obsoleto. O oráculo verifica fonte, coluna não selecionada e dados do destino intactos. O ensaio cobre catálogos obsoletos, trigger tardio, concorrência, rollback bloqueado no catálogo e nova revisão após rollback. Chromium verifica aprovação nos dois sentidos e fim da sessão.

### PostgreSQL — aplicação automática de view de projeção direta

Gate opt-in exclusivamente PostgreSQL 17 descartável: `BLUEGATE_PG_VIEW_AUTO_ONLY=1 python3 -u tests/security/run.py`. Prova AST integral com nós/OIDs/ordinais observados, seleção de uma view e fecho de saídas, uma coluna e projeção reordenada, SQL tipado/download exatos, owner efetivo e de sessão distinto dos leitores, aplicação/recomparação e oráculo independente da definição/owner/ACL/rowtype/array, dados de base e origem intactos. Seleção de saída isolada, múltiplas views, alias, cast/expressão, join/filtro/agregação, ACL, comentário, owner distinto, RLS/índice, outra view dependente, função dependente do tipo composto, colisão de relation/type/array, array implícito renomeado e replacement ficam manuais; security barrier/invoker bloqueados. Writer sem CREATE causa rollback de DDL real; stale source/destination, writer errado, colisão tardia/default ACL/event trigger e concorrência rejeitados. Lock SHARE temporário em pg_class do contentor descartável induz timeout durante CREATE VIEW e rollback confirmado, seguido por nova revisão explícita. UI Chromium, cleanup integral. A regressão CHECK comprova também elegibilidade e definição intacta quando a heap já tem view direta existente; a view nova sobre heap com CHECK mantém-se manual. Não usar em bases reais ou elevar permissões.


### PostgreSQL — aplicação automática de UNIQUE independente

Gate opt-in exclusivamente PostgreSQL 17 descartável: `BLUEGATE_PG_UNIQUE_AUTO_ONLY=1 python3 -u tests/security/run.py`. Prova seleção de uma constraint sobre coluna integer já NOT NULL, SQL/download exatos, índice btree implícito não selecionável separadamente, owner efetivo e de sessão distinto dos leitores, aplicação/recomparação e oráculo independente da definição/flags/owner/NOT NULL/índice, linhas de origem/destino e diferenças não selecionadas intactas. Duplicados reais no destino induzem SQLSTATE 23505 e rollback sem constraint nem índice; reparação explícita dos dados sintéticos e nova revisão são necessárias antes de aplicar. Nullable/tightening, múltiplas colunas/seleções, NULLS NOT DISTINCT, DEFERRABLE, INCLUDE/fillfactor, tipos especiais, PK, índices/constraints/FK dependentes, ACL/comentário/view/rowtype e colisão de namespace permanecem manuais ou bloqueados. Writer errado, stale source/destination, late collision/default ACL/event trigger e lock concorrente recusados; lock SHARE em pg_class descartável causa timeout dentro de ALTER TABLE e rollback confirmado. UI Chromium e cleanup integral. Não usar em bases reais ou elevar permissões.


### SQL Server — aplicação automática de índice UNIQUE standalone

Gate opt-in exclusivamente SQL Server 2022 descartável: `BLUEGATE_SQL_UNIQUE_INDEX_ONLY=1 python3 -u tests/security/run.py`. Prova seleção única e SQL/download exatos (IGNORE_DUP_KEY=OFF), writer distinto com ALTER legítimo, lock, owner dbo herdado, definição/flags, pós-condições e dados existentes/source/unselected intactos. Duplicados reais causam SQL1505 e rollback sem índice; futuro INSERT duplicado também é recusado. Sem ALTER, falta de metadata server, source endpoint, drift, colisão tardia, ACL ou dependente estático novo, trigger DDL e lock concorrente são recusados/revertidos. Chaves fora dos recortes adicionais abaixo, INCLUDE/filtro, outros índices/constraints/FK, view/sinónimo, ACL de coluna, owner distinto/type especial, múltiplas seleções, IGNORE_DUP_KEY ON/opções especiais e replacement permanecem manuais ou bloqueados. Ensaio de identidade física: só na BD sintética de destino, backup COPY_ONLY, renomeação da original e restauro de clone lógico igual com DB_ID diferente no mesmo endpoint, revisão anterior recusada (`endpoint_changed`); original e clone sem o índice e linhas intactas. UI Chromium, cleanup de contentores/redes/backups próprios. Não executar este procedimento em bases reais ou elevar permissões.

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

**Recorte SQL Server nullable validado:** `BLUEGATE_SQL_UNIQUE_INDEX_ONLY=1 python3 -u tests/security/run.py` estende a prova nativa em tabelas sintéticas. Uma chave int ASC existente pode permanecer nullable; o índice não filtrado admite só um NULL. Comprova SQL revisto/download byte-exact incluindo aviso e IGNORE_DUP_KEY=OFF, writer/ALTER, lock e catálogo, preservação da coluna/heap/source/unselected e linhas, um NULL existente e primeiro NULL futuro aceites, segundo NULL futuro rejeitado, dois NULL preexistentes provocam SQL1505 e rollback, só nova revisão após reparação explícita do fixture, drift de nullability de destino e ordenação de origem, e Chromium. Este recorte nullable não cobre defaults, computed, composto, filtro/INCLUDE ou dependentes; o recorte composto NOT NULL distinto é descrito abaixo. A regressão nonunique cobre rejeição de seleção mista. [PR #42](https://github.com/mmpmendes/bluegate-community/pull/42), commit `fd6beaeaee2f1d83ec7022cfce1897e8877e5032`: 727 testes unitários, 460 + 100 verificações focadas reais e 5.024 na regressão integral de 22 cenários (909,938 s, quatro executores), CI [52552247217](https://github.com/mmpmendes/bluegate-community/actions/runs/52552247217) aprovado. SHA256 do resumo integral: `0bd27f1ddf0ccac6eed3333c1daca9c91ecae5ee73008f25a64fe2c1ff737108`.

**Recorte UUID validado em bancada:** a mesma suite `BLUEGATE_PG_UNIQUE_INDEX_AUTO_ONLY=1 python3 -u tests/security/run.py` inclui casos UUID isolados; o gate desta revisão passou 648 verificações. Prova os valores UUID nativos extremos intactos, opclass padrão uuid_ops de pg_catalog, tipo/política de NULL e flags, dependência nativa única, owner e OIDs, SQL revisto e download byte-exact, isolamento de um índice, rejeição de writer errado e origem/destino obsoletos, rollback 23505 com duplicado preexistente e rejeição de novo duplicado; só depois de reparação explícita do fixture e nova revisão se volta a aplicar. UUID nullable, DESC, NULLS NOT DISTINCT, composto, default, INCLUDE ou UUID em payload permanecem manuais; Chromium prova caso bloqueado e commit do caso elegível. A regressão integral também passou este modo. [Validação integral F1](#validação-integral-f1).

<a id="sql-guid-focal"></a>

### SQL Server 2022 — índice UNIQUE autónomo GUID (validação focada)

`BLUEGATE_SQL_UNIQUE_GUID_ONLY=1 python3 -u tests/security/run.py` seleciona o gate real do recorte [GUID restrito](CAPABILITY-RESTRICTIONS.md#guid-sql-server-2022), exclusivamente em instâncias sintéticas descartáveis SQL Server 2022 com Chromium. A revisão `7d20151e7c1535ca7214c4b9c3ecaa33f7c6251c` passou **141/141 verificações reais** e **400/400 testes unitários SQL Server**; o gate nativo anterior passou 23/23 com aplicação do produto ainda bloqueada, não sendo prova de aplicação automática. O ensaio real da revisão validou a seleção única, SQL e download exatos, aprovação API e UI, metadados e writer, duplicados com rollback, revisões obsoletas e preservação de dados/origem/objetos não selecionados. O build verificado ficou intacto, os recursos descartáveis foram removidos e todos os checks passaram em 107,63 s. O primeiro ensaio parcial de UI não é contabilizado como sucesso; a sessão API foi encerrada antes do ensaio de browser subsequente, mantendo as asserções. SHA256 do recibo real `4bdd8324527799f00666646a566b5f618f05443b84a80eda11e41ca293c44d45`; manifesto do build `ec53dd38f703611775ddc941c9bb9a743f6bbf0692e914f523d452413cf37a84`. Ver também o [histórico do candidato](SQL-GUID-INDEX-CANDIDATE.md). A regressão integrada e CI ainda são etapas necessárias para merge; não representa prova de outras variantes GUID, nem remove a exigência de backup e janela exclusiva.

<a id="postgresql--primary-key-lógica-independente-candidato-em-validação"></a>

### PostgreSQL — PRIMARY KEY lógica independente (validado)

Modo isolado validado `BLUEGATE_PG_PRIMARY_AUTO_ONLY=1`: duas bases descartáveis PG17 e Chromium; confirma WAL não lógico, revisão/download exatos, owner legítimo distinto, criação atómica de constraint e btree interno, flags nativas, dados/origem/heap e objetos não selecionados preservados. O catálogo mantém `relreplident=d` e `indisreplident=false`; o índice primário passa a ser a identidade efetiva DEFAULT. A fixture inclui duplicados/rollback, revisão consumida, nova revisão após reparação explícita do fixture, drift de origem/destino, publicação, lock de tabela, nulabilidade, namespace, tipo, índice adicional e PK deferrable recusados. Testes unitários preparam casos sem evidência de WAL não lógico e de ausência de publicações; ambas são condições necessárias, sem alteração de configuração. Não executar em bases reais. O modo passou 161 verificações e integra a regressão final. [Validação integral F1](#validação-integral-f1).

<a id="sql-server--índice-unique-autónomo-composto-candidato-em-validação"></a>

### SQL Server — índice UNIQUE autónomo composto (validado)

Modo isolado validado `BLUEGATE_SQL_UNIQUE_COMPOSITE_ONLY=1`: duas bases descartáveis SQL Server 2022 e Chromium. Seleção de um único índice, revisão/download exatos (incluindo ordem `[code] ASC, [id] ASC` distinta da ordem física e aviso de unicidade do tuplo), `IGNORE_DUP_KEY=OFF`, writer legítimo, bloqueio exclusivo, flags, ordinais e nulabilidade nativos, heap e dados/origem/não selecionados preservados. Repetições individuais válidas; duplicado do tuplo existente deve provocar SQL1505 e rollback, revisão consumida e nova revisão após reparação explícita do fixture. Recusa de duplicado futuro, drift da ordem de origem ou nulabilidade de destino, writer ilegítimo, ACL, trigger DDL e lock. Chaves nullable/mais de duas/DESC/INCLUDE/filtro/constraints/índice extra ou outros tipos mantêm-se fora do recorte. O gate integral anterior mantém os casos de identidade física e nullable simples. Não executar em bases reais. O modo passou 223 verificações e integra a regressão final. [Validação integral F1](#validação-integral-f1).

## Validação integral F1

Validação de bancada, não uma certificação de produção. Produto `ceefda21bbf621186d55471272ce26e35b69602d` (árvore `780005001e6622ffe0da840c73d9adcd6678cbc5`), fixtures finais `b8726e403b401fd38278e21cafbacc835e70bac1` (árvore `ec0efa9e0bd3f3f267b15e4d312b086f804ecfe4`). A diferença entre as duas revisões é exclusivamente uma expressão de comparação de catálogo na fixture SQL Server (normalização de collation, mesmas asserções). Imagem Linux-x64 congelada do produto `sha256:7d18812a2d109061f06590ed99b62cdbfa7a3414dfef97796e53ada1efcf5fa8`. .NET 10 Release, zero avisos/erros; **853/853 testes unitários**, **2.144 verificações focadas aprovadas** e **7.083/7.083 verificações reais em 28 modalidades obrigatórias**, numa única regressão integral final (3.602,997 s, dois executores). PostgreSQL 17 e SQL Server 2022, bases descartáveis próprias e Chromium. CI e integração são etapas distintas, não inferidas deste resultado.

| Modo focado / recorte | Verificações |
|---|---:|
| SCHEMA_AUTO — schema vazio independente, incluindo dbo-owned de seleção única | 244 |
| SQL_RELAXATION — relaxar/apertar NOT NULL int/bigint | 286 |
| PG_PRIMARY_AUTO — PK lógica int4 NOT NULL, WAL não lógico e sem publicação | 161 |
| SQL_UNIQUE_COMPOSITE — duas chaves int NOT NULL ASC ordenadas | 223 |
| PG_UNIQUE_INDEX_AUTO — incluindo UUID NOT NULL ASC padrão | 648 |
| SQL_UNIQUE_INDEX — incluindo smallint/bigint NOT NULL ASC e int/smallint/bigint NOT NULL DESC | 582 |
| **Total focado** | **2.144** |

Os totais por modo incluem regressões anteriores do mesmo modo, não são contagens de funcionalidades novas. O ensaio integral contém os seis modos e as restantes modalidades anteriores, incluindo as duas de identidade DML. Foram verificadas 88 reservas de porta distintas, 60 grupos de relay e a remoção de 38 volumes anónimos próprios do laboratório, sem recursos do ensaio restantes. Os recibos e hashes do source pair, aplicação congelada, harness e resultados foram confrontados; SHA-256 do resumo integral: `a8208af260a83225f214ecffead011716de4837524164f487489067363f96f70`. Os primeiros três modos focados foram aprovados antes da correção isolada da fixture; os três restantes foram aprovados posteriormente. O ensaio integral final usou a fixture corrigida, sem mudança do produto. O insucesso da fixture anterior não é contado como aprovado.

**Limites:** o modo de identidade SQL Server preservou explicitamente o resultado falso do marcador estrito de observação pós-commit; não há prova estrita desse intercalar. Mantêm-se as limitações de identidade DML, observação DDL, dependências e concorrência descritas em [validação DML](dml-relation-identity-validation.md), [validação DDL](DDL-TRIGGER-OBSERVATION-VALIDATION.md) e [segurança](SECURITY.md). As guardas são defesa em profundidade, não substituem manutenção exclusiva, backup/restauro comprovado, revisão e writer legítimo distinto. Não repetir resultado de commit desconhecido. A seleção múltipla dbo-owned permanece manual: o rollback nativo da recusa de uma escrita não prova reversão de uma primeira mutação já efetuada num grupo dbo-owned. Nenhum direito é concedido pelo produto. Os restantes recortes da [matriz](CAPABILITY-MATRIX.md) e [roadmap](ROADMAP.md) que ainda não estão integralmente comprovados permanecem lacunas.

### Apply confirmation guidance (offline browser)

Run `BLUEGATE_CHROME_EXECUTABLE=chromium node tests/browser-harness/apply-requirements.cjs` with an installed Chromium-compatible browser. The fixture loads the actual UI with synthetic API responses. It checks pending confirmation explanations, command inspection, expiry, server rejection, DDL versus data-specific requirements and that credentials are not echoed. No database or application request is sent. The existing Apply eligibility predicate and server-side validation are unchanged.

## PostgreSQL — alterar e remover DEFAULT existente

Ensaio opt-in local e descartável: `BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_DEFAULT_NORMAL_APPLY_ONLY=1 DB_SECURITY_DOTNET=/path/to/dotnet python3 -B -u tests/security/pg_default_normal_apply_ordinary.py`. Requer build Release, imagem PostgreSQL 17 fixada localmente, Docker local sem outros contentores ativos e espaço/memória adequados. Nunca usar bases reais. O ensaio cria os próprios pares e perfis ordinários de teste, valida backup restaurado, seleção independente, revisão SQL e digest da proteção, confirma aplicação via API normal, recompara, verifica uso único da revisão, futuras omissões e preservação de dados, histórico, catálogo, identidade e ACL. O ensaio focado anterior à regressão do candidato final passou 23/23 por operação; a seleção com dependências não qualificadas foi recusada. SQL nativo rollback-only e verificação do escritor foram ensaiados separadamente. [Recorte e limites](CAPABILITY-RESTRICTIONS.md#alterar-e-remover-default-postgresql).


## PostgreSQL ADD DEFAULT qualificado

Ensaio sintético PostgreSQL 17.12: 24/24 verificações da API normal no recorte `int4 NOT NULL DEFAULT 7` após coluna `int4 NOT NULL` isolada. Antes do Apply: cópia restaurada, revisão exata, rejeição de outra seleção ou de falta de confirmação do efeito. Após: commit, revisão consumida, nova comparação igual, dados antigos/identidade/ACL/roles/objetos não selecionados preservados, inserção omitida verificada por rollback, backup intacto, inventário Docker inalterado. A nova coluna recebe a versão interna de atributo do motor (numérica `pg_attver`); não se exige o mesmo valor físico entre bases independentes e não se ignora nenhuma alteração aos atributos anteriores. Qualificação deste caso, não da família inteira. A regressão integral e CI do candidato final continuam necessárias.


## Schema composto SQL Server qualificado

SQL Server 2022, 73/73 provas reais em dois pares descartáveis: backup com checksum restaurado, owner dbo não administrador, sete comandos em transação, revisão e identidade válidas, rejeição de writer não-owner antes do despacho, commit/revisão consumida/recomparação dos 13 componentes, novas tabelas vazias, origem e dados/ACL/principais e objetos anteriores preservados. Uma colisão tardia de namespace foi rejeitada sem alteração da colisão ou de dados. Inventário Docker igual, backup restaurado intocado. Não certifica todas as combinações/concorrência. O candidato combinado requer regressão integral e CI.

## Tabela composta PostgreSQL qualificada

PostgreSQL 17.12 duas variantes (ALWAYS e BY DEFAULT) do [recorte](CAPABILITY-RESTRICTIONS.md#criar-tabela-composta-postgresql), 32/32 verificações independentes e 18/18 do percurso Web. Ambos os commits concluídos, revisão consumida/recomparação igual, novas tabelas vazias e sequência ainda não chamada. Origem com alocador já avançado, grafo/ACL/roles e dados não selecionados preservados, backup restaurado verificado, inventário igual. Não certifica outros recortes.


## Comparação mista PostgreSQL: preservação da revisão independente

O cenário sintético contém um schema ordinário novo de uma heap e uma tabela composta independente num schema já existente. 37/37 verificações reais: mantém a revisão exata da primeira operação, a seleção prematura da composta não produz plano de execução, Apply legítimo da primeira operação e revisão consumida, nova comparação com primeira operação igual e tabela composta elegível para revisão tipada. Origem, alocador avançado e metadados não selecionados, proprietários, ACL, sentinela e backup restaurado permanecem intactos. Os dois vínculos proprietários esperados no `pg_shdepend` são validados explicitamente; todos os restantes vínculos são comparados sem alteração. Reproduzir com o build Release exato, `BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_MIXED_SCHEMA_COMPOUND_ONLY=1 DB_SECURITY_MIXED_SRC_TREE=$(git rev-parse HEAD:src) python3 -B -u tests/security/pg_mixed_schema_compound_ordinary.py` e os pré-requisitos do laboratório.


## Regressão integrada — três recortes F1 de DDL composto

A árvore de produto `e606ce75027e905d18b39329624b00391db74284` passou build Release sem erros/avisos, 1.325 testes unitários, 70 testes focados e 16 ensaios offline de interface. A regressão funcional ordinária completa passou 79/79 casos e 2.245/2.245 verificações reais (quatro executores protegidos; origem do código, build e inventário Docker inalterados). Ensaios adicionais no mesmo código: ADD DEFAULT 24/24; tabela composta PostgreSQL 32/32 de bancada e 18/18 do percurso Web; schema composto SQL Server 73/73; comparação mista 37/37; controlo SET/DROP PostgreSQL 46/46, total de 230 verificações específicas. A qualificação é do âmbito documentado, não prova universal de acesso, concorrência ou equivalência física mantida.

Recibos locais de prova (SHA-256, sem credenciais, caminhos ou dados):
- ordinary: `f40a0b473b1887702f5118ecb72c84203c2567a89c0c36ab99ba5c463db0923c`
- add: `fd92baa7205e04d011e7126b0df5a002bc345ad42eb2f7ada6ddf35d17652977`
- compound: `e370397be527434bbb042266dec211a224e0dde05a2835442edbd8be7529fde7`
- schema: `b05142bc2b16853d62caf43f11e30dc84f5c2c40ec774167130f09408726303d`
- set_drop: `ab7441bc348578dfb37d2b082a53919b046bb197908d9d4845dd67209887d991`
- mixed: `4412b63102070721f298f6167e7e6b2ee630fd9abbf9dab21315aee82d93efea`

## Validação final F1: clustering nativo PostgreSQL

Candidato congelado `e204acf`, árvore `src` `9ebf2fd645f0c86b1ffb0a2bce9dda84038ade0e`. Build Release sem warnings/erros, 1.436 testes unitários (Core 79, Data 163, SQL Server 660, PostgreSQL 534), 26 controlos lógicos focados, 70 anteriores, 29 verificações Python e 111 da interface Chromium com respostas sintéticas, além dos controlos anteriores de interface.

| Ensaio real na árvore exata | Resultado | SHA256 do recibo |
|---|---:|---|
| Regressão ordinária SQL Server/PostgreSQL (4 executores, 79 cenários) | 2.245/2.245 | `d8c328fc61d1f68a74eddef965caf65c3d051193b4c7ef57c7f352f26d885737` |
| Aplicação Web de PK/UNIQUE preexistentes (preferência e reescrita) | 106/106 | `a598ce2e6c6d9af7184133fadd0c64cb0ceed520bee130c413c71cf00eab9f43` |
| Aplicação Web de PK/UNIQUE ausentes (criação lógica, preferência e reescrita distintas) | 140/140 | `cf1d267c6e39d6a02a1d9682a76924122e4f00a93f0a7ca1df0cf8ccf669b8f8` |

**Total: 2.491/2.491 verificações reais.** As três execuções verificaram inventário Docker, código e build intactos. Provas adicionais nativas anteriores à integração: 67/67 semântica de motor, 66/66 escritor físico tipado, 34/34 e 40/40 escritor lógico rollback e commit. [Âmbito e limitações](POSTGRESQL-CLUSTER-PREFERENCE.md), [seletores e instruções](F1-PG-CLUSTER-NORMAL-WEB-FIXTURE.md). A regressão é funcional ordinária, com ensaios específicos de segurança/rollback e rejeição de revisão desatualizada; não certifica adversariedade global ou perda física de confirmação durante commit. Não é uma publicação de imagem ou prova de ordenação física mantida no PostgreSQL.

## F1-01 Grupos ordinários de schema

Os seguintes ensaios dedicados são evidência de variantes representativas, em motores reais descartáveis e cópias restauradas independentes. As provas foram realizadas em candidatos sucessivos, não são contagem de uma única regressão nem prova exaustiva.

| Percurso | Verificações reais aprovadas | Âmbito |
|---|---:|---|
| Referências nativas independentes (SQL Server e PostgreSQL) | 107 | Grafos 1–4 tabelas, constraints/FKs, rollback e inventário. |
| SQL Server variável, executor nativo + wrapper de restauro | 60 + 47 | Owner não-dbo, schema novo ou equivalente com novos membros. |
| SQL Server Web normal | 350 | Sete cenários positivos (1/2/3 independentes, 2/4 relacionadas, 2/4 com pai existente), colisão tardia e recomparação. |
| SQL Server FK composta | 45 + 7 diretas | Web normal; ordem de chave dupla ASC/DESC e referência; rollback; rejeição nativa da referência invertida. |
| PostgreSQL schema novo Web | 169 + 32 | Duas/três independentes, duas/quatro relacionadas, colisão tardia. |
| PostgreSQL schema existente vazio Web | 184 | Duas/três heaps e colisões, owner sem CREATE na base. |
| PostgreSQL pai existente + prova de backup | 34 nativas + 150 Web | PK e UNIQUE, duas/quatro tabelas, restore de catálogo igual mas dados divergentes rejeitado antes de escrita, commit/rollback e colisão. |

Todos os percursos com commit verificaram recompare, novos objetos vazios, origem, dados anteriores e objetos não selecionados preservados. Os ensaios confirmaram inventário Docker intacto e rejeição de reutilização da revisão. Os oracles independentes SQL Server distinguem exclusivamente o avanço de `modify_date` por FK inbound legítima; preservam a restante identidade, metadados, ACL e dados. O grupo PostgreSQL populado lê o pai no destino e restore em transação só de leitura na revisão; revalida o testemunho do destino sob lock e da restauração imediatamente antes de executar. O requisito de manutenção exclusiva prevalece; não é certificação de toda a cópia restaurada.

Seletores dedicados (cada um exige `BLUEGATE_LAB_TERMS_ACCEPTED=1`, build Release exato, Docker local sem workloads alheios, bases descartáveis e recursos conforme documentado; não combinar seletores):

- `BLUEGATE_SCHEMA_VARIABLE_NORMAL_APPLY_ONLY=1` com `tests/security/schema_variable_normal_apply.py --engine SqlServer|PostgreSql --candidate <checkout> --src <árvore-src-exata> --schema <caso>` (repetir opções de schema conforme a fixture; sem alternativa por Apply genérico).
- `BLUEGATE_PG_EXISTING_SCHEMA_NORMAL_APPLY_ONLY=1` com `tests/security/pg_existing_schema_normal_apply.py` para schema existente.
- `BLUEGATE_SQL_COMPOSITE_SCHEMA_NORMAL_APPLY_ONLY=1` com `tests/security/sql_schema_composite_normal_apply.py` para FK composta.

Rever os limites por operação na [matriz de restrições](CAPABILITY-RESTRICTIONS.md). A regressão integral e o CI do candidato final são condições de integração separadas. A árvore de produto `83d9b1b41a499f360f2244ef92c67c27c355dda4` passou build Release locked sem erros/avisos, **1.615 testes unitários/servidor**, **335 verificações focadas**, **66 testes Python offline** e **96 verificações de browser offline** mais os controlos JavaScript. No mesmo produto houve **216/216 verificações reais adicionais** de compatibilidade da revisão SQL Server existente, PostgreSQL novo e schema PostgreSQL vazio existente, além do ensaio populado de 150 verificações acima.

A regressão ordinária integral do candidato passou **79/79 casos, 2.245/2.245 verificações**, com quatro executores e inventário Docker, código e build inalterados. O manifesto de staging vinculou o commit de produto `ea2d8a4c5a47413e6f06f99b3b4dee5871b4cc60` à árvore de produto acima; a cópia test-only adicionou apenas as fixtures da allowlist anterior. SHA-256 do recibo: `e543666286e913109002f8c10ea9dfb4fdcb1b78654e8c9de70532d365ba9898`. Alterações documentais posteriores não alteram essa árvore. A cobertura não é certificação de todas as permutações possíveis ou de segurança universal; CI e integração são etapas distintas.

## F1-02 Tabelas ordinárias compostas e IDENTITY

A qualificação focada de duas colunas passou **230/230 SQL Server** e **176/176 PostgreSQL + 38/38 de colisão** pelo percurso normal Web, na árvore de produto `650e41c01cd0eb333796944a8263ff48e00faf66`. O ensaio de composição variável SQL Server (3 e 5 colunas) passou **24 verificações do harness + 12 do driver nativo** na árvore `590cb16c07c719a2e8fb16d982cfeb81bbc3ffc6`; é evidência distinta da aplicação normal. O ensaio de composição variável PostgreSQL (3 e 5 colunas, ordinais IDENTITY distintos) passou **43 verificações do harness + 16 do driver nativo** na árvore `86fc3c9f5406ae95f678d205ec43bf40b2ebcd4e`. Total de **95 verificações qualificativas nativas**. A aplicação normal da composição variável passou **89/89 SQL Server** na árvore `692ec63dc27a8ec8f2ae59860f38bccd186d761c` (dois commits/recomparação, constraints nativas e colisão tardia) e **107/107 PostgreSQL** na árvore `a28b82f3e245e94b397c401f76efdbf44d9214f5` (dois commits/recomparação, constraints nativas e recusa de writer indevido). O controlo PostgreSQL de colisão tardia Web passou **44/44** na mesma árvore de produto, em tabela de cinco colunas. Total de **240 verificações Web da composição variável**. A [ficha F1-02](F1-ORDINARY-TABLE-COMPOSITION.md) contém as restrições dos modelos e os hashes dos recibos.

Seletores dedicados (um de cada vez, `BLUEGATE_LAB_TERMS_ACCEPTED=1`, build Release e árvore `src` exatos, recursos e inventário Docker conforme os guardas de cada harness; apenas bases descartáveis):

- SQL Server duas colunas: `BLUEGATE_SQL_COMPOUND_IDENTITY_WEB_ONLY=1`, `tests/security/sql_compound_identity_normal_web.py --mode admitted --candidate <checkout> --src <árvore-src-exata>`.
- PostgreSQL duas colunas: `BLUEGATE_PG_PARAMETERIZED_COMPOUND_WEB_ONLY=1`, `tests/security/pg_parameterized_compound_normal_web.py --mode admitted --candidate <checkout> --src <árvore-src-exata> --case bg_id_pgsmall --case bg_id_pgint --case bg_id_pgbigneg --case bg_id_pgbigpos`. Controlo de colisão separado: `--mode collision --case bg_id_pgint` com o mesmo seletor.
- SQL Server variável: `BLUEGATE_SQL_VARIABLE_TABLE_NATIVE_ONLY=1`, `tests/security/sql_variable_table_normal_web.py --mode native-driver --candidate <checkout> --src <árvore-src-exata>`. O seletor `BLUEGATE_SQL_VARIABLE_TABLE_WEB_ONLY=1` com `--mode admitted` reproduz a prova normal Web do candidato qualificado. São duas provas distintas.
- PostgreSQL variável: `BLUEGATE_PG_VARIABLE_COMPOUND_TABLE_NATIVE_ONLY=1`, `tests/security/pg_ordinary_table_variable_web.py --mode native --candidate <checkout> --src <árvore-src-exata> --case bg_id_pgvar3 --case bg_id_pgvar5`. O seletor `BLUEGATE_PG_ORDINARY_TABLE_VARIABLE_WEB_ONLY=1` com `--mode admitted` reproduz a prova normal Web do candidato qualificado com os mesmos casos; o controlo de colisão separado usa `--mode collision --case bg_id_pgvar5`.

Os seletores dos drivers nativos fechados reproduzem as árvores históricas de qualificação identificadas nos recibos, com as gates ainda fechadas; não são instruções para alterar gates no produto atual. A aplicação Web normal é a prova no candidato admitido.

A árvore final de produto `a28b82f3e245e94b397c401f76efdbf44d9214f5` passou build Release locked sem avisos nem erros, **1.880 testes unitários/servidor**, **141 verificações focadas** e **95 testes Python offline**. A regressão funcional ordinária integral do candidato passou **79/79 casos, 2.245/2.245 verificações**, com quatro executores, código, build e inventário Docker inalterados. O manifesto da cópia test-only vincula o commit `6c1b251439d5fed40fc575055736084f0864b22c` à árvore de produto acima; SHA-256 do recibo: `6fcc1c05331c5358bb197342665dbf0dc7acdb98b2988a0588ab44e1ed8d2e23`. A regressão é funcional ordinária, com ensaios específicos de segurança/rollback separados, e não certificação universal de segurança ou concorrência. CI obrigatório antes da integração.

Controlos finais de compatibilidade na mesma árvore: **161/161** verificações adicionais (PostgreSQL comparação mista schema composto e revisão IDENTITY anterior 37/37, SQL Server schema existente com pai relacionado 66/66, PostgreSQL schema novo relacionado 58/58). Os três laboratórios preservaram origem, restore, objetos não selecionados, recusa de writer indevido, revisão consumida e recomparação conforme âmbito. Recibos SHA-256: `d43cb86bfb561cb1601efe69dfdbc6c36553c8ec1eabf7f6c6e476c9aeb64e01`, `b5371b7533116dce1948d82dfb3a940eab4405b3034582c868359ee7c65a8528`, `f9993fc73b92efa8b4dceac80e544bcee2889782fe42557682b5695ef0bf1c4b`.


## F1-03 Operações sobre colunas (candidato local)

**Estado:** provas reais de recortes específicos, realizadas em árvores de produto distintas, em bases sintéticas descartáveis. Não são uma regressão integrada do candidato final, uma PR integrada ou resultado de CI. As [provas por operação](F1-03-COLUMN-OPERATIONS-EVIDENCE.md) registam os commits/árvores, hashes SHA-256, tentativas recusadas e resultados completos ou parciais. A [matriz](CAPABILITY-MATRIX.md) e as [restrições](CAPABILITY-RESTRICTIONS.md) só alargam os recortes condicionais com percurso normal Web demonstrado; não confundir uma referência nativa ou driver fechado com Apply nem somar verificações de candidatos distintos como uma única regressão.

| Operação | SQL Server 2022 — aplicação Web | PostgreSQL 17 — aplicação Web |
|---|---|---|
| ADD nullable sem DEFAULT, ordem exata e famílias adicionais | 161, mais 105 + 97 verificações em recortes distintos | 92 + 63, mais 102 + 86 verificações em recortes distintos |
| ADD NOT NULL sem DEFAULT a destino vazio | 103/103 recorte finito; extensão finita adicional 132/132; triplo MAX 48/48 (22/22 referência, 29/29 nativas) | 168/168 + 164/164 no sufixo adicional (86/86 nativas) |
| Alargamentos nativos comprovados | 319/319; dez recortes + controlo legado; quatro pares inteiros adicionais 132/132 (75/75 nativas) | Oito commits observados antes de erro da fixture no controlo legado; controlos legado 45/45 e concorrência 37/37; recortes integer→bigint 41/41 e smallint→bigint direto/numeric de mesma escala 67/67 |
| ADD DEFAULT literal inteiro/assinado e outras famílias ordinárias | 12 cenários inteiros comprovados em duas execuções (primeira parcial); adicional real/float/money/smallmoney/datetime/smalldatetime/MAX, 651/651 Web, 478/478 nativas; coorte finita individual 1284/1284 Web, 43 casos nativos (36 positivos, sete recusas); multi finito 228/228 Web, 135/135 nativas; misto não-MAX 198/198 Web, 96/96 nativas; misto MAX específico 191/191 Web, 34/34 nativas, 32/32 referência | ADD obrigatório int4 assinado/zero 49/49; sufixos amplo nullable/NOT NULL 113/113; escalares adicionais 113/113 Web, 62/62 nativas; extensão singleton int2/int8/varchar ilimitado 216/216 Web, 138/138 nativas; coerções limitadas char(4)/varchar(12) 115/115 Web, 71/71 nativas; misto 263/263 Web, 138/138 nativas |
| Alterar DEFAULT em coluna existente (efeito futuro) | Recortes nomeados inteiros assinado/zero nos 12 cenários acima | text nullable 54/54; outros casos não implicitamente admitidos |
| Nulabilidade direta sem preenchimento | Recortes iniciais (três commits + recusa isolada); 845/845 Web em cinco lotes, 34 commits, incluindo duas heaps vazias via legado; 32 casos nativos positivos; seis escalares 375/375 (207/207 nativas); MAX direto 238/238 (153/153 nativas) | Básico 113/113, 104/104 nativas; amplo 411/411, 468/468 nativas; adicional 297/297 Web, 324/324 nativas; restantes declarações 297/297 Web, 324/324 nativas |
| Preencher exclusivamente NULL com DEFAULT existente e impor NOT NULL | Inteiros 158/158; demais famílias finitas admitidas 312/312 Web, 217/217 nativas; escalares adicionais/MAX 393/393 Web, 304/304 nativas; restantes finitos 282/282 Web, 218/218 nativas | Básico 88/88, amplo 244/244; extra 138/138 Web, 124/124 nativas; extensão singleton 127/127 Web, 102/102 nativas; char(4)/varchar(12) com coerções limitadas 103/103 Web, 70/70 nativas |

Os testes validam conforme o recorte a seleção (ordinais, nenhuma dependência indevida), revisão/hash, consentimento específico do efeito histórico ou de reescrita, credenciais distintas legítimas, backup/restauro, lock/transação, commit e recomparação, reciclagem de revisão recusada, preservação do testemunho integral de valores e metadados, dos objetos não selecionados, ACL, origem e restauro. Os negativos e falhas registados nos recibos não foram reinterpretados como sucesso. Os limites de linhas, bytes, tipos, collation, ordinais, dependências, ACL e efeitos físicos variam por percurso; consultar as restrições. Não se alteram permissões para desbloquear uma operação. A estabilidade de identificadores físicos não prova ausência de reescrita. Em SQL Server, a prova de preenchimento assinado/finito protege as transições limitadas das estatísticas automáticas da coluna selecionada; não usa instruções CREATE/DROP estatísticas. Em PostgreSQL, as provas de alteração de nulabilidade e preenchimento distinguem `pg_attver`/`attoptions` estáveis da mudança efetiva de `xmin`/`ctid` do atributo selecionado.

### Referência nativa do efeito físico MAX SQL Server (não qualificação)

No candidato `57d1200004b7fd858a4e611831f03e263caa7e80`, árvore `671402046bd505daa2e9d9862ab21a21b5fccdb9`, três referências independentes de motor (varchar(max), nvarchar(max), varbinary(max)) completaram 42 verificações cada, incluindo rollback e commit de referência, com inventário e build intactos. Recibos SHA-256: `041b66e676056bb18ddfeff138adf21a170aedb84017e9f3d099ccb6ef14f3ce`, `3f871ae8347c2ea9fd843e5b69ec3e8a11613eb137f188a1d147125e608c6113`, `8baa793c2f70ecca849b8aa45b6f5f454e392600789e0d53368e38ecfd2ab9d4`. Cada referência marca `referenceComplete:true` e `qualificationPassed:false`: observaram a adição de uma única unidade ROW_OVERFLOW_DATA, sem substituir a unidade LOB ou perder as alocações anteriores verificadas. Não houve qualificação do executor/Apply Web por estas referências. A primeira tentativa distinta, `8a1b1de03e37bd57efecdaefadf83076c6ab6249`, recibo `b776022028a1b718b7edadea4bc4b47b1eefef8283f0314db312ab05e21475e9`, terminou com `AssertionError`, referência incompleta; não conta como passagem. O percurso MAX requer tratamento e consentimento explícitos do efeito físico, e recebeu depois provas separadas do executor e Apply normal (304/304 nativas e 393/393 Web para preenchimento adicional; 153/153 e 238/238 para MAX direto). Não são prova de ADD obrigatório sem DEFAULT com MAX (triplo ordenado recebeu prova própria) ou de composição mista. Consultar os recibos por operação na página de evidência. O laboratório independente `tests/security/sql_additional_max_fill_layout_reference.py` é reference-only, não teste de Apply.

### Efeito histórico explícito, composição e limites pendentes

SQL ADD nullable ordinário preserva NULL nas linhas antigas e tem DEFAULT futuro; WITH VALUES é alternativa separada e explicitamente escolhida, com 160/160 nativas e 332/332 Web (sete commits, quatro negativas) no recorte individual finito. PG ADD nullable DEFAULT ordinário dá o valor histórico lógico; preservar NULL via ADD sem DEFAULT seguido de SET DEFAULT atómicos é alternativa separada, 175/175 nativas e 308/308 Web (quatro commits, duas negativas), leitor read-only não proprietário com pertença preexistente e validada a pg_read_all_data, sem alterar privilégios. A escolha é vinculada antes de preview, não deduzida da definição nem trocada em Apply. NOT NULL DEFAULT tem confirmação histórica própria; NOT NULL sem DEFAULT exige prova zero sob lock. A coorte SQL finita recusa especificamente ADD obrigatório VARCHAR com espaço final: na referência os bytes históricos perderam 0x20, pelo que a execução não normaliza a diferença.

Provas singleton não qualificam composição. SQL sufixo finito 228/228 Web e misto não-MAX 198/198 têm provas próprias; PG misto 263/263 Web e coerções limitadas char(4)/varchar(12) 115/115 ADD, 103/103 fill, também. SQL ADD obrigatório sem DEFAULT adicional finito (132/132) e triplo MAX (48/48) têm qualificações separadas. A composição SQL mista MAX específica tem prova independente corrigida 32/32 em `3bc1304`, recibo `7b6a3334cf004f187944a3ebd9eba69907f7cec71719ec6cbbfc3ced3fccc37f`: bytes >8000 completos, novo LOB e ROW_OVERFLOW, IN_ROW/heap/partição/filegroup preservados, igualdade de ACL/estatísticas/objetos alheios, rollback e commit independente. A leitura corrigida não induziu as estatísticas da primeira tentativa; sem exceções à verificação. O executor nativo tipado do recorte exato passou depois 34/34 (27 laboratório + 7 driver) em `0ed2f11aaedc635b1a74434ebb8911c8203500b4`, src `59e9d6205ecfab9b2a5db9d3f208a23e600ce481`, recibo `be8a289d9c7a1bcaabc44bdc664b47393760a30194c636059e93057c001f1ae6`. Revisão, consentimento e lock, rollback, commit/recompare, leitura independente dos novos IDs e dados completos, preservação de ACL/estatísticas e origem/restauro/build/inventário. O Apply Web normal no candidato `719624d87f90f8b3de715d07befb1f7c69b15552`, src `0e9a97f9457a8324802181bba2b74726ab83d3d4`, passou 191/191: 68 no commit de cinco colunas, 36 na recusa de origem pequena, 58 na rejeição de alteração concorrente real (zero alterações Bluegate, linha legítima preservada), 29 na recusa de lacuna. Recibos SHA-256 `3d56ae41abcedfb395897cd0be742a522e734847527620c53d7752e0ba2b043e`, `07165914ec9f40ed10eafffade9f5a27e38409c928b887bb7b911de4b1069eb2`, `103999b812b701dbf4ceef6a9c61668836a2d177d1fd17d18ce15e06785aac32`, `f8c52648be5fc6286689b3d4bdf897da335b60600dde100589de92401666f25f`. Apenas grupo de cinco colunas e literais/collations do recorte ligado à referência, com testemunho completo dos bytes grandes e confirmação física própria; outros efeitos físicos/tipos, TOAST novo nos percursos mistos/alternativos, grupos WITH VALUES, outros perfis de leitor, collation, typmods, dependências e expressões não comprovados ficam fora. Os ensaios de cada candidato não equivalem à regressão integral. [Evidência por operação](F1-03-COLUMN-OPERATIONS-EVIDENCE.md).

### Regressão final e CI

Antes da PR: congelar a árvore completa candidata, build Release com restore locked, todas as suites offline da CI (incluindo `python3 -B tests/security/run_f103_offline.py`), regressão funcional ordinária de 79 cenários/2.245 verificações e os controlos de compatibilidade F1-02 (161 verificações) na mesma árvore, preservando fonte/build e inventário. Documentar os recibos reais do candidato final e os percursos novos admitidos; não reutilizar as contagens anteriores como resultado do final. O runner ordinário é o único que coordena quatro executores dentro do seu laboratório protegido, os demais seletores exigem Docker local sem workloads concorrentes e são executados separadamente. CI no GitHub (build-and-tests) e CI pós-merge são condições distintas. Não publicar artefactos, credenciais, logs de bases ou imagens.
