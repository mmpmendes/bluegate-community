# Bluegate Community

**Código-fonte aberto, licença 0BSD.** Bluegate é uma ferramenta de comparação e sincronização seletiva de estrutura (DDL) e dados entre bases de dados do mesmo motor — SQL Server ou PostgreSQL — com interface Web e execução local.

Bluegate Community is the clean, source-only edition. It uses a restricted, catalog-based SQL Server comparison engine and supports reviewed synchronization of eligible changes. It is not a hosted service or a binary distribution.

## O que permite fazer

- Comparar uma base de origem com uma de destino, lado a lado, com filtros Tudo / Iguais / Diferentes.
- Selecionar diferenças individuais de estrutura, linhas ou células e consultar o SQL integral antes de exportar ou aplicar.
- Gerar planos vinculados à seleção, revisão e identidade do destino; aplicar somente operações elegíveis, com credenciais de escrita separadas, confirmação, revalidação e transação.
- Manter sessões temporárias, sem guardar uma conta de aplicação nem credenciais de arranque.

A cobertura SQL Server inclui exportação manual de criação de schemas/sequências independentes, tabelas novas com IDENTITY e constraints verificadas, chaves independentes, índices e widening restrito. A aplicação automática é possível para classes provadas, incluindo DEFAULT literal nomeado, CHECK confiável restrito, PK/UNIQUE nonclustered e FK NO ACTION verificadas, sujeitas a todas as guardas de segurança. Também é possível aplicar um índice UNIQUE nonclustered autónomo novo, SQL Server 2022, sobre uma coluna int já NOT NULL em heap independente comprovada; IGNORE_DUP_KEY=OFF, duplicados causam rollback, sem alteração de linhas.

A edição PostgreSQL permite aplicação automática restrita de **um enum novo e independente** em PostgreSQL 17: schema já existente equivalente, tipo e array implícito comprovados, ausência de dependências/colisões e credencial de escrita distinta que seja o proprietário ordinário revisto. Restantes criações elegíveis, adição ordenada de labels e colunas enum diretas continuam em exportação manual. Não sincroniza dados de tipos custom. Funções escalares SQL-standard de origem novas e dependências estáticas verificadas podem ser exportadas manualmente em PostgreSQL 17. CHECK independentes validados com coluna inteira >= literal inteiro não negativo podem ser aplicados automaticamente em heaps equivalentes, por writer proprietário ordinário, com validação real das linhas existentes e rollback atómico. Outros CHECK permanecem manuais quando comprovados. Um DEFAULT literal int4 não negativo em coluna existente sem default pode também aplicar-se automaticamente no subconjunto comprovado, sem alterar linhas existentes; restantes alterações de DEFAULT são manuais quando elegíveis. Uma view ordinária nova de projeção direta de colunas int4 sobre heap existente equivalente pode aplicar-se automaticamente no recorte PG17 comprovado, com owner verificado, sem copiar grants nem substituir views existentes. Uma constraint UNIQUE independente nova sobre uma coluna int4 já NOT NULL pode também ser aplicada no subconjunto comprovado, com índice de suporte btree exato; duplicados provocam rollback, sem alterar dados ou nullability. Um índice UNIQUE autónomo novo btree em PostgreSQL 17 também pode ser aplicado sobre uma única coluna int4 já NOT NULL e heap independente comprovada, sem criar constraint/PK, mudar replica identity ou alterar linhas; duplicados provocam rollback. Uma FK NO ACTION imediata e validada pode ser aplicada automaticamente no recorte PG17 de duas heaps independentes no mesmo schema, colunas int4 já NOT NULL, UNIQUE ou PK referenciada já existente e quatro triggers RI internas nativas comprovadas; órfãos revertem a transação, sem modificar linhas. A PK referenciada e o seu índice/replica identity devem existir e manter-se iguais; não se cria PK numa tabela existente por selecionar FK. Outras FK continuam manuais quando comprovadas.

O âmbito desta edição **não inclui DacFx** nem a geração nativa de alterações DDL complexas SQL Server. A aplicação automática é deliberadamente restrita; há objetos apenas inventariados, exportações manuais e diferenças não selecionáveis. A igualdade global da base de dados não é certificada. A versão efetivamente ensaiada com dados sintéticos foi SQL Server 2022 e PostgreSQL 17. O catálogo SQL Server 2025 é reconhecido pelo código, mas não está validado nesta evolução. Consultar a [matriz de cobertura](docs/DOCKER-CATALOG-SUPPORT.md).

## Capacidades — implementado vs esperado

✅ Implementado (em escrita: aplicação comprovada quando elegível) · 🟡 Parcial/exportação manual · 👁 Inventário/relatório · ❌ Não suportado.

| Capacidade | SQL Server | PostgreSQL |
|---|---|---|
| Comparação DDL e de dados, filtros, seleção individual | ✅ | ✅ |
| Criar tabela simples e adicionar coluna nullable independente | ✅ Aplicação | ✅ Aplicação |
| Criar tabela nova com IDENTITY inteiro, DEFAULT/CHECK nomeados e chaves ordinárias comprovadas | 🟡 Manual restrito, grupo atómico, sem dados/contador vivo | 👁 Fora do subconjunto existente |
| Schema e sequence independentes | ✅ Schema vazio do writer elegível; 🟡 dbo/sequence manual | ✅ Schema vazio independente/writer elegível; 🟡 restantes/sequence manual |
| DEFAULT/CHECK e PK/UNIQUE/FK independentes | ✅ Subconjunto estrito | ✅ CHECK/DEFAULT int4, UNIQUE de 1 coluna int4 já NOT NULL e FK NO ACTION restrita com UNIQUE/PK preexistente; 🟡 restantes (PK/unique de nova tabela simples: ✅) |
| Índices ordinários, widening/alterações de coluna | ✅ Índice nonunique ordinário e UNIQUE autónomo int NOT NULL restrito; 🟡 outros índices, widening e relaxar NOT NULL manual | ✅ Índice btree nonunique simples, UNIQUE autónomo int4 NOT NULL restrito e DEFAULT int4 independente; 🟡 outros índices, DEFAULT não elegível e relaxar NOT NULL manual |
| Views e outros módulos | ✅ View simples; 🟡 módulos, EXEC estático e trigger AFTER restritos | ✅ View direta int4 restrita; 🟡 restantes views ordinárias e funções SQL-standard escalares; 👁 restantes |
| Enum e outros tipos custom | 👁 Inventário | ✅ Enum novo independente elegível; 🟡 restantes criações/labels aditivos manual; 👁 demais tipos |
| Remoções DDL e estruturas complexas | 🟡 DROP manual de schema vazio, sequência ou view independente; 👁 restantes | 🟡 DROP RESTRICT suportado manual; 👁 restantes |
| INSERT / UPDATE / DELETE seletivos | ✅ Aplicação elegível | ✅ Aplicação elegível |
| Sem chave estável, tipos/efeitos especiais não comprovados | 👁 Relatório ou bloqueio | 👁 Relatório ou bloqueio |
| Revisão SQL, guardas de segurança e Docker local | ✅ | ✅ |
| Conversão entre motores ou sincronização global automática | ❌ | ❌ |

A **[matriz detalhada de capacidades e evolução esperada](docs/CAPABILITY-MATRIX.md)** discrimina cada classe de DDL, dados, interface e instalação, com os limites implementados. A [matriz técnica de cobertura](docs/DOCKER-CATALOG-SUPPORT.md) define as condições exatas de exportação e aplicação. Não se promete igualdade global, migração arbitrária nem uma percentagem de cobertura.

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
