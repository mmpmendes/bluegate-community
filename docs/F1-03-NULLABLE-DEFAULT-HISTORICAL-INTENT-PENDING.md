# F1-03 — intenção explícita do efeito histórico na adição nullable com DEFAULT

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

## PostgreSQL: composição futura preservando NULL

A escolha explícita oposta deve ter SQL atómico na mesma transação e lock do escritor: ADD COLUMN nullable sem DEFAULT, seguida de ALTER COLUMN SET DEFAULT do literal tipado. Não é uma migração de dados nem um SET DEFAULT isolado sobre coluna já existente. Provar ordem e ausência de fallback, todos os valores históricos NULL (incluindo duplicados e associação aos tuplos), valores anteriores intactos, default futuro/NULL explícito. Re-observar `atthasdef`, `atthasmissing`, `attmissingval`, `pg_attrdef` OID/árvore, `xmin/ctid` e tokens nativos do atributo sob lock; o caminho novo sem DEFAULT inicial não deve produzir missing histórico literal. O ADD DEFAULT hoje qualificado pode ter missing lógico armazenado em catálogo. Não igualar cegamente metadata física da origem e destino: verificar o efeito selecionado no destino e igualdade de catálogo lógico. Provar identidade heap/TOAST, ACL, dependências e rollback de falha entre os dois comandos e após o SET. A composição precisa de contrato/fixture/driver/Web separados; não ampliar automaticamente o SET futuro, a rota ADD atual ou a fase F1-04.

Para fechar funcionalmente estas escolhas, ainda são necessários os ensaios nativos e Web normais com a intenção explícita, os recibos e a atualização das capacidades. A regressão integral sobre candidato consolidado antes da PR permanece obrigatória.
