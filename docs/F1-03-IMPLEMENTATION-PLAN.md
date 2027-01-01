# F1-03 — Tipos nativos e operações sobre colunas

Plano de implementação (não é declaração de suporte). Base de análise: candidato F1-02 `6c1b251` / árvore de produto `a28b82f3e245e94b397c401f76efdbf44d9214f5`. F1-02 está em regressão final; esta preparação não altera o candidato nem a main. Objetivo: implementar as funcionalidades da matriz em operações ordinárias dos dois motores, com equivalência semântica e dados preservados; não apenas mudar a cor das células.

## Prioridade e paralelização

| Frente | Trabalho independente | Dependências de integração | Critério de entrega |
|---|---|---|---|
| A — 03.1 | Modelo de tipo nativo e codec de valores, por motor | Contrato Core comum | Limites por família e operação, metadados nativos e testes de domínio |
| B — 03.2 | ADD nullable, SQL Server e PostgreSQL em worktrees distintas | A (primeiros tipos podem usar descrição nativa já existente) | Adição de sufixo ordenado, várias colunas, preservação de dados/objetos |
| C — 03.3 | ADD nullable com DEFAULT e ADD NOT NULL, efeito histórico e futuro | A, literais F1-04 em paralelo | Consentimento explícito quando há preenchimento, aplicação atómica e recompare |
| D — 03.4 | Widening, uma frente por motor | A e codec de valores | Transições nativas comprovadamente sem perda, avisos de reescrita e dados iguais |
| E — 03.5 | NULL ↔ NOT NULL, ACL legítimas, preenchimento do DEFAULT | A, C; dependências incidentes F1-05 | ALTER direto e preenchimento separados; F1-06 para reconstrução |
| F — 03.6 | Fixtures partilhadas, provas nativas e Web | Interfaces de A–E à medida que chegam | Evidência funcional por família/operação, regressão final e CI |

A, B, D e F arrancam em paralelo; C/E preparam contratos, fixtures e literais sem esperar pelo fim de A. Distribuir SQL/PG por worktrees independentes; Work/subagentes quando disponíveis. Só o coordenador integra alterações partilhadas a `SqlServerAdapter`, `PostgreSqlAdapter`, `DdlApply`, modelo Core e seleção/revisão UI. Evitar duplicar trabalho durante CI ou regressão. Primeira entrega com inteiros/bit/bool/GUID/UUID e texto/binário finito; a seguir decimal/numeric e temporais; restantes escalares nativos ordinários e casos de valores longos/singulares por capacidade comprovada. Não bloquear as famílias prontas por causa de uma classe não relacionada. Não inventar limites inferiores aos do motor sem causa técnica demonstrada.

## 03.1 — Contrato de tipos e valores

Adicionar `NativeScalarSpec` (nome indicativo) ao Core, sem substituir de imediato os contratos IDENTITY/chaves inteiras já qualificados. Campos: motor; espécie nativa e identidade do tipo; comprimento/unidade/finito ou MAX; precisão/escala; precisão temporal e semântica de offset/time zone; collation/encoding e identidade nativa; nulabilidade; metadados de restrições/especificidades. Separar **representável** de **criar / ADD nullable / ADD DEFAULT / widening / relaxar / apertar / preencher**. Renderização SQL por tokens tipados de cada motor. Nunca converter texto do catálogo numa instrução SQL arbitrária.

- SQL Server: observar `sys.types`, `system_type_id`, `user_type_id`, `max_length`, precisão, escala e collation. Distinguir tipo built-in de alias/custom, bytes de `varchar`/`varbinary` e unidades UTF-16 de `nvarchar`; distinguir `MAX`, `rowversion`/`timestamp` não temporal, flags especiais. Codec numérico exato, e.g. `SqlDecimal` ou coeficiente inteiro+escala, não limitar ao `decimal` .NET; bytes explícitos, timestamp/offset exato, Unicode e espaços finais.
- PostgreSQL: observar OID do tipo built-in, schema `pg_catalog`, `pg_type` (`typtype`, `typbasetype`, categoria/storage), `pg_attribute` (`atttypid`, `atttypmod`, `attcollation`, `attndims`, `attisdropped`), `format_type`, collation/encoding e provider/versão quando aplicáveis. Não confiar apenas em `format_type`. Representar numeric por coeficiente inteiro+escala, distinguir timestamp com/sem time zone, char padding e bytes; valores especiais (NaN/infinidades, escalas fora dos casos usuais) têm prova específica. Não inferir equivalência entre tipos diferentes.

| Família | SQL Server | PostgreSQL | Provas de tipo/valor |
|---|---|---|---|
| Inteiros | tinyint, smallint, int, bigint | smallint, integer, bigint | extremos, zero, signed, overflow, NULL |
| Lógico/identificador | bit, uniqueidentifier | boolean, uuid | valores válidos, NULL; sem casts implícitos |
| Texto | char/varchar/nchar/nvarchar, finitos e MAX por classe | character/varchar/text | comprimentos/unidades, collation, Unicode suplementar, combinação, espaços finais e padding |
| Binário | binary/varbinary finitos e MAX por classe | bytea | 0x00/0xff, vazio, limites, NULL, bytes exatos |
| Decimal | decimal/numeric, dinheiro por classe própria | numeric/decimal | precisão, escala, extremos, arredondamento/overflow rejeitado, sem perda de representação |
| Temporal | date, time, datetime2, datetimeoffset; datetime/smalldatetime separados | date, time, timestamp/timestamptz; timetz e interval quando qualificados | precisão fracionária, datas bissextas, offset/UTC e semântica nativa |
| Outros escalares ordinários | real/float, money/smallmoney e outros nativos identificados | real/double precision, outros nativos identificados | exatidão do valor nativo, classes especiais e comportamento do motor |

A matriz por operação deve documentar os que realmente funcionam; não significa que todos os tipos têm uma transição de widening ou literal portátil equivalente. Tipos custom/domain/enum/arrays, computed/generated, collation nova, redução ou conversão destrutiva seguem o âmbito próprio (F2), não entram por acidente.

## 03.2 — ADD nullable

Atual: os dois adaptadores têm ADD simples, mas `ExpectedDefinition.IgnoreOrdinal` da operação genérica sobre tabela existente pode esconder posição diferente; SQL Server também não comprova projeção integral do objeto pai e PostgreSQL ordena algumas adições por identificador em vez de ordinal da origem. Corrigir essa lacuna sem inventar ordenação pelo hash.

1. Vínculo tipado de tabela origem/destino, colunas existentes equivalentes, conjunto revisto de colunas novas e ordinais de **sufixo contíguo** (ou prefixo desse sufixo, se o restante ainda não selecionado). Ordenação pela posição da origem, não por nome/hash. Adição no meio ou lacuna não representável por ALTER ADD: assinalar F1-06 e oferecer posteriormente plano distinto de reconstrução, não declarar igual.
2. Reutilizar `SafeColumnDefinition`/`SafeNullableColumnSql` SQL Server e definições de catálogo PG, mas criar planos de ADD de vários membros com comandos fechados e projeção nativa do pai/filhos. Colunas antigas, data/ACL/dependências inalteradas; todas as novas NULL em linhas históricas quando sem DEFAULT.
3. Admitir primeiro tabelas ordinárias com componentes não incidentes (chaves, índices, defaults e checks de outras colunas), depois dependências incidentes elegíveis com F1-05. Excluir efeito indireto que não esteja provado, não remover objetos para fazer passar.
4. Teste por família em tabela vazia/preenchida, várias adições numa transação, ordinal exato e igualdade pós-Apply, conflito tardio e falha do segundo comando rollback integral.

## 03.3 — ADD DEFAULT / NOT NULL

Atual SQL Server: perfis muito específicos de seed bigint, uma nova coluna int/bigint com DEFAULT positivo; PG: journal qualificado com `int4 DEFAULT 7`, tabela de uma coluna. Generalizar modelo sem reutilizar um número literal de exemplo como requisito.

| Operação | Efeito histórico | Efeito futuro |
|---|---|---|
| ADD nullable sem DEFAULT | NULL | Omissão → NULL |
| ADD nullable com DEFAULT, sem preencher | Sem alteração adicional aos valores históricos conforme semântica do motor (SQL Server sem WITH VALUES; PostgreSQL ADD com DEFAULT pode já dar valor lógico histórico; SQL tem modo distinto e PG pode exigir dois comandos para preservar NULL) | Omissão → DEFAULT |
| ADD nullable com preenchimento explícito | Valores históricos recebem literal revisto | Omissão → DEFAULT |
| ADD NOT NULL com DEFAULT | Valores históricos compatíveis recebem literal revisto, se necessário | Omissão → DEFAULT, NULL rejeitado |
| ADD NOT NULL sem DEFAULT | Apenas se tabela realmente vazia sob lock; se preenchida, avisar e exigir operação distinta | Valor obrigatório fornecido |

- SQL Server: reutilizar `SqlServerAddRequiredDefault{Draft,Evidence,Execution}`, `AddNullableDefaultProposal`, `SqlServerRequiredDefaultRows`, associar constraint DEFAULT nomeada e ordem; `WITH VALUES` apenas se é o efeito revisto. Literais inteiros signed/zero/full range primeiro, depois decimal, texto/Unicode, binário, temporal, GUID/bit, com AST F1-04 e escaping por tipo. Várias colunas do mesmo lote e tabela com outras colunas, testemunho da totalidade do multiconjunto anterior; sem copiar dados da origem.
- PostgreSQL: reutilizar `PostgreSqlAddDefault{CatalogWitness,History,ReviewProtection,WriterProtection}`; generalizar `attnum`, `attmissingval`, `atthasmissing`, `pg_attrdef`, associação e dependências. Distinguir ADD com fast-default vs efeito lógico histórico/rewrite nativo e ADD seguido de SET DEFAULT para preservar NULL quando essa for a intenção revista. Não simular precondições por flags de sistema nem alterar catálogo. Não tratar SET DEFAULT em coluna já existente como ADD COLUMN. Capturar `pg_attrdef` e missing value separadamente, decodificar representação nativa e verificar valores lógicos. Demonstrar em laboratório separado que uma reescrita materializa o efeito histórico e que alterar posteriormente o DEFAULT só afeta omissões futuras. Não copiar do lado fonte os metadados históricos do contador/default.
- Revisão: número/efeito dos valores históricos, SQL exato e consentimento explícito se mudam os dados lógicos. Provar antigos valores+novas projeções, omissão futura e rollback de último comando. Não inventar default quando o utilizador não o autorizou. Cobrir limites e efeitos nativos antes de promover cada família.

## 03.4 — Widening sem perda

Reutilizar `SqlServerWideningExport`, `SqlServerFiniteWideningApply`, `SqlServerWideningStatisticsReview` e `PostgreSqlVarcharWideningDraft`; SQL Server já tem receitas de exportação manual mais largas, mas não todas aplicáveis e testemunho de dados incompleto em classes legadas; PG largura limite atual é restrita. Separar regras de transição por domínio e especialidade da prova.

1. Texto variável finito, mesma espécie de tipo, collation e nulabilidade: aumentar comprimento nativo; SQL Server VARCHAR/NVARCHAR, depois VARBINARY. PG VARCHAR e demais transições de texto nativas com semântica igual comprovada, comprimento em caracteres (não bytes). FIXED CHAR/padding e MAX tratados distintamente, não implicitamente.
2. Domínio inteiro aninhado (sem narrowing); decimal/numeric quando tanto capacidade integral como precisão fracionária se mantêm ou aumentam — `p2-s2 >= p1-s1` e `s2 >= s1` na família usual, confirmar escalas atípicas no motor. Não reduzir por conversão implícita.
3. TIME/DATETIME2/DATETIMEOFFSET, timestamp/time PG, precisão maior no mesmo tipo; conferir offset e instante conforme tipo, não converter zona. Testar classes restantes apenas se há widening nativo definido.
4. Tabelas com múltiplas colunas e dependências ordinárias compatíveis por classe. Inspecionar custo e efeito (reescrita ou metadados) no motor; aviso claro se reescrita/lock/log/espaço. Não prometer operação metadata-only quando não provada, nem remover índices/constraints automaticamente. No PostgreSQL distinguir OID lógico de `relfilenode` físico, reescrita autorizada de int2→int4→int8 e os casos de mudança sem rewrite observada.
5. Testemunho de valores integral e sem coerção: NULL, duplicados, bytes/texto/trailing spaces, precisão exata e offset; catálogo, identidades e estatísticas observadas, dados/ACL dos demais objetos. Próprio motor executa ALTER sob transação e precondições; recusar narrowing, collation diferente, escala incompatível ou outro efeito destrutivo. F1-06 se exigir reconstrução distinta.

## 03.5 — NULL ↔ NOT NULL, permissões e preenchimento

Atual: SQL Server int/bigint direto em heap independente; alguns perfis ACL explícitas int; PG int4 e schema/table ACL de leitura, sem coluna ACL; preenchimento existente recorte de literal inteiro não negativo. Ouvir a semântica e permissões reais do motor, não criar restrição artificial por falta de DBA.

- ALTER direto: generalizar às famílias admitidas de A e tabelas de várias colunas. Primeiro componentes não incidentes, depois índices/constraints dependentes compatíveis validados; motor pode impedir relaxar PK. Tighten exige ausência de NULL sob lock, inclusive NULL tardio; se incompatível, rejeitar/rollback, sem preencher em segredo. Relax não escreve valores. Preservar todas as outras propriedades.
- ACL legítimas: utilizar `SqlServerExplicitAclNullability`, `SqlServerNullabilityExport/Apply`, `PostgreSqlNullabilityApply`, `DdlExplicitAcl`; observar proprietário/role/grantor/grantee, classe/coluna/schema, herança/estado de grant e direitos efetivos requeridos; leitor distinto, writer ordinário legitimamente autorizado. Não conceder/revogar permissões e não tratar ausência de visibilidade como autorização. Se uma classe ACL legítima não for representável ainda, documentar o limite e qualificá-la em laboratório, não confundir universalidade com um perfil testado.
- Preenchimento: `DdlSqlFill`, `DdlFill`, contratos de DEFAULT existentes, literal/expression determinística qualificada F1-04; mostrar quantidade e valor revistos, consentimento específico, UPDATE exclusivamente dos NULL e SET NOT NULL no mesmo âmbito transacional. Provar multiconjunto completo, não-NULL e todas as restantes células preservadas. Não confundir com ADD obrigatório. Se ALTER inviável, reconstrução explícita F1-06 com dados, dependências, ACL e troca validada — nunca fallback silencioso.

## 03.6 — Prova e definição de pronto

Reutilizar `tests/security/run.py`, `catalog_p1.py` (referência nativa/manual, não prova de Apply), `catalog_nullability.py`, `pg_nullability_auto.py`, `sql_nullable_varchar_widths_ordinary_native.py`/`...web.py`, `pg_add_default_normal_apply_ordinary.py`, `pg_add_default_writer_rollback.py`, `schema_composition_variable_native.py`, `table_compound_variable_writer_native.py`, `ProductTableLab`, `Api`, `exact_build`. Usar SDK existente e motores reais pinados, bases descartáveis recuperáveis; terceira cópia restaurada independente quando exigida, não só outra DB na mesma instância.

- Testes unitários/focados de tipo, AST, renderização, metadados, domínio/limites e plano; referências nativas em lote; execução tipada com rollback e commit; aplicação normal Web + recomparação real e equivalência, sem habilitar escrita antes da prova nativa do recorte. Capturar SQL revisto e comandos exatos, revisão consumida/replay, leitura pós-operação, ausência de escrita em rejeições.
- Testes representativos por família×operação; fatorizar controlos comuns por classe transacional para não repetir combinações inúteis. Dados vazios e preenchidos, NULL, duplicados, limites/overflow, precisão, Unicode/bytes, valor omitido antigo/futuro, ACL legítima e insuficiente, late drift, colisão e falha do segundo comando. Evidência de identidade física, dados/roles/objetos não selecionados, rollback, restore e inventário Docker.
- Fazer testes focados durante desenvolvimento, combinar lote, uma regressão ordinária integral do candidato final (a atual de 79+ cenários, mais novas provas), CI obrigatório e merge após checks. Sem tocar em produção, publicar imagens ou alterar credenciais de utilizador. A documentação final indica **Sim / Sim, com restrições / Não** e link para motivo concreto, não estado de implementação por cor. Todas as famílias ordinárias e operações F1 previstas têm de ter percurso funcional; o que resta mantém tarefa explícita para F1-04/05/06 e não se fecha por existir um exemplo.
