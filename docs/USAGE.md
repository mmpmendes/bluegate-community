# Guia de instalação e utilização

O Bluegate compara duas bases de dados do mesmo motor, mostra diferenças de estrutura e dados, e permite preparar uma sincronização seletiva. **Comparar, selecionar ou exportar não altera nenhuma base.** A execução só é disponibilizada para planos cuja segurança e cobertura são comprovadas, e exige aprovação explícita.

As capturas deste guia são exemplos reais da interface obtidos em ensaios descartáveis SQL Server 2022 e PostgreSQL 17, com dados inteiramente sintéticos. Mostram o fluxo da interface, não uma base real nem uma promessa de números ou tempos. Os exemplos foram capturados com o motor de catálogo anterior às extensões recentes; a [matriz de cobertura atual](DOCKER-CATALOG-SUPPORT.md) prevalece.

## 1. Instalar e abrir

Requisitos: Docker com Compose, host Linux x86-64 (amd64), Git, duas bases de dados **distintas** do mesmo motor já existentes e acessíveis ao contentor. Para começar, usar duas bases descartáveis, não produção.

```sh
git clone https://github.com/mmpmendes/bluegate-community.git
cd bluegate-community
export BLUEGATE_SOURCE_REVISION="$(git rev-parse HEAD)"
docker compose up -d --build
docker compose ps
```

Abre **http://127.0.0.1:5097** no browser. Usar o endereço exato (não `localhost`). O primeiro build obtém o SDK e o runtime .NET 10 pinados e as dependências NuGet. A imagem é construída localmente: esta edição partilha código-fonte, não uma imagem/instalador.

Se a porta 5097 já estiver ocupada, pode ser escolhida outra porta local livre:

```sh
DBCOMPARE_WEB_PORT=5098 docker compose up -d
```

Nesse caso abre `http://127.0.0.1:5098`. A aplicação destina-se a um único operador confiável; não a publiques na LAN, Internet ou num proxy público. Para o modelo de segurança, certificados, memória e acesso por túnel SSH, vê [segurança e instalação](SECURITY.md). Sobre a construção local e licenças, consulta [distribuição](DISTRIBUTION.md).

## 2. Configurar origem e destino

Em **Ligações**, escolhe **SQL Server** ou **PostgreSQL**. Preenche as strings de ligação das duas contas de leitura e carrega em **Configurar ligações**. A origem é o estado desejado; o destino é onde as alterações elegíveis serão aplicadas. Confirma que são realmente duas bases diferentes. Aliases distintos da mesma base não constituem origem/destino válidos.

Os modelos seguintes são apenas **exemplos de sintaxe**, com endereços deliberadamente inválidos e valores a substituir. Não são ligações reais nem comandos a executar.

| Motor | Modelo de ligação |
|---|---|
| SQL Server | `Server=sql.exemplo.invalid,1433;Database=base_origem;User Id=utilizador_leitura;Password=<substituir>;Encrypt=True;TrustServerCertificate=False` |
| PostgreSQL | `Host=pg.exemplo.invalid;Port=5432;Database=base_origem;Username=utilizador_leitura;Password=<substituir>;SSL Mode=VerifyFull` |

Para o destino, substitui servidor/base/utilizador/palavra-passe pelos dados da **outra base autorizada**. SQL Server no Docker usa contas SQL nomeadas, não autenticação integrada ou Microsoft Entra. Usa TLS validado e certificados que o contentor confie. Repete a validação com o DBA se a ligação falhar; não desatives a validação de certificados.

O endereço das BDs deve ser alcançável **do contentor**, não apenas do browser. O Compose disponibiliza `host.docker.internal` para acesso ao endereço gateway do host, quando a BD está configurada para aceitar essa ligação. Uma BD que escuta apenas no loopback do host não fica automaticamente acessível ao contentor. Ajusta as ACLs e firewall apenas com autorização do DBA, restringindo o acesso necessário.

As credenciais de leitura são mantidas na sessão do servidor e não precisam de ser fornecidas no arranque do Bluegate. A barra superior mostra as identidades configuradas; a confirmação física e os controlos de escrita são avaliados pelo servidor na revisão.

## 3. Comparar estrutura (DDL)

1. Abre **Estrutura** e carrega em **Comparar DDL**. O catálogo alinha objetos da origem e destino.
2. Escolhe **Tudo**, **Iguais** ou **Diferentes**. A lista indica objetos só de origem, só de destino, diferenças e casos indeterminados.
3. Pesquisa, por exemplo, `customers` ou o nome de um objeto e usa o filtro **Tipo**. **Detalhes** apresenta definições e diferenças literais.
4. Marca **Selecionar** somente nas diferenças que pretendes incluir. Um objeto bloqueado não se torna selecionável por haver uma diferença visível.

![Estrutura SQL Server: filtros e objetos alinhados, incluindo marcador indeterminado.](images/schema-differences.png)

*Exemplo: comparação de catálogo SQL Server com filtros e o marcador obrigatório de cobertura indeterminada. Uma definição observada igual não certifica igualdade global da base.*

![Seleção de uma única coluna nullable em SQL Server, deixando outra diferença por aplicar.](images/schema-selection.png)

*Exemplo: foi escolhida só `sales.customers.loyalty_tag`; `analyst_note` continua não selecionada. A revisão contabiliza também seleções fora da página ou do filtro atual.*

### Exemplo de estrutura reproduzível

Em duas BDs vazias, descartáveis e separadas, um DBA pode criar a seguinte tabela em **ambas**, através da sua ferramenta de administração autorizada. Para simplificar, o exemplo usa o schema existente `dbo` no SQL Server e `public` no PostgreSQL.

**SQL Server**

```sql
-- Executar nas duas BDs descartáveis:
CREATE TABLE dbo.demo_customers (
    id int NOT NULL PRIMARY KEY,
    name varchar(40) NOT NULL
);

-- Executar apenas na origem descartável:
ALTER TABLE dbo.demo_customers ADD loyalty_tag varchar(40) NULL;
ALTER TABLE dbo.demo_customers ADD analyst_note varchar(100) NULL;
```

**PostgreSQL**

```sql
-- Executar nas duas BDs descartáveis:
CREATE TABLE public.demo_customers (
    id integer NOT NULL PRIMARY KEY,
    name varchar(40) NOT NULL
);

-- Executar apenas na origem descartável:
ALTER TABLE public.demo_customers ADD COLUMN loyalty_tag varchar(40);
ALTER TABLE public.demo_customers ADD COLUMN analyst_note varchar(100);
```

Depois de comparares a estrutura, pesquisa `demo_customers` e seleciona apenas `loyalty_tag`. Pré-visualiza o SQL; o plano só deve incluir essa diferença. A aplicação depende sempre da elegibilidade, permissões, destino, janela de manutenção e restantes controlos da aplicação. Não uses estes exemplos numa BD real.

## 4. Comparar dados

Abre **Dados**. Podes indicar o **Esquema** (`dbo` em SQL Server, habitualmente `public` em PostgreSQL) e **Tabela**, ou escolher do catálogo depois de uma comparação DDL. Uma ligação em **Comparar dados desta tabela** também abre a comparação da tabela escolhida.

- O alinhamento usa uma chave estável válida. Se não for identificada automaticamente, podes indicar uma **Chave explícita**, uma coluna por linha, cuja validade é verificada. Não forces um alinhamento sem chave comprovada.
- Define um limite de trabalho (MiB) adequado. A opção de leitura com bloqueios é um risco operacional e só deve ser autorizada quando necessário.
- Carrega em **Comparar dados**. Os filtros distinguem linhas iguais, modificadas e exclusivas de cada lado. A paginação limita as linhas visíveis; valores `NULL`, string vazia e uma linha ausente não são equivalentes.
- Marca uma **Célula** para selecionar um valor diferente, ou **Linha** para o conjunto de diferenças elegíveis dessa linha. O plano indica exatamente o que foi escolhido.

![Dados alinhados por chave, com apenas a célula status selecionada.](images/data-cell-selection.png)

*Exemplo SQL Server: para a chave 100 é escolhida a diferença em `status` (paid / pending). A diferença em `total` não é escolhida. Os registos e valores são sintéticos.*

### Exemplo de dados reproduzível

Usa uma segunda tabela, de estrutura idêntica nas duas BDs descartáveis; assim, o exemplo de dados não depende de aplicares primeiro o exemplo DDL.

**SQL Server**

```sql
-- Nas duas BDs descartáveis:
CREATE TABLE dbo.demo_orders (
    id int NOT NULL PRIMARY KEY,
    status varchar(16) NOT NULL,
    total decimal(19,4) NOT NULL
);
-- Apenas na origem:
INSERT INTO dbo.demo_orders VALUES (100, 'paid', 17.35), (200, 'paid', 34.70);
-- Apenas no destino:
INSERT INTO dbo.demo_orders VALUES (100, 'pending', 18.35), (200, 'paid', 34.70);
```

**PostgreSQL**

```sql
-- Nas duas BDs descartáveis:
CREATE TABLE public.demo_orders (
    id integer NOT NULL PRIMARY KEY,
    status varchar(16) NOT NULL,
    total numeric(19,4) NOT NULL
);
-- Apenas na origem:
INSERT INTO public.demo_orders VALUES (100, 'paid', 17.35), (200, 'paid', 34.70);
-- Apenas no destino:
INSERT INTO public.demo_orders VALUES (100, 'pending', 18.35), (200, 'paid', 34.70);
```

Compara `demo_orders`, escolhe **Diferentes** e seleciona apenas a célula `status` da linha 100. A alteração de `total` não faz parte do pedido. Esta sequência comprova visualmente a diferença entre selecionar uma célula e a linha inteira; só aplica numa BD descartável se o plano for elegível e todos os requisitos de segurança estiverem satisfeitos.

A interface também adapta a apresentação a ecrãs estreitos:

![Dados PostgreSQL num ecrã estreito, com os valores da origem e destino empilhados.](images/mobile-data.png)

## 5. Pré-visualizar e rever o SQL

Quando a seleção estiver completa, abre **Rever seleção** ou **Pré-visualizar SQL**. Podes permitir dependências adicionais identificadas pelo plano ou autorizar que sejam consideradas diferenças destrutivas quando expressamente suportadas; não atives opções só para tentar forçar a elegibilidade.

A revisão mostra a origem, o destino, o número de alterações selecionadas, eventuais dependências e o estado de elegibilidade. Tem quatro separadores:

| Separador | O que verificar |
|---|---|
| **Seleção e riscos** | Operações pedidas, ordem, dependências adicionais e riscos explícitos. |
| **SQL de exportação** | SQL integral produzido pelo servidor. Pode ser copiado ou descarregado; a exportação não executa alterações. |
| **Comandos e parâmetros** | Para planos elegíveis, comandos efetivamente enviados, valores e número esperado de linhas afetadas; não deve ser confundido com o script de exportação. |
| **Detalhe técnico** | Identidade, hashes, revisão e opção de exportar o plano JSON. |

![Pré-visualização SQL Server de uma nova tabela simples com PK e unique.](images/sqlserver-preview.png)

*Exemplo SQL Server: criação atómica de tabela simples com PK e unique, dentro das condições catalogadas.*

![Pré-visualização PostgreSQL de uma atualização seletiva de status com condições de revalidação.](images/postgresql-preview.png)

*Exemplo PostgreSQL: o plano contém uma atualização seletiva e verificações; a representação mostrada é o SQL de exportação e não substitui a revisão dos comandos e parâmetros.*

A elegibilidade é determinada pelo servidor. **Apenas exportação (revisão manual)** significa que não há aplicação automática; **Bloqueado** ou **Indeterminado** pode significar que nem sequer há SQL comprovado para gerar. Consulta a mensagem da revisão e a [matriz de cobertura](DOCKER-CATALOG-SUPPORT.md). Não executes manualmente uma exportação que não compreendas.

## 6. Aplicar um plano elegível

Uma vez revisto o plano, se a interface disponibilizar a aplicação:

1. Confirma as identidades das bases, os comandos e os parâmetros. A origem mantém-se como fonte do estado pretendido; o destino é a única base que poderá receber a alteração.
2. Confirma que existe uma cópia de segurança consistente e um procedimento de restauro verificado. Para DDL, confirma com o DBA uma janela exclusiva, sem outras alterações de catálogo, triggers ou permissões até ao fim da aplicação. As observações de triggers antes do SQL e antes do COMMIT reduzem o risco, mas não substituem esta exclusividade; um rollback não garante desfazer efeitos externos.
3. Marca as confirmações exigidas **somente se forem verdadeiras**, escreve exatamente a confirmação textual indicada (e a adicional destrutiva, se aplicável).
4. Introduz uma **ligação de escrita distinta**, com as permissões mínimas adequadas no destino aprovado. A conta não deve ser a leitora de origem ou destino; nunca apontes o writer para a origem.
5. Carrega em **Aplicar plano aprovado**. O servidor revalida o estado, identidade, seleção e prazo; aplica apenas o conjunto aprovado se continuar elegível.

![Comandos e parâmetros efetivos e condições de revisão antes da aplicação, sem mostrar dados de ligação.](images/review-before-apply.png)

*Exemplo: a revisão de uma adição de coluna pede confirmação da leitura dos comandos, backup/restauro e janela de manutenção. Os controlos só permitem executar após todas as condições aplicáveis.*

O resultado distingue commit confirmado, rollback/rejeição e estado desconhecido. Se houver perda de confirmação do COMMIT, não repitas automaticamente; inspeciona o destino e compara novamente. Mesmo após commit, **Comparar novamente** permite verificar a alteração aplicada e as diferenças não selecionadas.

A revisão é consumível uma única vez e expira até dez minutos. Se a seleção, o destino ou os dados/metadata mudarem, será necessária uma nova comparação/revisão. O botão **Cancelar operação** é um pedido de cancelamento, não uma garantia de rollback; aguarda a confirmação e verifica o resultado.

## 7. Limites, sessão e próximos passos

- A edição utiliza o catálogo próprio e ScriptDom para SQL Server; não inclui DacFx nem geração nativa arbitrária de DDL complexa. O marcador **Native schema comparison not included** mantém-se indeterminado, mesmo quando não há diferenças observadas.
- O motor PostgreSQL usa o catálogo e as classes comprovadas de geração de DDL. Os dois motores não são convertidos entre si.
- As operações automáticas são restritas a classes tipadas validadas. O catálogo pode mostrar mais diferenças do que aquelas para as quais é possível gerar ou aplicar SQL.
- Uma dependência FK com efeitos não comprovados, RLS que oculte registos, triggers DDL/eventos ativos ou metadata/identidade insuficientemente comprovada podem bloquear alterações. Não uses contas de administrador geral nem desatives guardas, RLS ou triggers só para tornar um plano elegível.
- A sessão de trabalho é temporária (30 minutos de inatividade por defeito); planos dentro ou fora da sessão não são cópias de segurança. Ficheiros SQL/JSON exportados podem conter dados sensíveis e ficam fora da sessão.
- Termina trabalhos ativos, utiliza **Fechar sessão** e, quando já não precisares do serviço, `docker compose down`.

Para mais detalhes: [matriz de cobertura](DOCKER-CATALOG-SUPPORT.md), [segurança](SECURITY.md), [licenças e distribuição](DISTRIBUTION.md) e [testes locais](TESTING.md).
