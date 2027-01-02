# F1-03 — recortes PostgreSQL adicionais pendentes de qualificação

Este é um mapa de preparação e **não** altera a matriz de suporte. O candidato base contém observação de catálogo, literais CONST e execução tipada fechada de `ADD DEFAULT` em `real`, `double precision`, `time with time zone` e `interval`; o percurso normal Web também está preparado mas os dois gates (`AdditionalRequiredDefaultWebQualified` e `AdditionalNullableDefaultWebQualified`) continuam falsos. Os testes offline e o build não são prova de execução nativa.

## Qualificar sequencialmente num checkout congelado

O laboratório exige instâncias descartáveis próprias, exclusividade Docker, disco livre ≥120 GiB no volume do checkout e ≥35 GiB em `/`, memória disponível ≥12 GiB, binários Release e árvore `src` na revisão indicada. Não correr em base de dados real, não contornar os limites e não usar `--mode admitted` antes da prova nativa.

```sh
export DB_SECURITY_DOTNET=/path/to/dotnet
export DB_SECURITY_TMP=/path/to/disposable-lab-root
export BLUEGATE_LAB_TERMS_ACCEPTED=1
BLUEGATE_PG_ADDITIONAL_DEFAULT_NATIVE_ONLY=1 \
python3 -B tests/security/pg_additional_default_typed_native.py \
 --candidate "$PWD" --src "$(git rev-parse HEAD:src)"
```

São dois recortes completos (required/nullable), nove provas de driver por caso e observações independentes de origem, destino e restauro. Os quatro literais nativos são finitos: real 2.5 (histórico da origem 1.25), double `-0`, timetz 24:00 +05:30, interval com meses/dias/microssegundos de sinais mistos. O executor deve reconhecer token CONST singleton, provar envio binário independente e histórico separado, confirmar lock e journal independentes, recusar consentimento incorreto e leitor como writer, fazer rollback e commit com recomparação e preservação integral. Os diagnósticos fixos `postcondition_*` identificam a condição exata sem expor dados privados. Fixar qualquer falha observada sem relaxar guardas.

Só depois de comprovadas as duas variantes, criar candidato de ensaio separado para ligar exclusivamente os gates comprovados e atualizar a asserção offline correspondente em `PgAdditionalDefaultWebOffline.cs` (sem ligar `AdditionalDefaultNativeQualified`: esse gate identifica o driver fechado). Rebuild Release integral, `--additional-default-web-offline`, depois:

```sh
BLUEGATE_F1_PG_ADDITIONAL_DEFAULT_ADD_WEB_ONLY=1 \
python3 -B tests/security/pg_additional_default_normal_web.py --mode admitted \
 --candidate "$PWD" --src "$(git rev-parse HEAD:src)"
```

Confirmar recibo completo dos dois casos (commit/recompare) e negativas explícitas antes de integrar a admissão. A fixture inclui ordem do sufixo, efeito histórico nos dois casos (PostgreSQL), omissão futura, NULL explícito permitido apenas na variante nullable, retenção exata do prefixo, contagem não atestada no preview, valores binários completos, backup, credenciais separadas, confirmação e replay.

## Limites que não devem desaparecer da matriz

- O descritor adicional abrange mais formas do que o percurso ADD DEFAULT: `timetz` com precisão explícita e `interval` com range/precisão, NaN/infinidades como valores binários, mas estes não têm prova de literal/ADD DEFAULT; mantêm-se fora do recorte admitido até prova específica.
- ADD DEFAULT nativo PostgreSQL fornece valor lógico histórico (fast-default) e default futuro. Um ADD nullable seguido de SET DEFAULT para que as linhas históricas fiquem NULL é efeito distinto. O percurso amplo SET DEFAULT futuro qualificado na F1-03 admite só o recorte text comprovado; não confundir com os tipos adicionais nem com a alteração/desassociação de DEFAULT da F1-04.
- Os observadores de nulabilidade direta e de preenchimento da família ampla usam `NativeScalarKind`/`PostgreSqlBroadAppendType`, que não incluem os quatro tipos adicionais. O ADD DEFAULT qualificado não demonstra ALTER SET/DROP NOT NULL nem UPDATE NULL com DEFAULT para estes tipos. A extensão exige testemunho de tuplos `PostgreSqlAdditionalScalar`, ACL/owner, identidade e revisão reais do atributo, conservação de autodef histórico/attrdef, lock e consentimento de preenchimento exato; provas nativa e Web próprias. Nenhum fallback deve alterar dados.
- As guardas de pequenos recortes (p.ex. ADD nullable adicional atualmente exige sufixo 2–64; smallint direto não admitido no gate básico, char fixo/varchar ilimitado não admitidos no gate amplo direto; algumas combinações incidentes, ACL e tabelas de outras classes permanecem fechadas) precisam de prova da expansão caso a matriz exija essas variantes. A evidência existente cobre os recortes testados, não universalidade.

Quando a prova nativa/Web for bem-sucedida, incorporar estado e recibos exatos em `F1-03-COLUMN-OPERATIONS-EVIDENCE.md`, matriz de capacidades/restrições atualizada. Regressão integral sobre a revisão candidata consolidada antes da PR; CI verde após PR não substitui prova nativa/normal Web.
