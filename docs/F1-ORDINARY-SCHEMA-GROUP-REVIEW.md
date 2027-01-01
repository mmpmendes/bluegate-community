# F1-01.4 — Revisão de schemas ordinários compostos

A revisão de um schema inteiro é uma operação separada. Não equivale a selecionar silenciosamente todos os itens da grelha de diferenças, e não fornece autorização para a aplicação DDL genérica. O botão **Rever schema completo e dependências** só aparece se o adaptador do motor tiver qualificado o contrato de leitura nativo. A elegibilidade de um schema concreto é verificada no servidor; uma comparação aparentemente igual não certifica um grafo completo nem ausência de colisões.

A revisão apresenta a origem e destino, a seleção única do schema, os nós equivalentes (sem recriação) e ausentes, a ordem de dependência, as dependências identificadas, comandos exatos agrupados e avisos. O Digest vincula o grafo do relatório, a evidência nativa do adaptador, os IDs dos nós de cada comando e o SQL exato. Ex.: a criação de uma tabela pode cobrir a tabela e as suas colunas; uma PK/UNIQUE pode incluir o índice associado como componente, não como segunda operação autónoma.

## Contrato e ciclo de revisão

- `GET /api/ddl/ordinary-schema/capability` exige a sessão normal autenticada. Apenas indica `canPreview=true` se o adaptador ativo implementar `IOrdinarySchemaReviewProvider` com admissão de leitura qualificada. O contrato de leitura não autoriza escrita; `canPreviewExecution` e a capacidade do percurso de escrita só podem ser verdadeiros após qualificação independente; `canExport=false` sempre.
- `POST /api/ddl/ordinary-schema/preview` recebe exclusivamente `{catalogId,wholeSchema:true}`: o ID de um schema observado na origem na comparação atual. Não aceita objetos, SQL ou evidência submetida pelo cliente. Inicia uma operação de leitura `ordinary-schema-preview`.
- `GET /api/ddl/ordinary-schema/preview` devolve o contrato de revisão e `expiresUtc`. O contrato vincula o relatório e os endpoints atuais, reconstrói o grafo comum e valida os comandos fornecidos pelo draft tipado nativo: cada nó ausente pertence exatamente a um comando, não se executa SQL sobre equivalentes, nenhuma dependência ou nó extra é implicitamente introduzido e uma dependência deve estar resolvida antes ou no mesmo comando. Uma colisão/unidade não suportada bloqueia a revisão; não se inventa SQL.
- A revisão desaparece ao mudar a seleção/operação, fechar/inutilizar a sessão, ultrapassar a validade ou iniciar nova comparação. O cliente rejeita payloads inconsistentes, modos desconhecidos, validade inválida e eventual autorização de escrita/exportação que não pertença a este contrato. A avaliação definitiva permanece no servidor.
- O contrato de leitura mantém `preview.canApply=false`; o percurso separado de escrita só pode ser disponibilizado quando o adaptador demonstra qualificação real independente. Não há exportação executável.

## Percurso distinto de revisão para execução

Quando o adaptador implementar `IOrdinarySchemaExecutionProvider` e ambas as admissões (`OrdinarySchemaPreviewQualified` e `OrdinarySchemaExecutionQualified`) estiverem comprovadas, o percurso é:

1. `POST /api/ddl/ordinary-schema/review-execution` com `{catalogId,readReviewSha256,restoredBackup}`. Exige revisão de leitura válida, o mesmo ID/hash e ligação de leitura de backup restaurado independente. O provider reobserva os catálogos e exige a mesma revisão agrupada quanto a evidência, objetos e comandos. O handle nativo opaco fica no servidor e vincula a prova do backup.
2. `GET /api/ddl/ordinary-schema/preview` fornece envelope de execução `canApply=true`, `revisionId`, `executionReviewSha256`, confirmação textual, destino e backup, mantendo o payload da revisão de leitura não executável. O operador lê os mesmos comandos, confirma backup/restauro, manutenção exclusiva e criação de todo o grupo/dependências e fornece a credencial de escrita ordinária do destino.
3. `POST /api/ddl/ordinary-schema/apply` recebe apenas `{revisionId,reviewSha256,executionReviewSha256,confirmation,reviewed,backupConfirmed,maintenanceConfirmed,wholeGroupConfirmed,writer}`. O servidor compara a revisão, o hash exato de execução, o consentimento e validade. Start apaga a revisão e a ligação de backup antes de despachar; o provider consome o handle de uso único, aplica só o draft próprio com autorização/identidade observadas, e reconcilia o resultado de commit/rollback, rejeição ou incerteza. Se a confirmação estiver incompleta, recusa antes de despacho. Nunca há replay automático em resultado incerto.

A interface deste percurso permanece fechada enquanto o provider não demonstrar o writer por ensaios nativos e Web reais. Um teste sintético de consentimento da interface não constitui prova do writer.

## Validação

Os testes de `OrdinarySchemaReviewTests` no executável de Core usam grafos sintéticos para verificar estados, dependências/ordenação, cobertura exata dos comandos, ausência de recriação de um nó equivalente, hash do SQL e da prova, seleção, staleness e colisões. Não provam que um comando nativo seja válido; essa prova pertence aos testes dos adaptadores.

```sh
dotnet run --project tests/DbCompare.Core.Tests --configuration Release
BLUEGATE_CHROME_EXECUTABLE=/path/to/chrome node tests/browser-harness/ordinary-schema-review.cjs
BLUEGATE_SCHEMA_REVIEW_CLOSED_WEB_ONLY=1 DB_SECURITY_DOTNET=/path/to/dotnet python3 -B -u tests/security/ordinary_schema_review_closed_web.py
```

O teste Chromium usa os ficheiros de interface reais e respostas sintéticas, sem Docker ou bases. O teste Web fechado inicia o executável real numa porta loopback efémera, sem ligação à base. A qualificação real ponta-a-ponta, a escrita e os testes de rollback dependem da integração dos adaptadores e dos ensaios nativos em bases descartáveis.
