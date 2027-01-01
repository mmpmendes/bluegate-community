# Composição SQL Server: observação de catálogo, apenas leitura

Esta preparação liga o grafo tipado ao catálogo observado pelo adaptador existente na transação do chamador e a consultas adicionais `SELECT`. Ela compara identidade da base, schema, tabelas, constraints, colunas e índices com a proposta; a referência é deliberadamente limitada a duas tabelas inteiras, PK e UNIQUE não agrupadas sobre colunas diferentes da tabela pai, índice autónomo na coluna FK nullable da tabela filha e FK `NO ACTION` para a PK. A evidência de ordenação/semântica 16/16 comunicada para a referência de motor não é evidência de permissões de writer ou owner.

`HypotheticalTarget` é uma projeção lógica, composta pelos objetos selecionados observados na origem e pelos objetos já observados no destino. Não é uma observação real futura nem uma promessa de igualdade física. A projeção não adiciona marcadores de cobertura. `CompleteScope` e `NativeQualified` são sempre `false`: presença ou contagens observadas não provam ausência de objetos invisíveis, fecho global, autoridade, ausência de concorrência, identidade estável sob locks, rollback ou pós-condições. Não há ligação a seleção, preview executável, writer ou Apply. As guardas existentes não foram alargadas.

`Read` usa o leitor do produto, que já impõe as suas verificações de visibilidade e DDL; não concede permissões. Se esse leitor ou a consulta física não obtiverem a evidência necessária, o resultado é indisponível. O catálogo lógico e físico é observado na mesma conexão/transação por lado, mas esta preparação não prova estabilidade entre origens, execução ou revalidação com locks. Perfis com restrições de metadata podem falhar legitimamente.

## Teste sintético, sem motor

```sh
dotnet run --project tests/DbCompare.SqlServer.Tests/DbCompare.SqlServer.Tests.csproj --no-restore -- --schema-composition-observation-offline
```

Esperado: 15 verificações. Os objetos físicos deste teste são respostas sintéticas, não metadados reais nem prova de acesso.

## Fixture futura, só leitura

O seletor `--schema-composition-observation-readonly` exige explicitamente `BLUEGATE_SQL_COMPOSITION_READONLY_LAB=1` e `BLUEGATE_CONFIRM_DISPOSABLE_SYNTHETIC=1`. Aceita **duas connection strings em linhas separadas na entrada padrão**; não as imprime nem as guarda. A origem e o destino devem ser instalações sintéticas descartáveis diferentes, já preparadas e legitimamente acessíveis, com a forma descrita acima e o schema ausente no destino. Apenas perfis já existentes são admitidos: o seletor recusa `sa`, usuário `dbo`, `guest`, membros efetivos de `sysadmin` ou `db_owner`; não cria contas, concede privilégios, impersona ou tenta qualificar qualquer owner. A conta administrativa da referência nativa não é adequada.

Depois de preparar o binário e obter autorização para um laboratório próprio, um invólucro local pode recolher as duas strings em memória sem as colocar no histórico nem nos argumentos de processo:

```sh
export BLUEGATE_SQL_COMPOSITION_READONLY_LAB=1
export BLUEGATE_CONFIRM_DISPOSABLE_SYNTHETIC=1
python3 - <<'PY'
import getpass, subprocess
source = getpass.getpass('Origem sintética: ')
target = getpass.getpass('Destino sintético: ')
p = subprocess.run(['dotnet','run','--project','tests/DbCompare.SqlServer.Tests/DbCompare.SqlServer.Tests.csproj','--no-build','--no-restore','--','--schema-composition-observation-readonly'], input=source+'\n'+target+'\n', text=True)
raise SystemExit(p.returncode)
PY
```

O resultado `readonly_observation_recorded;complete_scope=false;native_qualified=false` confirma apenas que os dados observados passaram neste contrato parcial. `readonly_observation_incomplete`, `readonly_observation_unavailable` ou `readonly_lab_profile_unavailable` não autorizam modificar permissões nem tentar outro perfil recusado. O ficheiro [catalog.sql](catalog.sql) é uma fixture de consultas fixas para inspeção manual com o mesmo âmbito; também não prova completude. O seletor real e a fixture SQL não foram executados nesta sessão.
