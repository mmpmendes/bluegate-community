# F1-03 — intenção explícita do efeito histórico na adição nullable com DEFAULT

> **Nota de estado do candidato local:** SQL WITH VALUES individual (332/332 Web) e PG preservar NULL no perfil de leitor preexistente qualificado (308/308 Web). O conteúdo abaixo regista a preparação histórica dos contratos/fixtures antes da qualificação; não é a situação dos gates atualmente admitidos. Consultar [provas e limites](F1-03-COLUMN-OPERATIONS-EVIDENCE.md) e [restrições](CAPABILITY-RESTRICTIONS.md). A regressão integral e a CI continuam pendentes; não há publicação.


## Por que não se pode inferir da comparação

A mesma definição de coluna nullable e a mesma associação named DEFAULT descrevem duas operações físicas/históricas diferentes. A escolha de sincronizar a estrutura do esquema não significa escolher preencher dados históricos. A definição observada da origem não prova qual delas o operador quer executar no destino.

| Motor | Operação | Linhas históricas no destino | Omissões futuras | NULL explícito futuro |
|---|---|---|---|---|
| SQL Server | ADD nullable DEFAULT literal (percurso ordinário) | NULL na nova coluna | literal | NULL |
| SQL Server | ADD nullable DEFAULT literal WITH VALUES (novo recorte fechado) | literal na nova coluna | literal | NULL |
| PostgreSQL | ADD COLUMN nullable DEFAULT literal (percurso ordinário) | literal lógico, incluindo fast-default quando aplicável | literal | NULL |
| PostgreSQL | ADD COLUMN nullable sem DEFAULT, seguido de SET DEFAULT (nova composição) | NULL na nova coluna | literal | NULL |

Nenhuma operação copia os valores da origem, altera as colunas anteriores ou confunde o efeito histórico com ALTER DEFAULT de coluna existente (F1-04) ou preencher NULL existente seguido de SET NOT NULL (outro percurso F1-03). ADD NOT NULL DEFAULT permanece um percurso independente, com confirmação histórica própria. DEFAULT NULL não é um preenchimento histórico não nulo distinto; este recorte fechado recusa-o.

## SQL Server: contrato nativo fechado preparado

`SqlServerTypedLiteralDefault.Operation.AppendNullableWithValues` é uma nova identidade de efeito, com `withValues:true` explícito, nunca acrescentado implicitamente ao `AppendNullable` ou qualquer operação existente. O SQL contém exatamente um ADD de uma coluna nullable e uma constraint DEFAULT nomeada com WITH VALUES. O resultado de catálogo é o mesmo do ADD nullable sem preenchimento; o comando, a política histórica e o digest de consentimento são diferentes.

`SqlServerTypedDefaultNative.DescribeWithValues/BindWithValues` são entradas separadas para o driver descartável. `Describe/Bind` ordinários não aceitam a operação nova, `OperationAllowed/WebQualified` não a incluem, e a comparação/preview existente continua a escolher o efeito histórico NULL. O modelo, a fixture e a prova nativa não constituem uma rota Apply.

`SqlServerNullableWithValuesClosed` reutiliza os getters tipados completos e validador de associação interdependente já existentes, exige writer ALTER/SELECT/UPDATE legítimo, um heap dbo independente (sem outros componentes, uma coluna prévia bigint ordinária e novo tipo escalar finito até 256 bytes), contagem histórica exata positiva e tuplos antigos completos limitados a 10.000/8 MiB. A confirmação inclui identidade e digest do literal, todos os tuplos antigos e contagem, identidades físicas dos dois servidores e inventário de alocação do heap (partition/HoBT/allocation/filegroup). Exige a retenção exata da unidade IN_ROW original, sem outras alocações; qualquer divergência falha fechado. Não afirmar ausência de rewrite só por conservar IDs físicos.

Antes de despachar e no limite de execução: lock exclusivo serializável, confirmação exata e re-observação do catálogo, associação, ACL, permissões, estatísticas, valores e layout; qualquer linha/valor tardio invalida a aprovação. Após ALTER: verificar os tuplos antigos intactos e **todas** as células novas históricas iguais ao literal, associação/nullable, alocação e objetos não selecionados; confirmação de rollback e commit por leitor independente. Nas sondas futuras, omissão/DEFAULT usa o literal e NULL explícito continua permitido. Nenhuma concessão de privilégios à base do utilizador.

Fixture dedicada ainda **não executada**:

```sh
SRC=$(git rev-parse HEAD:src)
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_SQL_NULLABLE_WITH_VALUES_NATIVE_ONLY=1 \
  python3 -B -u tests/security/sql_nullable_with_values_native.py --candidate "$PWD" --src "$SRC"
```

Sete positivos (int, bigint, bit, nvarchar, varbinary, decimal, date), recusas de NULL literal, expressão, alvo vazio e alteração legítima tardia da contagem. Os casos são sintéticos fixos; `--case` seleciona só os nomes do manifesto e o ensaio exige o slot Docker exclusivo, limites de espaço/memória, imagens e restauro independente. Se uma forma particular de literal nativo ou alocação não corresponder ao contrato, registar a recusa e corrigir somente com evidência, não alterar a política para forçar sucesso. Sem admissão Web.

## Integração Web futura: intenção primeiro, consentimento depois

`SelectionRequest` e `PreviewRequest` hoje transportam IDs de objetos e opções de dependência/destruição, não um campo de intenção histórica. `ApplyRequest` só confirma uma revisão já criada; a confirmação não pode escolher ou mudar retroativamente o SQL/efeito aprovado. Alterar apenas o SQL gerado para incluir WITH VALUES seria uma mudança silenciosa dos dados.

Adicionar um modelo explícito de intenção por seleção (inicialmente uma única coluna nova nullable com DEFAULT literal):

- valor omitido = comportamento **já existente** do motor/percurso; nunca mudar defaults retroativamente;
- SQL: opção explícita “Preencher linhas históricas da nova coluna com este DEFAULT” (distinta do ADD nullable ordinário);
- PostgreSQL: opção explícita “Manter NULL nas linhas históricas; DEFAULT só para futuras omissões” (distinta do ADD DEFAULT ordinário);
- não disponibilizar a escolha para coluna existente, NOT NULL, DEFAULT NULL, expressão não qualificada, seleção parcial ou grupo misto; a recusa deve dizer porquê, nunca cair silenciosamente na operação contrária.

A escolha ocorre antes do preview e cria revisão e SQL distintos. Vincular a intenção ao(s) ID(s), revisão comparativa, endpoints físicos, tipo, nome, literal/constraint, ordenação dos comandos, contagem, digest de valores, layout/efeito e plan/review hash. Guardar a opção imutável na revisão e mostrar contagem/literal e efeito futuro em linguagem explícita; obrigar confirmação separada da operação que altera dados históricos e consentimento físico se houver efeito demonstrado, além de backup/manutenção. No Apply usar exclusivamente a intenção anteriormente aprovada para reconstruir o plano fresco; não aceitar mudança de modo em checkbox tardia ou no payload de despacho, bloquear mudança de contagem, tuplos, literal, metadata, ACL, identidade ou layout, consumir a revisão e recusar replay. Os testes incluem ambas as escolhas para o mesmo catálogo, confirmação ausente/incorreta, tentativa de trocar intenção sem novo preview, alteração tardia do alvo, NULL explícito futuro e verificação independente.

## Preparação Web fechada, sem admissão

A API agora tem a propriedade opcional `historicalDefaultIntent` antes do preview. Ausente = o comportamento anterior, incluindo o hash e JSON do plano ordinário. O valor explícito `fill_new_nullable_rows_with_default` seleciona apenas o recorte inicial SQL a partir de uma coluna elegível; `preserve_new_nullable_rows_as_null` seleciona a revisão PostgreSQL explícita, inicialmente fechada para execução. O selector visual aparece na seleção reconhecida, inicializado no comportamento anterior (NULL histórico SQL Server ou DEFAULT histórico PostgreSQL); mudar a seleção ou a opção invalida a pré-visualização. As opções de dependência/destruição/identidade não podem ser combinadas.

`SqlServerNullableWithValuesReview` separa a pré-visualização, o SQL bloqueado para execução autónoma, a captura nativa só de leitura e a autorização opaca. O plano/revisão inclui intenção, contagem positiva real e digest de massa histórica/efeito quando a captura exata é possível. A alteração de qualquer um destes três campos altera o hash. O estado fechado continua a devolver revisão inelegível; a observação nativa só de leitura não constitui qualificação de execução. A forma inicial Web corresponde aos tipos/typmods do manifesto nativo (int/bigint/bit/date, NVARCHAR(8) com a collation/codepage, VARBINARY(8), DECIMAL(18,4)), sem ampliar as famílias automaticamente.

O futuro Apply tem campos próprios de eco da intenção/digest/contagem e confirmação histórica; não permite escolher modo em Apply nem reaproveitar a revisão de DEFAULT ordinário. A rota recompõe o plano fresco com a intenção imutável, exige o testemunho nativo exato no bloqueio do writer e no limite de despacho, guarda de identidades/permissões/triggers e verifica rollback/commit independente. As duas qualificações de execução (nativa e Web) continuam falsas.

Fixture normal Web fechada, sobre checkout e build Release congelados, no slot exclusivo:

```sh
SRC=$(git rev-parse HEAD:src)
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_F1_SQL_NULLABLE_WITH_VALUES_WEB_ONLY=1 \
  python3 -B -u tests/security/sql_nullable_with_values_normal_web.py --mode closed --candidate "$PWD" --src "$SRC"
```

A fixture verifica o preview ordinário sem WITH VALUES, recusa de trocar intenção no Apply, preview alternativo com novo hash, contagem/digest reais e recusa de despacho em modo fechado. `--mode admitted` é exclusivamente para futura prova isolada **depois** dos recibos nativos e abertura controlada dos gates candidatos; exige confirmação exata, recusa de intent/digest/count/backup/leitor inválidos, caso tardio rejeitado e commits/sondas/readback normais. Não executar como modo admitido enquanto os gates permanecem fechados. Nenhuma prova runtime foi executada neste recorte.

## PostgreSQL: composição futura preservando NULL

A escolha explícita oposta deve ter SQL atómico na mesma transação e lock do escritor: ADD COLUMN nullable sem DEFAULT, seguida de ALTER COLUMN SET DEFAULT do literal tipado. Não é uma migração de dados nem um SET DEFAULT isolado sobre coluna já existente. Provar ordem e ausência de fallback, todos os valores históricos NULL (incluindo duplicados e associação aos tuplos), valores anteriores intactos, default futuro/NULL explícito. Re-observar `atthasdef`, `atthasmissing`, `attmissingval`, `pg_attrdef` OID/árvore, `xmin/ctid` e tokens nativos do atributo sob lock; o caminho novo sem DEFAULT inicial não deve produzir missing histórico literal. O ADD DEFAULT hoje qualificado pode ter missing lógico armazenado em catálogo. Não igualar cegamente metadata física da origem e destino: verificar o efeito selecionado no destino e igualdade de catálogo lógico. Provar identidade heap/TOAST, ACL, dependências e rollback de falha entre os dois comandos e após o SET. A composição precisa de contrato/fixture/driver/Web separados; não ampliar automaticamente o SET futuro, a rota ADD atual ou a fase F1-04.

Para fechar funcionalmente estas escolhas, ainda são necessários os ensaios nativos e Web normais com a intenção explícita, os recibos e a atualização das capacidades. A regressão integral sobre candidato consolidado antes da PR permanece obrigatória.

### Preparação Web PostgreSQL fechada

A revisão explícita usa a intenção imutável `preserve_new_nullable_rows_as_null`, anterior ao preview, e seleciona o sufixo nullable DEFAULT completo (recorte inicial `integer`, `real`, `bigint`, `boolean`, sem transição TOAST). A comparação independente lê a projeção binária completa das linhas do destino; a revisão guarda contagem, hash do efeito e revisões nativas, sem publicar os valores. A confirmação requer a intenção, contagem, digest, backup e manutenção. O executor só poderá proceder com a mesma identidade, ACL, metadata, ordinais e linhas no bloqueio real do owner, verificando a fase intermédia sem DEFAULT e o estado final com os DEFAULT futuros, sem missing histórico no conjunto novo. A opção padrão e SQL Server WITH VALUES continuam independentes. O gate Web permanece falso.

```sh
SRC=$(git rev-parse HEAD:src)
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_PRESERVE_NULL_DEFAULT_WEB_ONLY=1 \
  python3 -B -u tests/security/pg_preserve_history_default_normal_web.py --mode closed --candidate "$PWD" --src "$SRC"
```

Após prova nativa e qualificação controlada, `--mode admitted` requer as mesmas seis fixtures independentes, incluindo zero linhas, TOAST pré-existente, negativo de sufixo NOT NULL e inserção tardia; não executar admitido com gates fechados. A prova Web runtime ainda não foi executada.

### Perfil de leitor independente da opção histórica PostgreSQL

A primeira prova Web deste recorte expôs uma diferença importante da prova nativa pelo owner: com ACL de schema/tabela NULL, o leitor ordinário sem associação a roles pode observar catálogos, mas não consegue ler os dados da tabela privada. Esta opção exige contagem e digest de **todas** as linhas antigas, não uma estimativa nem a contagem derivada do catálogo. O perfil estreito de qualificação inicial admite exclusivamente uma associação **pré-existente e autorizada pelo administrador** do leitor independente à role incorporada PostgreSQL `pg_read_all_data`, `INHERIT TRUE`, `SET FALSE`, `ADMIN FALSE`, sem outras associações diretas/transitivas, sem capacidade de criar no schema/base de dados, sem permissões de escrita sobre a tabela, sem RLS e sem alterações às ACL ordinárias NULL. Esta role tem âmbito de leitura global no cluster; não conceder esta permissão só para executar a funcionalidade se tal acesso não for adequada e previamente autorizado. O produto nunca concede roles, não altera os privilégios existentes e não tenta utilizar credenciais do owner para a pré-visualização. Se o perfil não existir, a revisão recusa explicitamente (`pg_preserve_history_default_target_reader`).

A associação e o acesso efetivo são verificados na transação independente read-only de preview, novamente no plano fresco, no rebind do owner e no leitor independente sob lock do escritor (observação de catálogo por OID, sem leitura de tuplos nessa transação bloqueada), e novamente no readback. A prova de dados completos continua a usar os bytes nativos de todas as linhas observadas, com limites já existentes que recusam truncagem, e o owner reconstrói o mesmo testemunho antes de qualquer DDL e sob o lock exclusivo. Outras rotas e o owner mantêm os seus guards anteriores. A fixture descartável concede a role apenas no seu container sintético, confirma que o leitor original não tinha acesso às linhas, verifica o perfil read-only e a contagem real, preserva ACL NULL e regista o terminal da pré-visualização sem credenciais. A prova normal Web precisa de ser repetida; esta alteração não constitui prova de execução nem abre novos gates.
