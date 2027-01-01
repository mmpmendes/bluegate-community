# Bluegate Community

**Código-fonte aberto, licença 0BSD.** Bluegate é uma ferramenta de comparação e sincronização seletiva de estrutura (DDL) e dados entre bases de dados do mesmo motor — SQL Server ou PostgreSQL — com interface Web e execução local.

Bluegate Community is the clean, source-only edition. It uses a restricted, catalog-based SQL Server comparison engine and supports reviewed synchronization of eligible changes. It is not a hosted service or a binary distribution.

## O que permite fazer

- Comparar uma base de origem com uma de destino, lado a lado, com filtros Tudo / Iguais / Diferentes.
- Selecionar diferenças individuais de estrutura, linhas ou células e consultar o SQL integral antes de exportar ou aplicar.
- Gerar planos vinculados à seleção, revisão e identidade do destino; aplicar somente operações elegíveis, com credenciais de escrita separadas, confirmação, revalidação e transação.
- Manter sessões temporárias, sem guardar uma conta de aplicação nem credenciais de arranque.

A cobertura SQL Server inclui exportação manual de criação de schemas/sequências independentes, tabelas novas com IDENTITY e constraints verificadas, chaves independentes, índices e widening restrito. A aplicação automática é possível para classes provadas, incluindo DEFAULT literal nomeado, CHECK confiável restrito, PK/UNIQUE nonclustered e FK NO ACTION verificadas, sujeitas a todas as guardas de segurança. O [índice UNIQUE nonclustered autónomo](docs/CAPABILITY-RESTRICTIONS.md#criar-índice-unique-autónomo) novo em SQL Server 2022 admite uma chave int ASC já NOT NULL ou nullable (no máximo um NULL), uma chave smallint/bigint NOT NULL ASC, uma chave int/smallint/bigint NOT NULL DESC, exatamente duas chaves int distintas NOT NULL ASC, ou uma única chave [uniqueidentifier nativa já NOT NULL ASC](docs/CAPABILITY-RESTRICTIONS.md#guid-sql-server-2022) (recorte validado em bancada), sempre em heap independente comprovada; IGNORE_DUP_KEY=OFF, duplicados causam rollback, sem alteração de linhas. Também estão validados o [aperto e relaxamento de NOT NULL](docs/CAPABILITY-RESTRICTIONS.md#apertar-not-null) numa coluna int/bigint existente e a [criação de um schema dbo-owned vazio e independente](docs/CAPABILITY-RESTRICTIONS.md#criar-schema-vazio-independente), este último apenas com seleção única e writer já proprietário autenticado elegível. O [schema composto SQL Server](docs/CAPABILITY-RESTRICTIONS.md#criar-schema-composto-sql-server) também tem um recorte com duas tabelas, chaves, índice e FK qualificado nesta entrega. São recortes restritos: não concedem permissões.

A edição PostgreSQL permite aplicação automática restrita de **um enum novo e independente** em PostgreSQL 17: schema já existente equivalente, tipo e array implícito comprovados, ausência de dependências/colisões e credencial de escrita distinta que seja o proprietário ordinário revisto. Restantes criações elegíveis de enum, adição ordenada de labels e colunas enum diretas continuam em exportação manual. A [tabela composta PostgreSQL IDENTITY/DEFAULT/CHECK](docs/CAPABILITY-RESTRICTIONS.md#criar-tabela-composta-postgresql) tem duas variantes qualificadas de ponta a ponta. Não sincroniza dados de tipos custom. Funções escalares SQL-standard de origem novas e dependências estáticas verificadas podem ser exportadas manualmente em PostgreSQL 17. CHECK independentes validados com coluna inteira >= literal inteiro não negativo podem ser aplicados automaticamente em heaps equivalentes, por writer proprietário ordinário, com validação real das linhas existentes e rollback atómico. Outros CHECK permanecem manuais quando comprovados. Um DEFAULT literal int4 não negativo em coluna existente, incluindo os recortes de SET/DROP da PR #50, pode aplicar-se automaticamente sem alterar linhas existentes. O [ADD COLUMN NOT NULL DEFAULT PostgreSQL](docs/CAPABILITY-RESTRICTIONS.md#adicionar-coluna-obrigatória-com-default-postgresql) tem um recorte adicional qualificado de ponta a ponta, com confirmação explícita do efeito nos dados existentes. Outras variantes permanecem manuais quando elegíveis. Uma view ordinária nova de projeção direta de colunas int4 sobre heap existente equivalente pode aplicar-se automaticamente no recorte PG17 comprovado, com owner verificado, sem copiar grants nem substituir views existentes. Uma constraint UNIQUE independente nova sobre uma coluna int4 já NOT NULL pode também ser aplicada no subconjunto comprovado, com índice de suporte btree exato; duplicados provocam rollback, sem alterar dados ou nullability. Um [índice UNIQUE autónomo](docs/CAPABILITY-RESTRICTIONS.md#criar-índice-unique-autónomo) novo btree em PostgreSQL 17 pode ser aplicado sobre colunas inteiras elegíveis em heaps independentes, ou sobre uma única chave uuid nativa já NOT NULL ASC com opclass padrão e NULLS DISTINCT. O plano preserva a nullability e a política de NULL da origem. A [criação de uma PRIMARY KEY lógica independente](docs/CAPABILITY-RESTRICTIONS.md#pk-postgresql-em-validação) sobre uma única coluna int4 já NOT NULL é elegível no recorte PG17 de WAL não lógico e ausência de publicações em ambos os endpoints: REPLICA IDENTITY DEFAULT mantém a configuração, mas passa a usar a nova PK como identidade efetiva. A violação da unicidade provoca rollback. Uma FK NO ACTION imediata e validada pode ser aplicada automaticamente no recorte PG17 de duas heaps independentes no mesmo schema, colunas int4 já NOT NULL, uma constraint UNIQUE, PK ou um índice UNIQUE autónomo preexistente e quatro triggers RI internas nativas comprovadas. Órfãos revertem a transação. A PK referenciada e o seu índice/replica identity devem existir e manter-se iguais; não se cria PK numa tabela existente por selecionar FK. Outras FK continuam manuais quando comprovadas.

A [PK ou UNIQUE com clustering nativo PostgreSQL](docs/CAPABILITY-RESTRICTIONS.md#clustering-nativo-postgresql) pode ser criada se ausente, marcada como preferência e reorganizada fisicamente uma vez, em operações distintas e confirmadas. Esta alternativa não mantém a ordem física em escritas futuras.

O âmbito desta edição **não inclui DacFx** nem a geração nativa de alterações DDL complexas SQL Server. A aplicação automática é deliberadamente restrita; há objetos apenas inventariados, exportações manuais e diferenças não selecionáveis. A igualdade global da base de dados não é certificada. A versão efetivamente ensaiada com dados sintéticos foi SQL Server 2022 e PostgreSQL 17. O catálogo SQL Server 2025 é reconhecido pelo código, mas não está validado nesta evolução. Consultar a [matriz de cobertura](docs/DOCKER-CATALOG-SUPPORT.md).

## Capacidades — implementado vs esperado

**Funciona hoje?** ✅ Sim = funciona; 🟡 Sim, com restrições = funciona dentro dos limites indicados no link da célula; ❌ Não = a operação não está implementada. Nas operações de escrita, Sim significa que o Bluegate pode efetivamente aplicar a alteração após revisão e aprovação, não apenas gerar SQL.

**[Consultar a matriz de capacidades](docs/CAPABILITY-MATRIX.md)** · [Restrições por operação e motor](docs/CAPABILITY-RESTRICTIONS.md).

| Operação | SQL Server | PostgreSQL |
|---|---|---|
| Comparar estrutura e dados | [🟡 Sim, com restrições](docs/CAPABILITY-RESTRICTIONS.md#comparar-estrutura-e-dados) | [🟡 Sim, com restrições](docs/CAPABILITY-RESTRICTIONS.md#comparar-estrutura-e-dados) |
| Selecionar diferenças e rever SQL | ✅ Sim | ✅ Sim |
| Criar tabela ordinária simples | [🟡 Sim, com restrições](docs/CAPABILITY-RESTRICTIONS.md#criar-tabela-ordinária-simples) | [🟡 Sim, com restrições](docs/CAPABILITY-RESTRICTIONS.md#criar-tabela-ordinária-simples) |
| Adicionar coluna nullable simples | [🟡 Sim, com restrições](docs/CAPABILITY-RESTRICTIONS.md#adicionar-coluna-nullable-simples) | [🟡 Sim, com restrições](docs/CAPABILITY-RESTRICTIONS.md#adicionar-coluna-nullable-simples) |
| Inserir linhas em falta, quando elegíveis | [🟡 Sim, com restrições](docs/CAPABILITY-RESTRICTIONS.md#inserir-linhas-em-falta) | [🟡 Sim, com restrições](docs/CAPABILITY-RESTRICTIONS.md#inserir-linhas-em-falta) |
| Atualizar células selecionadas, quando elegíveis | [🟡 Sim, com restrições](docs/CAPABILITY-RESTRICTIONS.md#atualizar-células-selecionadas) | [🟡 Sim, com restrições](docs/CAPABILITY-RESTRICTIONS.md#atualizar-células-selecionadas) |
| Eliminar linhas exclusivas, com revisão destrutiva | [🟡 Sim, com restrições](docs/CAPABILITY-RESTRICTIONS.md#eliminar-linhas-exclusivas) | [🟡 Sim, com restrições](docs/CAPABILITY-RESTRICTIONS.md#eliminar-linhas-exclusivas) |
| Sincronizar toda a base num plano explícito aprovado (alvo futuro) | ❌ Não | ❌ Não |
| Migrar entre motores | — Fora do âmbito | — Fora do âmbito |

Na matriz completa, ❌ Não — só gera SQL indica exportação para execução manual; ❌ Não — só deteta indica inventário/relatório sem SQL. As duas são diferentes de ✅ Sim e de 🟡 Sim, com restrições. Não aplicável e Fora do âmbito são decisões distintas. O [detalhe de capacidades](docs/CAPABILITY-DETAILS.md) preserva os limites de cada classe e a [cobertura técnica](docs/DOCKER-CATALOG-SUPPORT.md) define as condições exatas de aplicação. Não se promete igualdade global, migração arbitrária nem uma percentagem de cobertura. O **[roadmap do projeto](docs/ROADMAP.md)** regista as prioridades para completar todas as funcionalidades no âmbito. A matriz separa estado atual e fase-alvo; um recorte funcional não significa que toda a família esteja concluída.

## Guia ilustrado

O [guia de instalação e utilização](docs/USAGE.md) explica o fluxo completo em SQL Server e PostgreSQL, desde configurar ligações e comparar até selecionar, pré-visualizar e rever a aplicação. Inclui exemplos reproduzíveis em bases descartáveis e capturas reais com dados sintéticos.

[![Exemplo Bluegate: comparação DDL e seleção individual de uma coluna](docs/images/schema-selection.png)](docs/USAGE.md#3-comparar-estrutura-ddl)

## Utilização local

**Docker Compose, Linux x86-64 (amd64)**, com os SDK/runtime .NET 10 fixados por digest. A imagem é construída localmente a partir deste código, numa publicação framework-dependent com RID `linux-x64`.

```sh
git clone https://github.com/mmpmendes/bluegate-community.git
cd bluegate-community
export BLUEGATE_SOURCE_REVISION="$(git rev-parse HEAD)"
docker compose up -d --build
```

Abrir **http://127.0.0.1:5097** (usar o endereço exato; não `localhost`). As duas BDs já devem existir e ser acessíveis ao container; indicar as strings de ligação no browser. A origem e destino devem usar o mesmo motor. A aplicação não cria servidores de BD nem precisa das suas credenciais no arranque.

Terminar a sessão na interface e, quando já não for necessária, parar a instância:

```sh
docker compose down
```

A imagem não é publicada neste repositório. Não existe instalador Windows, ZIP portátil, release binária ou serviço de produção. A construção/execução local requer que o utilizador respeite as condições das dependências, ferramentas e imagem base.

## Desenvolvimento e testes

Requisitos: SDK .NET 10 (versão em `global.json`), Git; Python 3.11+ para os utilitários de verificação.

```sh
dotnet restore DbCompare.slnx --locked-mode
dotnet build DbCompare.slnx -c Release --no-restore
for suite in Core Data SqlServer PostgreSql; do
  dotnet run --project "tests/DbCompare.$suite.Tests" -c Release --no-build --no-restore
done
```

Os testes unitários funcionam sem uma base de dados. Em [testes](docs/TESTING.md) encontram-se as instruções do laboratório descartável de segurança. Não utilizar bases reais para testar o produto.

## Segurança e licenças

Bluegate é destinado a **um operador confiável**. Não deve ser exposto à Internet, à LAN pública ou a utilizadores locais não confiáveis; a publicação Docker é limitada a loopback. Usar TLS validado nas ligações às BDs, permissões mínimas, backups/restauro verificados e consultar [segurança e instalação](docs/SECURITY.md).

O código próprio de Márcio Mendes é disponibilizado sob [BSD Zero Clause License (0BSD)](LICENSE). Dependências e componentes de terceiros mantêm as licenças e avisos próprios. O inventário de aplicação Linux-x64 encontra-se em [THIRD-PARTY](distribution/docker-notices/README.md). O [guia de distribuição](docs/DISTRIBUTION.md) distingue uma partilha de código-fonte de distribuição de imagem/binários. O lock de restauro referencia também um pacote SNI Windows, mas este não integra a publicação Linux-x64; não criar nem distribuir a publicação genérica/Windows a partir deste perfil.

Para reportar um problema de segurança, **não publicar dados de bases, credenciais, tokens, planos ou logs sensíveis em issues públicas**. Usar um canal privado de reporte disponibilizado pelo GitHub ou pedir ao mantenedor um canal privado apropriado.
