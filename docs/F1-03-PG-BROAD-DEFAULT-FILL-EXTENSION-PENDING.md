# PostgreSQL broad ADD DEFAULT and existing historical fill extension evidence pending

No public or native qualification gate has been changed. This is a separate fixture extension of the existing broad native/literal Web paths; the old broad ADD nine-column two-case Web cohort, native three cases (including separately qualified future text), and old broad fill nine-case Web cohort keep their original definitions/counts. The additional cohorts exercise `smallint`, `bigint`, `character(4)`, bounded `character varying(12)`, and unlimited `character varying`. Current exact positive integer maxima and historical negative minima, UTF-8 padded four-character value and bounded/unbounded trailing-space bytes are independently measured. For ADD only, int2/int8 command literals are rendered directly from the proven native bytes as an unknown string cast to the exact primitive type, to avoid a stored int4-to-int2/int8 coercion; the bound literal/effect and all earlier cohort commands are unchanged. Existing fill still executes `SET column = DEFAULT`, not replayed text.

The extension independently requires actual singleton native CONST trees, exact default `atttypmod`/collation, pinned current send bytes, distinct historical missing array shape/payload, every old binary tuple including duplicates/NULLs, old attribute actual xmin/ctid and raw ACL, source and real restored target, complete ordered suffix and native main heap/TOAST identity. For ADD it separately qualifies nullable/required with five reviewed current defaults and exact new owned TOAST; future omission and explicit NULL probes must roll back. Fill requires exact two historical NULLs and current reviewed DEFAULT, stable existing attrdef OID/tree/native revision and missing bytes, changed selected attribute revision, unchanged sibling tuple revisions/ACL/raw/heap, old non-NULL binary cells, actual owner and consent, and native future NOT NULL behavior. Never widen the singleton parser if a typmod-specific character/varchar expression produces a non-Const coercion or wrong padding: record that independently observed failure and keep the affected recorte unqualified until an exact safe native proof exists.

## Independent native ADD extension (two positive cases)

```sh
export BLUEGATE_LAB_TERMS_ACCEPTED=1
export DB_SECURITY_DOTNET=/path/to/dotnet
export DB_SECURITY_TMP=/path/to/disposable-lab-root
BLUEGATE_PG_BROAD_DEFAULT_NATIVE_ONLY=1 \
python3 -B tests/security/pg_broad_default_extension_native.py \
 --candidate "$PWD" --src "$(git rev-parse HEAD:src)"
```

Require nine driver PASS lines each for `bg_col_default_ext_required`, `bg_col_default_ext_nullable` and all independent oracle/cleanup checks. Optional `--case` isolates each exact case. After actual native success, independently qualify the existing normal Web route:

```sh
BLUEGATE_F1_PG_BROAD_DEFAULT_ADD_WEB_ONLY=1 \
python3 -B tests/security/pg_broad_default_extension_normal_web.py \
 --mode admitted --candidate "$PWD" --src "$(git rev-parse HEAD:src)"
```

Require the two verified native `pg_broad_default_commit_verified` outcomes, exact five-column reviewed SQL/effect, partial selection/reader/backup/effect refusal, actual native default and missing arrays, full rows/padding/ACL/TOAST and future probes, source/restore and inventory.

## Independent native fill extension (five cases)

```sh
BLUEGATE_PG_BROAD_NULL_FILL_ONLY=1 \
python3 -B tests/security/pg_broad_null_fill_typed_native.py \
 --candidate "$PWD" --src "$(git rev-parse HEAD:src)" \
 --case bg_broad_fill_smallint --case bg_broad_fill_bigint \
 --case bg_broad_fill_char --case bg_broad_fill_varchar_bounded \
 --case bg_broad_fill_varchar_unbounded
```

Require twelve driver PASS lines each plus all independent exact historical/current, typmod/default collation, old selected/sibling actual attribute revisions, ACL/heap and binary readback checks. After native success:

```sh
BLUEGATE_F1_EXISTING_DEFAULT_FILL_WEB_ONLY=1 \
python3 -B tests/security/column_existing_default_fill_normal_web.py \
 --mode admitted --candidate "$PWD" --src "$(git rev-parse HEAD:src)" \
 --engine PostgreSql --scope pg-broad-extension
```

Require five `pg_broad_fill_commit_verified` positives and the shared three no-default/zero-NULL/mismatch negatives, exact reviewed count/effect and writer consent, stable original non-NULL rows/ACL/default/missing data and actual source/restore, inventory cleanup. Existing `--scope broad` still selects only the original nine cases. No Docker or actual native/Web extension receipt has been obtained; existing admission flags were not changed. F1-04 is unaffected.

### Diagnóstico AST e qualificação independente por coorte

A primeira execução ADD sobre as cinco colunas observou os bytes tipados corretos, mas não passou a condição de árvore nativa `CONST` única. Não é uma aprovação do parser nem das coerções de typmod. O ficheiro AST não era guardado antes dessa condição; a fixture passou a guardar as árvores completas e os valores `atttypid`, `atttypmod`, `attcollation`, `pg_attrdef`, expressão descompilada e bytes históricos para **cada** coluna, mesmo se a prova subsequente recusar. A classificação por etiqueta é apenas diagnóstico, não parser de produção.

```sh
SRC=$(git rev-parse HEAD:src)
# Diagnóstico sem executar o driver ou alterações de schema após o seed:
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_BROAD_DEFAULT_NATIVE_ONLY=1 \
  python3 -B -u tests/security/pg_broad_default_extension_native.py --candidate "$PWD" --src "$SRC" --diagnose-only
# Coorte int2/int8 isolada, NOT NULL e NULL:
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_BROAD_DEFAULT_NATIVE_ONLY=1 \
  python3 -B -u tests/security/pg_broad_default_extension_native.py --candidate "$PWD" --src "$SRC" \
  --case bg_col_default_ext_integer_required --case bg_col_default_ext_integer_nullable
# Coorte varchar sem typmod, independente das restantes:
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_BROAD_DEFAULT_NATIVE_ONLY=1 \
  python3 -B -u tests/security/pg_broad_default_extension_native.py --candidate "$PWD" --src "$SRC" \
  --case bg_col_default_ext_varchar_required --case bg_col_default_ext_varchar_nullable
```

As duas coortes de prova continuam a exigir a árvore `CONST` única, além de todos os recibos nativos existentes, bytes históricos distintos da origem, rows completos, ordinal/ACL/TOAST (sem TOAST para os inteiros, criação prevista para varchar), rollback/commit. A mesma separação existe na fixture Web através de `--case`, mas só se executa após a prova nativa por coorte. As fixtures originais combinadas continuam disponíveis para diagnóstico. Não há alteração ao parser de produção, aos gates ou às semânticas admitidas: `character(n)` e `varchar(n)` com coerções não podem ficar qualificados por inferência de SQL descompilado, e o `varchar` sem typmod também deve recusar se não tiver árvore nativa aceite. Uma futura extensão precisa de identidade nativa exata e versão fixada da coerção, argumentos/typmod/collation/binary send e prova independente de histórico e rollback; não executar expressões arbitrárias nem normalizar árvores genericamente.

### Candidato nativo fechado: coerção de typmod character/varchar

O diagnóstico real PostgreSQL 17.12 confirmou `CONST` para int2/int8/varchar sem typmod e duas árvores `FUNCEXPR`: `bpchar` OID 668, `varchar` OID 669. Ambas têm três argumentos (`CONST` do tipo de destino, `int4` com typmod físico exacto, `bool true`), `funcformat=1`, collation por omissão OID 100 e sem variadic/set. O candidato de prova aceita **só** esta gramática nativa observada, valida o padding/UTF-8 e o comprimento do datum antes de construir o SQL literal do próprio Bluegate, e re-observa as identidades exatas de `pg_proc`, `pg_cast` e linguagem interna no servidor 17.12. O hash dessa observação fica ligado ao attrdef e ao send independente. Não avalia a expressão descompilada nem qualquer árvore arbitrária; não suporta outras coerções, padding/truncagem implícita, collation alterada ou outras versões. O gate nativo continua falso e o percurso Web não aceita esta forma. A prova descartável precisa de opção explícita e contexto interno do driver, após verificar os três endpoints e nonce da fixture.

```sh
SRC=$(git rev-parse HEAD:src)
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_BROAD_DEFAULT_NATIVE_ONLY=1 \
  python3 -B -u tests/security/pg_broad_default_extension_native.py --candidate "$PWD" --src "$SRC" --bounded-coercion-proof
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_BROAD_NULL_FILL_ONLY=1 \
  python3 -B -u tests/security/pg_broad_null_fill_typed_native.py --candidate "$PWD" --src "$SRC" --bounded-coercion-proof \
  --case bg_broad_fill_char --case bg_broad_fill_varchar_bounded
```

As fixtures registam identidade nativa e AST separadas e ainda requerem todos os antigos testemunhos de linhas históricas/current DEFAULT, ordinal, bytes, ACL, heap/TOAST, rollback e commit. O modo padrão continua a exigir `CONST` único. Novas admissões Web exigem prova nativa positiva e qualificação de produto própria (incluindo preservação do gate futuro-only). Ainda não há recibo nativo positivo para estas coerções.

### Preparação Web separada (gates fechados)

`BoundedCharacterAddDefaultWebQualified` e `BoundedCharacterExistingFillWebQualified` continuam falsos. O âmbito de observação Web, caso seja qualificado, é limitado aos IDs escolhidos da extensão de sufixo ADD inteira ou à coluna existente selecionada para corrigir apenas os NULL, e aos typmods iniciais `character(4)` e `character varying(12)`. O `SET DEFAULT` futuro-only, os prefixos/siblings não selecionados, o `varchar` sem typmod e as verificações singleton anteriores mantêm os seus percursos. A forma de coerção depende da árvore nativa real, não da declaração visível: rever uma árvore `CONST` anterior continua sujeito apenas ao gate anterior. A qualificação opaca do plano e a execução revalidam a nova identidade, o âmbito exato, as permissões e os dados sob lock do owner; as identidades nativas das coerções na origem e no destino têm de permanecer idênticas. O novo âmbito Web não pode ser estabelecido pelo ambiente de laboratório nem pelo payload do utilizador.

```sh
SRC=$(git rev-parse HEAD:src)
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_F1_PG_BROAD_DEFAULT_ADD_WEB_ONLY=1 \
  python3 -B -u tests/security/pg_broad_default_extension_normal_web.py --candidate "$PWD" --src "$SRC" --mode closed --bounded-coercion-proof
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_F1_EXISTING_DEFAULT_FILL_WEB_ONLY=1 \
  python3 -B -u tests/security/column_existing_default_fill_normal_web.py --engine PostgreSql --scope pg-broad-extension --candidate "$PWD" --src "$SRC" --mode closed --bounded-coercion-proof \
  --case bg_broad_fill_char --case bg_broad_fill_varchar_bounded
```

As fixtures fechadas verificam o AST, os bytes e a identidade nativa independentemente, depois recusam a execução Web. Após recibos nativos positivos e abertura controlada do gate correspondente, `--mode admitted` exige os mesmos testemunhos e confirmações normais Web, bloqueia replays/writers incorretos, valida as alterações após commit e mantém os dados históricos/ACL/layout/ordinais exigidos pelo percurso anterior. Não executar o modo admitted com os gates fechados. Não há prova Web runtime nesta preparação.

O primeiro ensaio de identidade de coerção preservou o catálogo real dos três endpoints e confirmou igualdade completa, mas a fixture Python esperava representação textual do `oidvector` em vez da matriz de OIDs de `to_jsonb(pg_proc)` (`["1042","23","16"]` / `["1043","23","16"]`). A correção valida esta representação nativa exacta; continua a recusar tipos de argumentos diferentes e fixa adicionalmente os OIDs de cast observados 10204/10205 e o suporte nativo `varchar_support` do varchar. O teste offline passa contra os três catálogos reais guardados; a execução nativa não chegou ao driver nesta primeira tentativa. É preciso repetir a prova sem alterar os gates/gramática AST.
