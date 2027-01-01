# F1-03 — Referência nativa de widening por família

Fixture sintética independente, **não executa o escritor Bluegate nem o fluxo Web**. Não altera/admite gates. Reutiliza os contentores etiquetados, roles ordinárias, sentinela, backup/restauro independente e guardas de `ColumnLab`. Exige slot Docker exclusivo e autorização de laboratório; não correr ao mesmo tempo de outros ensaios.

| Motor | Manifesto |
|---|---|
| SQL Server 2022 | 10 casos: VARCHAR/NVARCHAR/VARBINARY finitos, smallint→int, int→bigint NOT NULL, decimal(10,2)→decimal(14,4), numeric(30,4)→numeric(38,6), time/datetime2/datetimeoffset precisão 3→7. Heap independente de uma coluna payload. |
| PostgreSQL 17.12 | 9 casos: varchar(8)→32, smallint→integer, integer→bigint NOT NULL, numeric(10,2)→(14,4), numeric(4,-2)→(8,1), numeric(3,5)→(5,6), time/timestamp/timestamptz precisão 3→6. Heap independente com id int NOT NULL e payload. |

Os dois primeiros cenários PostgreSQL são `bg_col_widen_varchar` e `bg_col_widen_int`, destinados também à futura qualificação do escritor tipado, sem a substituir.

## Oráculos

- Valores originais dentro do tipo antigo (limites assinados, Unicode/surrogates, espaços, bytes zero, decimal sem conversão CLR, tempos e offsets conforme motor); duplicados do tuplo completo; NULL onde declarado. A origem tem um valor distinto do domínio mais largo.
- Prova roundtrip **antes** da alteração: converter valor nativo antigo ao tipo desejado, voltar ao tipo antigo e comparar os bytes nativos originais, com NULL distinto. Preservação **depois**: comparar o multiconjunto completo dos valores projetados para o mesmo novo tipo nativo antes e depois. SQL Server usa varbinary/hex; PostgreSQL usa funções binárias `*_send` e hex. Não se compara armazenamento bruto de tipos diferentes: prova da representação nativa no tipo comum. Limites 10 000 linhas/8 MiB com framing; nunca truncar/amostrar. O manifesto PostgreSQL timestamptz compara a semântica de instante do motor, não um offset de entrada que não é guardado.
- Reader insuficiente rejeitado, ensaio rollback com leitura dentro da transação, falha nativa de comando posterior revertendo a operação, commit e recomparação de catálogo, ordinais, tipo e nullability, probe de novo valor em transação separada com rollback.
- Comparar IDs de relação, schema/owner, tipo composto/array PostgreSQL ou create_date SQL, e **observar** alteração de relfilenode/partition/hobt; o recibo distingue expectativa de classe e evidência observada. IDs de armazenamento iguais não provam ausência de reescrita. Não pressupor custo.
- Origem, backup restaurado e catálogo/valores/identidade dos objetos da fixture não selecionados, permissões/roles e sentinela mantêm-se exatos.

O primeiro ensaio em SQL Server (cf4fa8c) aprovou VARCHAR/NVARCHAR/VARBINARY, mas o ALTER smallint→int recebeu erro nativo 229 (UPDATE necessário) do writer sintético sem esse direito. As bases foram removidas e o inventário restaurado. A revisão seguinte provisiona UPDATE no **início** de cada nova base SQL descartável, antes de criar as tabelas selecionadas; não altera permissões de utilizadores existentes nem contorna a recusa de um writer real. O produto tem de validar direitos efetivos existentes.

Os nomes de casos e SQL são constantes locais da fixture, não inputs arbitrários. Qualificação real de escritor/API/CI/regressão permanece separada.

## Reproduzir

Manifestos e unitários offline (sem Docker):

```sh
PYTHONDONTWRITEBYTECODE=1 python3 -B tests/security/column_widen_native_reference.py --engine SqlServer --manifest
PYTHONDONTWRITEBYTECODE=1 python3 -B tests/security/column_widen_native_reference.py --engine PostgreSql --manifest
PYTHONDONTWRITEBYTECODE=1 python3 -B -m unittest discover -s tests/security -p test_column_widen_native_reference.py -v
```

A execução real exige o checkout exato, árvore `src` ligada ao recibo, gates inalterados, espaço/memória e slot exclusivos. Só quando autorizado:

```sh
DB_SECURITY_DOTNET=/path/to/dotnet BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_SQL_COLUMN_WIDEN_NATIVE_ONLY=1 \
 python3 -B -u tests/security/column_widen_native_reference.py --engine SqlServer --candidate "$PWD" --src "$(git rev-parse HEAD:src)"

DB_SECURITY_DOTNET=/path/to/dotnet BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_COLUMN_WIDEN_NATIVE_ONLY=1 \
 python3 -B -u tests/security/column_widen_native_reference.py --engine PostgreSql --candidate "$PWD" --src "$(git rev-parse HEAD:src)"
```

Opcional `--case <nome>` repetível, usando exclusivamente os nomes do manifesto. O recibo `f1-column-widen-reference-evidence.*` distingue sucesso, árvore de código, famílias, testemunho de dados e observação física, inventário Docker restaurado; sem resultados reais, o manifesto não é prova.
