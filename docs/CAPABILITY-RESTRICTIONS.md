# Restrições por operação e motor — Bluegate Community

> **Estado F1-03:** as notas F1-03 nesta página descrevem recortes do candidato local com aplicação normal Web qualificada, não uma release publicada. O âmbito histórico das PRs integradas mantém-se separado. A regressão integral e a CI da árvore final ainda são condições de integração. [Recibos e limites por operação](F1-03-COLUMN-OPERATIONS-EVIDENCE.md).

[← Matriz de capacidades](CAPABILITY-MATRIX.md) · [Roadmap](ROADMAP.md) · [Detalhe técnico](CAPABILITY-DETAILS.md)

As células **🟡 Sim, com restrições** indicam que a operação funciona num recorte validado, não que apenas tenha sido detetada ou exportada. Cada link da matriz aponta para o limite da operação. Para a aplicação, as guardas gerais continuam sempre obrigatórias: mesmo motor, identidade física distinta, escritor autorizado e separado, SQL revisto, aprovação explícita, backup/restauro confirmado pelo operador, revalidação e transação. Metadados incompletos, efeitos indiretos não comprovados e triggers DDL/event triggers ativos podem bloquear a escrita. Ver [segurança](SECURITY.md), [detalhe de capacidades](CAPABILITY-DETAILS.md) e [provas técnicas](DOCKER-CATALOG-SUPPORT.md).

A proteção de identidade de tabela DML neste candidato está sujeita a [validação adicional nos motores](dml-relation-identity-validation.md); as observações de catálogo não são identificadores globais nem provam continuidade absoluta.

Os ambientes comprovados são SQL Server 2022 e PostgreSQL 17, com bases descartáveis. SQL Server 2025 é reconhecido pelo catálogo, mas ainda não retestado; não implica aplicação suportada. Os recortes não certificam igualdade global da base.

## Comparar estrutura e dados

- **SQL Server:** comparação por catálogo de objetos observáveis e classes comprovadas com ScriptDom, não comparação nativa DacFx. Objetos não comprovados ficam indeterminados/inventariados.
- **PostgreSQL:** comparação por catálogo, também limitada aos objetos, definições e dependências verificáveis.
- **Dados nos dois motores:** uma tabela compatível de cada vez, chave de comparação válida e tipos suportados. Não equivale a uma comparação integral de qualquer base ou a sincronização global.

[Detalhe de estrutura e dados](CAPABILITY-DETAILS.md#1-estrutura-ddl) · [Dados](CAPABILITY-DETAILS.md#2-dados-dml).

## Criar schema vazio independente

- **SQL Server:** schema vazio independente, owner não-dbo equivalente ao utilizador SQL writer efetivo, `CREATE SCHEMA` legitimamente autorizado. Sem objetos, dependências, ACL explícita ou propriedades especiais; dbo-owned segue o recorte distinto abaixo.
- **SQL Server 2022 — dbo-owned (validado em bancada):** apenas um schema novo independente explicitamente selecionado sem dependências observadas e sem conteúdo, reservado default, ACL ou propriedades especiais. Requer prova do principal nativo `dbo` correspondente ao owner da base e metadados equivalentes nos dois catálogos. O writer distinto deve já autenticar-se como o próprio proprietário da base, ser login SQL sem sysadmin/CONTROL SERVER, ter utilizador efetivo `dbo` e permissão CREATE SCHEMA confirmada. Não se impersona, altera ownership existente ou concede direitos. Revalidação antes do DDL e do commit, transação, pós-condições e guardas existentes. Sem prova legítima, bloqueia. Seleção múltipla dbo-owned não tem aplicação automática neste recorte: falta prova real de rollback de múltiplos comandos. O recorte de seleção única foi validado em bancada. [Evidência F1](TESTING.md#validação-integral-f1).
- **PostgreSQL 17:** um schema novo vazio independente, namespace sem colisão/reserva, sem objetos, ACL/default ACL, comentários ou dependências, search_path padrão; owner ordinário equivalente e writer autorizado (sessão/efetivo).

[Prova técnica SQL Server](DOCKER-CATALOG-SUPPORT.md#sql-server--apenas-catálogo--scriptdom) · [PostgreSQL](DOCKER-CATALOG-SUPPORT.md#postgresql--motor-de-catálogo-anterior-mantido).

## Criar schema composto SQL Server

**Grupo tipado ordinário, SQL Server 2022.** Além do percurso histórico de duas heaps e owner `dbo`, existe agora revisão e aplicação de um schema novo ou de novos membros de um schema equivalente já existente. O recorte variável admite 1–32 heaps ordinárias, colunas de inteiros nativos elegíveis (`tinyint`, `smallint`, `int`, `bigint`), PK e UNIQUE nonclustered, índices nonclustered ordinários e FKs NO ACTION confiáveis, com as ordens de chave e referência comprovadas. O owner não-dbo é um utilizador SQL legítimo, já presente, com direitos necessários; não se cria conta, não se atribui grant nem se altera owner. Um índice associado a constraint é evidência do grupo, não um segundo CREATE.

Na extensão de schema existente, só entram tabelas integralmente equivalentes ou integralmente ausentes; não recria tabela/pai equivalente, não altera os seus dados nem confunde o efeito nativo estritamente selecionado de `modify_date` após FK nova com alteração de identidade. O testemunho de dados existentes é limitado a 4096 linhas por tabela; ACL explícita e variantes especiais não qualificadas, membros parcialmente diferentes, dependências externas, conversões, triggers e propriedades não comprovadas bloqueiam este percurso. Novas tabelas ficam vazias. O recorte de owner não-dbo e as variantes de 1/2/3/4 tabelas, pai existente e FK composta ordenada foram ensaiados; não equivale à qualificação de todos os tipos, combinações ou perfis dbo. [Provas e condições do grupo](TESTING.md#f1-01-grupos-ordinários-de-schema).

## Criar schema PostgreSQL com uma tabela

O percurso histórico PostgreSQL 17.12 de uma heap vazia ordinária com coluna `int4` nullable mantém-se. O grupo adicional permite:

- **Schema novo:** 2–32 heaps ordinárias `int4`, independentes de uma coluna ou relacionadas por PK/UNIQUE e FK simples, imediata, NO ACTION, com índice ordinário simples elegível. Preserva owner e tipos implícitos, sem grants.
- **Schema existente vazio e equivalente:** cria 2–32 heaps independentes; não recria namespace nem exige CREATE na base quando o owner já tem os direitos legítimos no schema.
- **Schema existente com um pai ordinário equivalente:** acrescenta novas tabelas relacionadas através de FK simples para PK/UNIQUE elegível e mantém identidade, chaves/índices, ACL e dados do pai. Os triggers RI nativos esperados são consequência da FK revista. O owner autenticado do destino é usado em leitura durante a revisão, e novamente como writer com lock na execução. A cópia restaurada, em cluster distinto, é lida pelo owner legítimo apenas em transação de leitura. O testemunho do pai limita-se a um milhão de linhas e 128 MiB; verifica-se na revisão e antes das mutações, e não certifica o conteúdo integral do backup. O operador confirma a adequação do backup. Verificações posteriores cobrem a identidade e catálogo, e a preservação dos dados do pai.

Todos os grupos usam seleção explícita, revisão de cada comando/ordem, dependências tipadas e um único percurso transacional com revalidação e recomparação. Membros equivalentes ficam fora dos comandos. Não se copia dados da origem, não se altera ownership/ACL, e colisões, grafo incompleto, tipos/estruturas/dependências não comprovados ou pai parcialmente diferente bloqueiam a aplicação. O recorte relacionado usa chaves simples; chaves compostas PostgreSQL em grupos e restantes combinações serão ampliadas nas tarefas de tabelas/chaves. [Provas e condições do grupo](TESTING.md#f1-01-grupos-ordinários-de-schema).

## Criar tabela ordinária simples

- **SQL Server:** tabela nova ordinária simples, schema existente equivalente, todos os componentes e tipos elegíveis verificados pelo catálogo. Sem rebuild ou dependências não comprovadas.
- **PostgreSQL:** tabela nova ordinária heap permanente simples, schema existente, colunas e componentes elegíveis. Sem partição, herança, RLS ou outras estruturas especiais não comprovadas.

A criação é um grupo atómico dos componentes elegíveis da tabela. Tabelas complexas e identity/defaults especiais seguem as suas próprias linhas da matriz. [Cobertura técnica](DOCKER-CATALOG-SUPPORT.md).

## Criar tabela composta SQL Server

**Recorte de duas colunas (PR #48 e extensão local F1-02.2 validada pela aplicação normal).** Uma única heap nova independente em dbo/PRIMARY SQL Server 2022, compatibilidade 160. Primeira coluna IDENTITY NOT NULL de tipo nativo `tinyint`, `smallint`, `int` ou `bigint`; seed e incremento inteiros dentro do domínio do tipo, incremento diferente de zero (tinyint admite apenas incremento positivo). Segunda coluna `int NOT NULL` com DEFAULT literal nomeado e CHECK nomeado >= literal (inteiros -1 000 000..1 000 000, DEFAULT >= limiar). Nove variantes representativas passaram 230/230 verificações pela aplicação normal; não é prova exaustiva de todos os valores. O Apply tipado exige revisão vinculada ao catálogo, writer ordinário distinto com direitos nativos já existentes, backup, manutenção exclusiva, revalidação e pós-condições. A tabela nasce vazia, sem copiar alocador vivo, dados ou direitos. Sem outras constraints, índices, dependências, ACL explícitas aplicáveis ou configurações especiais neste percurso. [Escopo, tabela de limites e evidência](F1-ORDINARY-TABLE-COMPOSITION.md#sql-server--identity-em-duas-colunas-022).

A composição variável admite uma nova heap inteira de 3–1024 colunas inteiras ordinárias, uma IDENTITY elegível, DEFAULT/CHECK nomeados sobre int no domínio literal comprovado, PK e UNIQUE nonclustered nomeados com chaves ASC e índices autónomos nonclustered não únicos ASC. Passou 36 verificações qualificativas nativas (24 do harness + 12 do driver) e 89/89 pela aplicação normal, em tabelas representativas de 3 e 5 colunas, com commit, recomparação, constraints nativas e controlo de colisão tardia. Seleção e revisão atómicas, sem FK, componentes especiais ou dependências externas; não representa todos os tamanhos/combinações admissíveis. [Estado e limites da composição](F1-ORDINARY-TABLE-COMPOSITION.md#composição-variável-024--estado-de-qualificação).

## Criar tabela composta PostgreSQL

**Recorte de duas colunas (extensão local F1-02.3 validada pela aplicação normal).** PostgreSQL 17.12, heap nova independente e schema existente equivalente. Primeira coluna IDENTITY NOT NULL em `smallint`, `integer` ou `bigint`, modalidade ALWAYS ou BY DEFAULT, sequência owned com nome e configuração START/INCREMENT/MIN/MAX/CACHE/CYCLE explícitos e válidos nativamente. START/MIN/MAX dentro do tipo; MIN < MAX, START entre ambos, incremento signed bigint diferente de zero, CACHE positivo. Segunda coluna integer NOT NULL: DEFAULT 7 e CHECK nomeado >= 0 para ALWAYS, DEFAULT 5 e CHECK >= 2 para BY DEFAULT. Quatro configurações representativas passaram 176/176 verificações pela Web, além de 38/38 de colisão. Mantêm-se os percursos históricos. O Apply tipado exige revisão vinculada aos leitores, identidades físicas, grafo, owner ordinário distinto, confirmação de backup e manutenção exclusiva, revalidação e pós-condições; nova tabela vazia e sequência no início não chamada. Sem copiar linhas ou alocador vivo. O laboratório usa backup restaurado independente, não atesta todo o conteúdo de backups do utilizador. Se outra operação já tem evidência de revisão vinculada à mesma comparação, resolve-se essa operação e compara-se de novo antes de rever a tabela composta. Outros defaults/checks, expressões, índices, dependências, estruturas e permissões não comprovados não estão automaticamente admitidos. [Escopo e provas](F1-ORDINARY-TABLE-COMPOSITION.md#postgresql--identity-em-duas-colunas-023).

A composição variável PostgreSQL admite heap independente de 3–5 colunas int4, uma IDENTITY em ordinal observado, DEFAULT literal não negativo e CHECK nomeado >= literal não negativo, uma PK e pelo menos uma UNIQUE em chaves simples NOT NULL, e índice btree autónomo não único simples. Passou 59/59 verificações qualificativas nativas (43 do harness + 16 do driver) e 107/107 pela aplicação normal em tabelas de 3 e 5 colunas (ALWAYS/BY DEFAULT), commit, recomparação, constraints nativas e recusa de writer indevido. Seleção atómica, sem FK, chaves compostas, dependências externas ou estruturas especiais; não implica outros componentes ou tipos. O controlo separado de colisão tardia Web passou 44/44, sem executar a criação. [Estado e limites da composição](F1-ORDINARY-TABLE-COMPOSITION.md#composição-variável-024--estado-de-qualificação).

## Criar tabela simples com PK ou UNIQUE

- **SQL Server:** PK ou UNIQUE comum elegível, integrante da criação atómica de uma tabela ordinária nova e de todos os seus componentes comprovados.
- **PostgreSQL:** PK ou UNIQUE elegível incluída na nova heap simples; definição, colunas e componentes devem ser comprovados no plano.

Não equivale a criar uma PK/UNIQUE em tabela existente ou reorganizar índices físicos: essas operações têm recortes distintos. [Detalhe técnico](CAPABILITY-DETAILS.md#1-estrutura-ddl).

## Reconstrução ordinal SQL Server

<a id="reconstrucao-ordinal-sql-server"></a>

**Recorte integrado na PR #48.** SQL Server 2022, exatamente uma heap ordinária independente no schema dbo, com exatamente duas colunas `int NOT NULL` cuja única alteração é a inversão da ordem ordinal. Limite de 10 000 linhas. Não abrange ACL explícitas aplicáveis, dependências, módulos locais, triggers, RLS, outras estruturas, outros tipos ou reconstruções arbitrárias. A leitura do destino exige o proprietário efetivo da base, autenticado sem impersonação, exclusivamente para observação; o writer nativo já autorizado é separado, ordinário e não administrador. Exige cópia restaurada independente verificada, capacidade observada dos ficheiros e log, manutenção exclusiva, revisão tipada e consentimento específico de mudança de identidade física. A referência independente do owner é adquirida com lock antes de alterações; o writer comprova a visibilidade nativa exigida e os metadados/atribuições observadas. A cópia auxiliar é verificada por multiconjunto de linhas antes da substituição transacional e confirmada por observação independente após commit. A aplicação genérica não admite reconstrução. Prova funcional real em base descartável no recorte; não certifica cobertura universal de permissões, regressão integral ou preparação para produção. [Detalhe e limites](SQLSERVER-REORDER-DRAFT.md).


## Reconstrução ordinal PostgreSQL

<a id="reconstrucao-ordinal-postgresql"></a>

**Recorte integrado na PR #48.** PostgreSQL 17.12, uma heap persistente independente, em schema ordinário não reservado, exatamente duas colunas nativas `int4 NOT NULL` sem default, identity, constraints, índices, triggers, dependências, RLS ou outras estruturas, apenas ordem inversa. Até 10 000 linhas observadas. O leitor ordinário distinto tem a atribuição explícita equivalente de `SELECT` à tabela e `USAGE` ao schema; o escritor é o proprietário nativo ordinário da tabela e do schema, sem privilégios administrativos ou membership. As permissões dos objetos originais não são modificadas; apenas a mesma atribuição de leitura é reproduzida na nova tabela. Exige cópia independente restaurada e observada, confirmação explícita de espaço suficiente (tabela duplicada/WAL), janela de manutenção exclusiva sem mudanças concorrentes ou consumidores posicionais externos e consentimento informado para identidade física nova. A confirmação de espaço é do operador, não medição universal de armazenamento. A operação bloqueia o original, verifica o catálogo e a identidade nativa, copia os valores por nome, valida multiconjunto e ACL, troca a tabela e confirma a nova identidade e as pós-condições após commit usando observação independente. O Apply genérico continua indisponível e o artefacto SQL é deliberadamente não executável. Se a confirmação do resultado falhar, não repetir automaticamente. Não representa cobertura universal, regressão integral ou aceitação para produção.

## Adicionar coluna nullable simples

**F1-03 — adição ordinal de várias colunas:** a seleção deve corresponder a um prefixo contíguo do sufixo em falta, preservando a ordem real. SQL Server admite os tipos ordinários finitos comprovados no recorte; PostgreSQL admite o recorte inteiro tipado e o sufixo amplo tipado com os tipos nativos comprovados (incluindo texto, binário, numérico, temporal, UUID e boolean), conservando o percurso legado simples. O Apply não trata uma posição intermédia ou um salto como igual; estes casos exigem reconstrução separada. 316 verificações Web reais (161 SQL Server + 92 PostgreSQL do primeiro recorte + 63 do recorte amplo e respetivo legado) aprovadas em candidatos isolados. No SQL Server, o sufixo completo adicional pode ter subconjuntos, ordem ou repetição de tipos nativos qualificados, inclusive singleton, mantendo os limites e a projeção nativa de valores finitos, MAX, tipos temporais e numéricos adicionais; texto MAX mantém collation/codepage qualificadas e estruturas, componentes e ACL são validados. Foram aprovadas 202 verificações Web adicionais em dois ensaios distintos (105 + 97). No PostgreSQL, o sufixo adicional completo e variável admite declarações nativas `real`, `double precision`, `time with time zone` (sem precisão ou 3), `interval` (sem qualificador, day to second(3) ou year to month), em combinação com os tipos comuns já qualificados, desde que preservadas as restantes condições e a transição TOAST. Foram aprovadas 188 verificações Web adicionais em dois ensaios separados (102 + 86); outros typmods e dependências mantêm revisão própria. [Âmbito, limites e recibos](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#add-nullable-com-ordem-exata--recorte-web-qualificado).

**F1-03 — ADD NOT NULL sem DEFAULT em PostgreSQL:** sufixo completo contíguo de colunas obrigatórias dos tipos ordinários comprovados, em heap independente com destino genuinamente vazio. Nenhuma linha da origem é copiada, nenhum DEFAULT é criado e nenhum valor histórico é preenchido. Revisão mostra que a prova de zero linhas está pendente; o proprietário legítimo comprova-a na execução e novamente sob bloqueio exclusivo. Tabela não vazia ou linha inserida durante a revisão/espera do lock rejeita a operação. Provas 99/99 nativas e 168/168 Web, incluindo rollback, preservação de dados/ACL e futura rejeição de NULL. [Provas e limites](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#postgresql-add-not-null-sem-default--aplicação-web-normal).

**F1-03 — ADD NOT NULL sem DEFAULT em SQL Server:** sufixo completo contíguo de tipos ordinários finitos comprovados em tabela independente genuinamente vazia. A revisão regista a contagem nativa zero, e a execução confirma novamente essa condição sob lock exclusivo, com as permissões legítimas existentes. Sem DEFAULT, preenchimento ou cópia; destino que deixe de estar vazio permanece inalterado pelo Bluegate. Provas 56/56 nativas e 103/103 Web, incluindo rollback e futura omissão incompatível. [Provas e limites](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#sql-server-add-not-null-sem-default--aplicação-web-normal).

- **SQL Server:** **Sim, aplica** uma coluna nova independente que aceita `NULL`, de tipo nativo comprovado, a tabela ordinária compatível. Sem default, computed, identity, geração, metadata especial ou efeitos indiretos não comprovados. O motor acrescenta a coluna, não reconstrói a tabela; o novo recorte F1-03 exige o prefixo contíguo do sufixo ordenado e rejeita a posição intermédia em vez de a declarar igual.
- **PostgreSQL:** **Sim, aplica** uma coluna nova independente que aceita `NULL`, de tipo nativo comprovado (`pg_catalog`), sem default, identity, expressão generated ou sequence owned, a tabela ordinária compatível.

Exige selecionar a diferença, rever o SQL e cumprir as guardas do plano. Não equivale a alterar uma coluna existente, nem a adicionar `NOT NULL`, enum ou coluna com defaults arbitrários. [Detalhe](CAPABILITY-DETAILS.md#1-estrutura-ddl) · [Condições técnicas por motor](DOCKER-CATALOG-SUPPORT.md).

## Adicionar coluna obrigatória com DEFAULT SQL Server

**Recorte integrado na PR #48.** SQL Server 2022, heap dbo independente com uma coluna bigint NOT NULL, até 10 000 linhas. Adição de uma única coluna int NOT NULL com DEFAULT literal positivo nomeado (percurso anterior) ou bigint NOT NULL com literal integral positivo canónico acima de int.MaxValue e até 9 999 999 999 (novo percurso, exemplo real 2 147 483 648). A avaliação do efeito é vinculada à revisão e exige consentimento explícito, backup, manutenção exclusiva e writer ordinário legitimamente autorizado. O multiconjunto de valores antigos permanece intacto; só a coluna adicionada passa a expor o DEFAULT e a regra de inserções futuras. Sem dependências, ACL explícita ou configurações especiais. Outros tipos, expressões, estruturas e migrações ficam fora. [Escopo e provas](F1-SQL-REQUIRED-BIGINT-WEB-CANDIDATE.md).

**F1-03 — DEFAULT inteiro assinado e zero SQL Server:** no recorte ordinário independente existente, int e bigint e intervalos nativos integrais (incluindo valores negativos, zero e extremos representativos), ADD obrigatório com consentimento explícito e efeito histórico verificado; ADD nullable com DEFAULT preserva NULL nas linhas antigas e aplica literal em omissões futuras. A criação e substituição de DEFAULT nomeado em coluna existente são operações distintas, sem preencher as linhas antigas. Provas reais de 12 cenários em duas execuções no mesmo código/build; sem inferir suporte para expressões, dependências ou outras classes. [Provas](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#aplicação-web-normal-de-default-inteiro-assinado-sql-server).

**F1-03 — escalares adicionais SQL Server:** no recorte independente de heap `dbo` com prefixo de uma coluna `bigint NOT NULL`, adiciona uma única coluna de tipo `real`, `float`, `money`, `smallmoney`, `datetime`, `smalldatetime`, `varchar(max)`, `nvarchar(max)` ou `varbinary(max)`, com DEFAULT literal nativo determinístico e nomeado. A admissão é distinta para ADD obrigatório e nullable: só a nova coluna recebe o efeito histórico explicitamente confirmado em NOT NULL; em nullable fica NULL nas linhas anteriores, sem `WITH VALUES`, e o DEFAULT serve para futuras omissões. As guardas de catálogo/identidade, projeção nativa de valores sem truncamento (incluindo bytes MAX >8000, até 10 000 linhas e 8 MiB de testemunho), collation/codepage, permissões, componentes e contadores são específicas do recorte; a referência independente/restauro e o testemunho integral são obrigatórios. Expressões não literais, arredondamento incompatível, dependências e outras formas não admitidas recusam-se. Provas 478/478 nativas e 651/651 Web (18 commits/recomparações e três negativos sem escrita); não implicam ADD de outros tipos tipados ainda fechados, múltiplos DEFAULT, alteração, nulabilidade direta ou preenchimento com DEFAULT nestas famílias. [Provas e limites](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#sql-server-add-default-obrigatório-e-nullable--escalares-adicionais).

## Adicionar coluna obrigatória com DEFAULT PostgreSQL

**Recorte qualificado de ponta a ponta nesta entrega.** PostgreSQL 17, uma heap ordinária independente com uma coluna `int4 NOT NULL`, nova coluna `int4 NOT NULL DEFAULT 7`, seleção única sem dependências nem alteração destrutiva. A revisão vincula o SQL, os catálogos independentes, a identidade física, o histórico da coluna e o efeito nos dados existentes. Exige confirmação explícita, backup verificado, manutenção exclusiva e writer proprietário ordinário autenticado distinto dos leitores. O writer confirma catálogo e linhas antes e depois do lock exclusivo em transação serializável. A operação preserva o multiconjunto anterior; todas as linhas existentes no destino passam a apresentar 7 e inserções futuras omitidas usam 7. Os valores históricos da origem não são copiados. As variantes de outros tipos, literais, ausência de DEFAULT, colunas anteriores nullable e dependências continuam por implementar/validar. A prova real passou 24/24 verificações, com commit e recomparação igual, backup restaurado, ausência de escrita sem confirmação, ACL e estado físico anteriores preservados. [Evidência](TESTING.md#postgresql-add-default-qualificado).

**F1-03 — DEFAULT obrigatório int4 com sinal e zero:** o candidato admite o sufixo ordinal completo de 1–8 colunas `int4 NOT NULL DEFAULT` de literais inteiros assinados canónicos, sobre prefixo ordinário de 1–40 colunas `int4` compatíveis, mantendo o percurso anterior de uma coluna com literal positivo. O efeito histórico exige confirmação explícita, backup e manutenção; o proprietário legítimo revalida o testemunho completo sob lock, preserva a história anterior e não copia valores da origem. A prova Web de 49/49 cobriu três colunas (0, -7, mínimo int4) e histórico preexistente distinto do DEFAULT futuro. Outros tipos/dependências não são implicitamente admitidos. [Provas](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#default-inteiro-assinado-e-zero--executores-fechados).

**F1-03 — ADD DEFAULT PostgreSQL adicional:** no recorte ordinário independente, o sufixo int4 com literais zero e negativos está qualificado (49/49 Web); os sufixos de tipos boolean, UUID, text, bytea, numeric, date, time, timestamp e timestamptz com literais nativos comprovados, nullable e NOT NULL, passaram 113/113 Web. Em ambos os modos PostgreSQL, ADD com DEFAULT dá o valor lógico histórico às novas colunas, com revisão e confirmação explícita; não é a operação de ADD nullable sem DEFAULT nem copia dados históricos da origem. Exige leitor independente, proprietário legítimo, backup, manutenção, catálogo nativo exato e valores completos. Dependências, literais/famílias adicionais e modos mistos mantêm a sua qualificação própria. O percurso separado SET DEFAULT futuro em text com literal anterior já existente passou 54/54 Web: não muda os dados antigos nem o missing histórico, altera apenas o valor em omissões futuras e preserva NULL explícito. Outros tipos ou criação sem DEFAULT anterior não são implicitamente admitidos. [Provas](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#aplicação-web-normal-de-add-default-postgresql-amplo).

**F1-03 — escalares adicionais PostgreSQL:** sufixos ordenados nullable ou NOT NULL dos quatro tipos nativos `real`, `double precision`, `time with time zone` e `interval` nas declarações provadas; ambos os modos ADD DEFAULT dão valor lógico histórico às novas colunas, com confirmação explícita, sem copiar história da origem. Exigem heap ordinária independente, leitor distinto, owner legítimo, observação nativa exata de valores e metadados (incluindo missing/DEFAULT e TOAST quando aplicável), até 10 000 linhas e 16 MiB de testemunho, backup, manutenção exclusiva e verificação de omissões futuras e NULL explícito. 62/62 provas nativas e 113/113 Web, dois commits/recomparações. Não admite implicitamente SET DEFAULT, preenchimento dos NULL nem qualquer expressão/typmod/dependência. [Provas](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#postgresql-add-default-obrigatório-e-nullable--escalares-adicionais).

## Alargamento VARCHAR nullable SQL Server

**Recorte integrado na PR #48.** SQL Server 2022, heap ordinária independente de uma coluna, `varchar(n) NULL → varchar(m) NULL` com `1 ≤ n < m ≤ 8000`, collation SQL_Latin1_General_CP1_CI_AS idêntica, até 10 000 linhas e 8 MiB de bytes originais no destino. Sem outros tipos, reduções, conversão, dependências, ACL explícita ou configurações especiais. O SQL exato revisto preserva o multiconjunto binário incluindo NULL, duplicados e espaços finais, identidade e estatísticas observadas, sob as guardas transacionais habituais. A observação de alocação estável não é prova absoluta de ausência de reescrita física. [Escopo e provas dos limites](F1-SQL-NULLABLE-VARCHAR-WIDTHS-WEB-CANDIDATE.md).

**F1-03 — alargamento SQL Server adicional:** as variantes ordinárias independentes de uma coluna comprovadas incluem capacidades finitas VARCHAR/NVARCHAR/VARBINARY, smallint→int, int→bigint, e alargamentos de precisão/escala decimal/numeric, time, datetime2 e datetimeoffset. Exige collation, tipo nativo e nullability equivalentes quando aplicável; alargamentos com possível reescrita exigem confirmação explícita, direitos legítimos, backup e manutenção. O sistema verifica a identidade física, dados integrais, estatísticas e demais objetos antes/depois; não garante ausência de reescrita a partir dos identificadores estáveis. Cada seleção individual tem evidência separada mesmo com várias diferenças no relatório. Prova Web de 319/319 no candidato isolado, incluindo redução e revisão obsoleta bloqueadas. Outras conversões, dependências e recortes não comprovados permanecem fora da aplicação automática. [Provas](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#widening--referências-nativas-não-ainda-prova-de-apply).

## Alargamento VARCHAR PostgreSQL

**Percurso revalidado na PR #48.** PostgreSQL 17.12, uma coluna nativa `VARCHAR` numa heap independente ordinária, sem DEFAULT, geração ou dependentes e com nullability/collation idênticas. O contrato atual admite comprimento inicial 1 a 256 e destino maior até 400, com limite de 10 000 linhas; as provas reais são representativas, não exaustivas do domínio. A variante `VARCHAR(12) NOT NULL → VARCHAR(48) NOT NULL` passou 26/26 pela aplicação no candidato atual, com valores e multiplicidade integral, identidades físicas observadas e backup preservados. Não abrange widening inteiro, redução, alteração de tipo/NULL, dependências ou outras estruturas. A observação do filenode não é garantia universal sobre todas as operações de DDL.

**F1-03 — alargamento PostgreSQL adicional:** VARCHAR de uma ou várias colunas selecionadas, smallint→integer e integer→bigint, NUMERIC de precisão e escala ampliadas com domínio anterior contido no novo, e precisão de TIME/TIMESTAMP/TIMESTAMPTZ sem alteração de semântica de fuso. Preservação de valores e multiplicidade integral, identidades, dependências e demais objetos, com confirmação explícita de eventual reescrita, backup e perfil legítimo. Os oito novos casos fizeram commit e recomparação igual; controlos legado 45/45 e revisão obsoleta 37/37 em ensaios separados no mesmo código. O alargamento adjacente integer→bigint passou também 41/41 Web, incluindo confirmação de reescrita real. Smallint→bigint direto e NUMERIC de precisão maior com a mesma escala passaram 40/40 verificações nativas e 67/67 Web: o primeiro exige confirmação de reescrita, enquanto no segundo foi observado o identificador de ficheiro da heap inalterado. A admissão permanece vinculada ao tipo e às provas nativas da revisão, não a uma garantia universal de ausência de reescrita. Outros tipos, dependências, redução e conversões incompatíveis mantêm-se excluídos. [Provas](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#aplicação-web-normal-de-alargamentos-postgresql--casos-e-controlos-independentes).

## Relaxar NOT NULL

- **PostgreSQL 17:** uma única coluna `int4` existente em heap ordinária independente equivalente; apenas `DROP NOT NULL`, sem mudar tipo, valores ou demais metadados. Sem dependências incompatíveis; writer proprietário ordinário, lock exclusivo, definição e objetos não selecionados revalidados.
- **SQL Server 2022:** aplicação automática de uma única coluna existente `int` ou `bigint` de `NOT NULL` para `NULL` numa heap ordinária independente, com tipo/capacidade, restantes metadados, schema e dependências equivalentes. Exige evidência de catálogo nativa e identidade física observada, ausência de índices, constraints, estatísticas e outros dependentes incompatíveis, writer distinto já autorizado, lock exclusivo, SQL tipado exato/revisto e revalidação da origem, destino, objeto físico e pós-condições antes de commit. Não muda valores ou converte tipos, não aperta nullability nem concede permissões. `tinyint` elegível mantém exportação manual. O recorte automático foi integrado na [PR #40](https://github.com/mmpmendes/bluegate-community/pull/40); não confundir com aplicação de nova coluna nullable.
  - Ao permitir NULL, confirma que as aplicações consumidoras aceitam valores nulos. Para ambas as direções, revê o SQL em **Comandos e parâmetros** e confirma o destino, a cópia de segurança e a manutenção exclusiva. O Bluegate usa a ligação de escrita fornecida. A confirmação não dispensa a autorização do SQL Server. ACL explícita relevante continua fora deste perfil ordinário; ver o [recorte separado em revisão](#alterar-nullability-com-acl-explícita). A operação exige visibilidade de metadados e preservação das atribuições observadas, sem garantia de cobertura integral dos direitos efetivos.

[Condições e próximos recortes](CAPABILITY-DETAILS.md#1-estrutura-ddl).

**F1-03 — recorte direto SQL Server adicional:** relaxamento VARCHAR(12) nativo com collation Latin1_General_100_CI_AS em heap ordinária independente, CHECK nomeada compatível e sem índices incidentes; os valores existentes e as outras propriedades não são convertidos. O produto mantém a revisão vinculada e verifica o efeito nativo. A prova Web inclui o relaxamento e o controlo de futuro NULL. [Provas](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#aplicação-web-normal-de-alteração-direta-sql-server--recortes-iniciais). Ver também os recortes adicionais de ambas as direções e perfis ordinários nas secções de [SQL Server](#alterar-nullability-com-acl-explícita) e [PostgreSQL](#alterar-nullability-com-acl-explícita-postgresql), incluindo os casos sem ACL explícita.

## Apertar NOT NULL

- **PostgreSQL 17:** uma única coluna `int4` existente em heap ordinária independente equivalente; apenas `SET NOT NULL`, sem mudar o tipo, os valores ou os demais metadados. O catálogo comprova ausência de dependências externas, índices, constraints, ACL de coluna e defaults; writer distinto deve ser o owner ordinário de sessão e efetivo. A transação adquire lock exclusivo, revalida identidade e catálogos e verifica a definição e os objetos não selecionados antes do commit. O próprio motor valida as linhas existentes; se encontrar um `NULL`, incluindo um valor inserido depois da revisão, faz rollback integral. Não preenche nenhuma linha. Se for necessário corrigir dados, isso exige decisão explícita e nova revisão. Misturar `SET NOT NULL` e `DROP NOT NULL` não é elegível nesta aplicação.
- **SQL Server 2022 — validado em bancada:** uma coluna `int`/`bigint` existente numa heap ordinária independente, equivalente em todos os restantes metadados, observação física e prova nativa de dependências vazias. Reutiliza as condições do relaxamento: writer autorizado e distinto, seleção única, revisão e confirmação de backup e manutenção exclusiva, locks e revalidação de catálogos. Sob lock exclusivo verifica ausência de NULL, o próprio ALTER valida os dados existentes e a transação confirma as pós-condições de catálogo. Não preenche nem converte valores; um NULL presente ou concorrência incompatível rejeita ou reverte a operação. Futuros NULL passam a ser inválidos. Sem fallback para outros tipos/versões ou dependências. A operação nativa requer permissão UPDATE efetiva já existente sobre a tabela revista, além dos direitos legítimos de SELECT/ALTER. Se ausente, rejeita antes do envio SQL; nunca concede direitos nem executa UPDATE de dados. O recorte foi validado nos [testes reais](TESTING.md#validação-integral-f1); outras variantes continuam fora.
  - O aviso de revisão explica o impacto nas escritas futuras. Aplicam-se as [condições de revisão e preservação](#relaxar-not-null). A confirmação nunca permite prosseguir com NULL existentes.

[Detalhe técnico](CAPABILITY-DETAILS.md#1-estrutura-ddl) · [Condições por motor](DOCKER-CATALOG-SUPPORT.md#postgresql--motor-de-catálogo-anterior-mantido) · [Testes reais](TESTING.md). Os recortes adicionais F1-03 de aperto/relaxamento direto, incluindo perfis ordinários sem ACL explícita, estão nas secções [SQL Server](#alterar-nullability-com-acl-explícita) e [PostgreSQL](#alterar-nullability-com-acl-explícita-postgresql).

## Alterar nullability com ACL explícita

**SQL Server 2022, recorte integrado na PR #48.** Ambas as direções NULL ↔ NOT NULL numa única coluna `int` de heap dbo independente, sem preencher valores nem converter o tipo. Aplicação tipada separada, com uma referência de leitura do proprietário real da base e writer ordinário distinto, já autorizado pelo motor. Apenas as atribuições explícitas relevantes compatíveis com o recorte documentado são admitidas; não concede nem altera direitos. Identidade física, dados, catálogo e atribuições observadas são revalidados, incluindo confirmação independente após commit. Limite de 10 000 linhas; no aperto não se aceitam NULL existentes. Outros tipos, estruturas e perfis de ACL continuam fora deste recorte histórico. [Escopo detalhado](SQLSERVER-EXPLICIT-ACL-NULLABILITY.md) · [Prova funcional](TESTING.md#alteração-direta-de-nullability-com-acl-explícita).

**F1-03 — nulabilidade direta SQL Server (ambas as direções):** heap ordinária de três colunas nativas, coluna selecionada ordinal 2, duas colunas irmãs INT, tipo/collation idênticos e componentes não incidentes compatíveis, ACL com o mesmo perfil em ambos os lados. Perfis específicos qualificados: NVARCHAR/VARBINARY/bit/char/nchar/binary com 2 constraints, sem índices ou ACL explícita; decimal/time/datetime2/date/tinyint/smallint/bigint com 3 constraints e 2 índices, sem ACL explícita; numeric com 3 constraints e 2 índices e ACL explícita simétrica; datetimeoffset/uniqueidentifier com 2 constraints, sem índices e com ACL explícita simétrica. O recorte INT de aperto e VARCHAR(12) de relaxamento indicado acima mantém-se; a heap inteira vazia independente usa o percurso legado. Não se admite uma combinação só por conter esses tipos ou contagens: o plano comprova os componentes nativos, permissões e dependências do perfil, com referência do proprietário real não sysadmin quando necessária e writer legitimamente autorizado, até 10 000 linhas e 8 MiB de testemunho nativo. Não preenche valores; aperto incompatível é recusado. 32 casos nativos positivos e 845/845 provas Web em cinco lotes (34 commits/recomparações, incluindo 2 heaps vazias via legado). Ainda não há qualificação Web para relaxar/apertar `real`, `float`, `money`, `smallmoney`, `datetime`, `smalldatetime` ou tipos MAX neste percurso adicional. Não se amplia gate geral de componentes ou ACL. [Provas](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#sql-server-nulabilidade-direta--famílias-nativas-e-heap-vazia-pelo-percurso-legado). Aplicável também ao [relaxamento](#relaxar-not-null) e [aperto](#apertar-not-null), nos seus limites.

## Alterar nullability com ACL explícita PostgreSQL

**Percurso revalidado na PR #48.** PostgreSQL 17.12, ambas as direções NULL ↔ NOT NULL de uma coluna `int4` sem DEFAULT numa heap ordinária independente, sem alteração de dados ou tipo. Perfil comprovado: ACL de leitura explícita equivalente nos dois schemas/tabelas (`USAGE` no schema e `SELECT` na tabela para o leitor distinto), sem ACL de coluna, owner ordinário legitimamente autenticado para escrever. A operação não concede, revoga nem redefine direitos. 38/38 provas reais no candidato atual, com dois commits normais, recomparação igual, preservação do multiconjunto, identidade física, ACL, roles e backup restaurado. Não implica cobertura universal de perfis de permissões e dependências. Aperto exige dados compatíveis. Não é uma operação de reconstrução nem de preenchimento com DEFAULT.

**F1-03 — alteração direta PostgreSQL adicional:** `int4`, `int8`, boolean e text em heaps ordinárias independentes, sem alterar tipo ou valores, com observação exata dos tuplos nativos e ACL, leitor independente e proprietário legítimo. Provas nativas 104/104 e aplicação Web 113/113, incluindo commit/recomparação e rejeição de NULL incompatível, PK e IDENTITY. Não abrange preenchimento, reconstrução, outras famílias ou dependências neste primeiro recorte. [Provas](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#postgresql-alteração-direta-nullnot-null--aplicação-web-normal).

**F1-03 — recorte adicional de aperto SQL Server com ACL:** uma coluna INT em tabela ordinária de três colunas nativas, com componentes nomeados compatíveis e ACL explícitas simétricas no perfil qualificado, referência do proprietário real não sysadmin e writer separado legitimamente autorizado. A prova Web validou os dois casos de aperto, preservação de índices/DEFAULT/CHECK/ACL/linhas e recusa de NULL histórico com revisão consumida. Outras combinações/tipos permanecem sujeitos à qualificação própria. [Provas](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#aplicação-web-normal-de-alteração-direta-sql-server--recortes-iniciais).

**F1-03 — nulabilidade direta PostgreSQL (ambas as direções):** recortes adicionais ordinários independentes, sem alterar tipo ou valores: UUID, bytea, numeric (incluindo escala negativa e sem limite), date, time, timestamp, timestamptz e VARCHAR finito (468/468 nativas e 411/411 Web, 18 commits/recomparações); também real, double precision, timetz (declaração implícita e precisão 3), interval completo e day-to-second precisão 3 (324/324 nativas e 297/297 Web, 12 commits/recomparações). O owner legítimo e leitor independente mantêm os direitos previamente existentes; a prova preserva o testemunho integral de até 10 000 linhas e 16 MiB no perfil amplo/adicional, revisões dos atributos irmãos e `attoptions`/`pg_attver`, confirma mudança de `xmin`/`ctid` apenas no atributo selecionado, TOAST/heap, objetos não selecionados, ACL, origem e restauro. Recusa de NULL incompatível, PK, IDENTITY e revisão consumida; mantêm-se as guardas transacionais. Não abrange automaticamente smallint, character fixo ou varchar ilimitado, outros typmods e dependências, nem concede direitos. [Provas amplas](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#postgresql-nulabilidade-direta--famílias-nativas-adicionais) · [Outros escalares](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#postgresql-nulabilidade-direta--escalares-adicionais). Aplicável também ao [relaxamento](#relaxar-not-null) e [aperto](#apertar-not-null), nos seus limites.

## Preencher NULL com DEFAULT existente

**Estado: recortes distintos nos dois motores integrados na PR #48.** Esta operação é separada do [aperto de NOT NULL sem preenchimento](#apertar-not-null) e da criação, alteração ou remoção de DEFAULT. A aprovação do recorte não alarga a elegibilidade do aperto direto SQL Server, incluindo tabelas com ACL explícita relevante.

- **PostgreSQL 17:** exatamente uma coluna `int4` de uma heap ordinária independente, com `NOT NULL` na origem, `NULL` no destino e o mesmo DEFAULT inteiro literal não negativo já existente em ambos. Exige comprovação nativa da associação e dependências, owner ordinário efetivo e de sessão como writer distinto, lock exclusivo e revalidação dos catálogos e identidades. A operação mantém o DEFAULT e executa `UPDATE ONLY` dos NULL para DEFAULT e `SET NOT NULL` na mesma transação. Não aceita outras expressões, casts, funções, tipos ou estruturas dependentes.
- **SQL Server 2022:** exatamente uma coluna `int` nullable no destino e NOT NULL na origem, em heap ordinária independente de uma coluna, com a mesma constraint DEFAULT explícita e nomeada e o mesmo literal inteiro determinístico não negativo nos dois catálogos. Exige writer ordinário distinto, legitimamente autorizado com direitos efetivos e evidência nativa do catálogo, da tabela e da associação do DEFAULT. Não concede permissões nem altera a identidade da tabela ou da constraint. Não abrange ACL explícita relevante fora do perfil admitido; a preservação das atribuições observadas não certifica cobertura integral dos direitos efetivos.
- **Ambos:** seleção exclusiva, pelo menos um NULL, limite de 10 000 linhas elegíveis do destino, revisão exata do SQL, quantidade e efeito dos dados, e confirmação explícita adicional do preenchimento, além de backup e manutenção exclusiva. O artefacto de revisão não executa SQL autonomamente. O executor revalida identidade, catálogos e multiconjunto revisto de valores, incluindo duplicados, sob as guardas transacionais; só os NULL selecionados podem mudar, o DEFAULT deve permanecer e não se convertem valores. Uma estimativa de leitura não constitui consentimento nem autorização de escrita.

A prova de cada motor incluiu aplicação real em bases descartáveis e recomparação, com dois NULL substituídos pelo literal 7. Os recortes indicados passaram a regressão ordinária e CI da PR #48. Outros recortes, expressões, tipos, ACL, dependências e seleções combinadas não foram abrangidos por essa PR. [Evidência e limites](TESTING.md#preencher-null-com-default-existente).

**F1-03 — preenchimento SQL Server:** o candidato admite o recorte inteiro assinado/zero (158/158 Web, cinco commits e um negativo de ACL) e, separadamente, bit, uniqueidentifier, nvarchar finito, varbinary finito, decimal (ex.: 38,4), date, time, datetime2, datetimeoffset, tinyint e smallint nos perfis nativos ordinários independentes provados (217/217 nativas, 312/312 Web, onze commits e cinco recusas). A admissão mantém a associação DEFAULT nomeada existente, valores completos, contagem histórica exata, consentimento e revisão consumida, UPDATE apenas dos NULL, e ALTER NOT NULL; expressões não literais, ausência, divergência do DEFAULT, zero NULL ou ACL fora do recorte ficam bloqueados. O motor pode criar automaticamente uma estatística da coluna selecionada no UPDATE e invalidá-la no ALTER; a revisão e a transação comprovam o efeito estritamente permitido, sem instruções CREATE/DROP estatísticas e sem mexer nas restantes. A prova de Unicode com ACL no driver fechado não admite ACL explícita genericamente no Web. O percurso adicional de real/float/money/smallmoney/datetime/smalldatetime/MAX permanece fechado enquanto não tiver qualificação nativa e Web. [Provas inteiras](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#sql-server-preenchimento-null-com-default-inteiro--aplicação-normal-web) · [Outras famílias](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#sql-server-preencher-null-com-default--outras-famílias-nativas).

**F1-03 — preenchimento PostgreSQL:** além do recorte inteiro assinado/zero, boolean, UUID, text, bytea, numeric, date, time, timestamp e timestamptz (88/88 + 244/244 Web, onze commits) e real, double precision, timetz e interval (124/124 nativas, 138/138 Web, quatro commits) nas declarações e perfis independentes comprovados. Preservam-se o missing histórico e DEFAULT corrente original separados, identidade/revisão do attrdef, todos os outros bytes e tuplos, metadados, ACL, origem e restauro. Mudança observada apenas de `xmin`/`ctid` do atributo selecionado, `attoptions`/`pg_attver` estáveis; sem concessão automática de direitos. DEFAULT ausente, divergente ou sem NULL histórico, reutilização e falta de consentimento são recusas. Não generaliza expressões ou dependências. [Provas básica/ampla](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#postgresql-preenchimento-null-com-default--aplicação-normal-web) · [Outros escalares](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#postgresql-preenchimento-null-com-default-existente--escalares-adicionais).

**Atenção ao MAX SQL Server:** a referência independente de UPDATE + ALTER nas três famílias MAX observou a adição de uma única unidade `ROW_OVERFLOW_DATA` da heap original, com as unidades anteriores preservadas, nas condições específicas ensaiadas. É evidência de comportamento do motor, não prova do executor ou Apply Web; não há admissão por esta referência. Não se pode prometer alocação estável nem aceitar uma alteração física sem o efeito nativo estritamente revisto, consentimento explícito e verificação de dados, identidade e restantes objetos. [Registo da referência](TESTING.md#f1-03-operações-sobre-colunas-candidato-local).

## Tipos nativos em DDL

- **SQL Server e PostgreSQL:** só os tipos nativos e as configurações expressamente suportados pelo gerador DDL do respetivo motor. Tipo, nullability, collation, geração e demais metadata têm de corresponder ao recorte da operação; não se presume aplicabilidade a todos os tipos. Tipos especiais (enum, domain, array, UDT etc.) e migração de tipo têm linhas distintas.

[Detalhe técnico](CAPABILITY-DETAILS.md#1-estrutura-ddl) · [Cobertura por motor](DOCKER-CATALOG-SUPPORT.md).

## Criar DEFAULT literal

- **SQL Server:** DEFAULT literal nomeado sobre coluna existente ordinária compatível sem default anterior, expressão e contexto verificados; sem `WITH VALUES`, não altera linhas existentes.
- **PostgreSQL 17:** um literal `int4` não negativo em coluna integer já existente sem default, heap equivalente independente, prova do CONST nativo sem cast/função/dependência; writer proprietário ordinário.

O candidato F1-03 qualifica no SQL Server os recortes inteiros assinados e zero, incluindo criação nomeada em coluna existente; no PostgreSQL não se infere nova admissão desta operação só porque ADD DEFAULT noutras famílias foi qualificado. A substituição é operação específica descrita abaixo; não é migração de dados. Outras expressões mantêm o seu percurso próprio. [Detalhe técnico](CAPABILITY-DETAILS.md#1-estrutura-ddl).

## Criar DEFAULT com expressão SQL Server

**Recorte integrado na PR #48.** SQL Server 2022, criação de constraint DEFAULT explicitamente nomeada com expressão determinística fixa `ABS(-7)` numa única coluna `int NULL` de heap ordinária independente sem default anterior. AST exata, resultado 7 para futuras omissões, sem alterar dados existentes. Escritor ordinário legitimamente autorizado, revisão, backup, manutenção exclusiva e verificação de catálogo/linhas dentro da transação. Não permite outras funções, argumentos, tipos ou estruturas por inferência. [Escopo e provas](F1-SQL-ABS-DEFAULT-CLOSED-REFERENCE.md).

## Criar DEFAULT com função PostgreSQL

**Percurso revalidado na PR #48.** PostgreSQL 17.12, coluna nativa `date NULL` existente em heap ordinária independente, sem DEFAULT no destino. Função nativa `pg_catalog.make_date` com três literais inteiros válidos, AST e dependências nativas comprovadas; não abrange argumentos dinâmicos ou funções arbitrárias. Exemplo histórico `make_date(2024,2,29)` aprovado e nova prova normal `make_date(2032,2,29)` 23/23, commit e recomparação igual, valores existentes/identidades preservados, futura omissão recebe a data e testemunha revertida. Não qualifica substituição ou remoção de DEFAULT nem adição de coluna.

## Remover DEFAULT nomeado SQL Server

**Recorte integrado na PR #48.** SQL Server 2022, uma coluna int ou bigint NULL de heap ordinária independente, uma constraint DEFAULT nomeada explícita com literal inteiro positivo canónico. A remoção não modifica os valores existentes; futuras inserções que omitem a coluna passam a aceitar NULL em vez do DEFAULT anterior. O SQL e esse efeito são revistos, com confirmação explícita, backup, manutenção exclusiva e writer ordinário legitimamente autorizado. Multiconjunto completo até 100 000 valores, identidade/ACL/estatísticas e dependências comprovadas, verificação dentro da transação. Não abrange NOT NULL, outros tipos, expressões, DEFAULT de sistema, ACL explícita ou dependentes. [Escopo e provas](F1-SQL-REMOVE-INT-DEFAULT-WEB-CANDIDATE.md).

## Alterar DEFAULT existente

- **SQL Server 2022 — validado em bancada:** seleção única de uma constraint DEFAULT explícita e nomeada já existente, na mesma coluna ordinária `bigint NULL` (heap independente de uma só coluna em schema dbo-owned); nome, tabela, coluna, ownership e restante catálogo equivalentes. Ambos os literais devem ser inteiros positivos na forma canónica nativa `((n))`, de 1 a 2147483647. Sem outras constraints, índices, dependentes, ACL ou propriedades especiais no objeto, nem metadata incompleta. O writer distinto ordinário (não sysadmin/db_owner) necessita de SELECT e ALTER efetivos já existentes, com visibilidade integral necessária. Não concede direitos.
- Exige revisão e aprovação explícitas, backup e manutenção exclusiva. O artefacto de revisão/descarga é deliberadamente não executável autonomamente; o separador obrigatório **Comandos** apresenta o par DROP/ADD exato autorizado. O produto executa ambos numa única transação serializável, após lock exclusivo e revalidação da origem, destino, identidade, dependências e triggers; antes de commit confirma a nova identidade observada da constraint e preservação do restante catálogo. As linhas existentes e a origem não mudam; INSERT futuro que use DEFAULT recebe o novo literal.
- O lock de tabela não prova exclusão de DDL global: manter a janela de manutenção exclusiva. Se perder confirmação de commit, conserva o resultado `unknown` do fluxo geral. Rejeições antes de mutação e aplicação Web genuína foram comprovadas; rollback após DROP e ADD foi comprovado separadamente no driver de teste, não provocado via API Web.
- **Este recorte SQL Server não abrange:** remoção de DEFAULT, constraint não nomeada/sistema, outros tipos/nullability/literais/expressões, combinações ou dependências adicionais. O recorte foi validado em bancada; a regressão integral e CI do candidato final ainda são etapas separadas.

[Evidência exata e limites](TESTING.md#sql-server--alteração-de-default-nomeado-existente-validada-em-bancada).

**F1-03:** novo recorte de substituição nomeada int/bigint em coluna ordinária independente, com literal inteiro assinado/zero e sem alteração dos valores existentes. O par DROP/ADD é revisto como operação atómica; a validação manteve o efeito futuro e dados históricos. [Provas e condições](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#aplicação-web-normal-de-default-inteiro-assinado-sql-server).

## Alterar e remover DEFAULT PostgreSQL

PostgreSQL 17: seleção única, sem dependências adicionais, de uma coluna nullable `int4` numa tabela heap ordinária independente de exatamente duas colunas `int4` equivalentes, sem outras constraints, índices, dependentes ou ACL de coluna. Literal inteiro não negativo canónico, com DEFAULT anterior único; na remoção a origem não tem DEFAULT. O leitor deve ser distinto do proprietário ordinário autenticado para escrever, com direitos de leitura e observação já existentes; o Bluegate não concede direitos. Revisão, identidade física, backup e manutenção exclusiva obrigatórios. DROP requer confirmação adicional sobre omissões futuras. Até 100 000 linhas completas em cada lado; multiconjunto, NULL e duplicados preservados, histórico `attmissingval` e catálogo completo revalidados com leitores independentes antes/depois sob o bloqueio original. SET altera apenas omissões futuras; DROP nullable passa a NULL em omissões futuras. A operação não copia dados da origem. Fora deste recorte permanece manual quando suportado; não implica que todos os tipos, NOT NULL, expressões, dependências ou combinações já sejam aplicáveis.

[Provas e execução dos ensaios](TESTING.md#postgresql--alterar-e-remover-default-existente).

**F1-03 — SET DEFAULT futuro em text (candidato):** substituição do literal anterior numa coluna `text` nullable do recorte independente; 54/54 Web, commit e recomparação, sem alterar os valores históricos/missing nem o multiconjunto anterior; futuras omissões usam o novo valor, NULL explícito permanece NULL. Não amplia DROP DEFAULT nem criação sem DEFAULT anterior, outras famílias ou expressões. [Provas](F1-03-COLUMN-OPERATIONS-EVIDENCE.md#postgresql-set-default-futuro-em-text--aplicação-web-normal).

## Criar CHECK nomeado

- **SQL Server:** CHECK nomeado confiável (trusted/enabled) no recorte restrito de expressão e metadata verificada por AST, colunas e collation comprovadas, sem opções especiais.
- **PostgreSQL 17:** predicado `integer >= literal int4 não negativo` validado, operador nativo, sem cast; heap equivalente ordinária independente e writer owner ordinário, sem índices/FK/triggers/ACL de coluna ou dependências especiais.

Valida as linhas existentes; uma violação provoca rollback. Outros predicados não são automaticamente abrangidos. [Detalhe técnico](CAPABILITY-DETAILS.md#1-estrutura-ddl).

## Criar CHECK com outros predicados SQL Server

**Recorte integrado na PR #48.** SQL Server 2022, CHECK explicitamente nomeado e trusted em heap ordinária independente de uma coluna `int NULL`, predicado `n >= -5 AND n <= 12` e dados compatíveis. O caminho tipado existente reviu e aplicou a constraint com preservação das linhas, incluindo NULL, limites e duplicados, e identidade/catálogo/ACL/backup observados. Prova normal 29/29 repetida na árvore que inclui a PK clustered DESC. Não implica admissão de qualquer expressão arbitrária; outros predicados e estruturas permanecem limitados ao catálogo e à gramática comprovados. A prova histórica independente do predicado módulo não é a regressão deste candidato.

**Recorte aritmético integrado na PR #48.** SQL Server 2022, CHECK único, nomeado, enabled e trusted, sobre a única coluna nativa `int NULL` de heap ordinária independente: `n + k`, `n - k`, `n * k`, ou `n % k` (k positivo no módulo), comparado com literal inteiro, ambos os literais entre −1 000 000 e 1 000 000. Comparações nativas `=`, `<>`, `!=`, `<`, `<=`, `>`, `>=`. Não aceita divisão, expressões aninhadas, CAST, funções, subqueries, tipos/estruturas não qualificados ou seleção mista. `WITH CHECK` valida dados existentes; overflow aritmético ou falso pode rejeitar valores no SQL Server, NULL segue a semântica nativa. Seis casos representativos: 90/90 nativas e 180/180 Web; controlo do intervalo 29/29. [Escopo e provas](F1-SQL-ARITHMETIC-CHECK-WEB-CANDIDATE.md).

## Criar CHECK com outros predicados PostgreSQL

**Percurso revalidado na PR #48.** PostgreSQL 17.12, constraint CHECK nomeada em uma coluna `int4 NULL` de heap ordinária independente, intervalo inclusivo `score >= 0 AND score <= 17`, operadores nativos e dependências comprovados. A prova normal 30/30 confirma commit, nova comparação igual, dados NULL/limites/duplicados, identidade e backup intactos e testemunhas futuras válidas revertidas. Comparações assinadas e desigualdade têm provas históricas próprias; não equivale a qualquer predicado válido. `IN` e outros predicados não comprovados ficam fora.

## Clustering nativo PostgreSQL

**🟡 Sim, com restrições.** PostgreSQL 17: criar a chave lógica PRIMARY KEY ou UNIQUE quando em falta, marcar o índice associado (`ALTER TABLE ... CLUSTER ON`) ou reorganizar fisicamente uma vez (`CLUSTER ... USING`) são três operações distintas, com nova comparação, revisão e consentimento após cada aplicação. A reorganização não mantém a ordem em escritas futuras e não é equivalente à organização física mantida pelo SQL Server. Não há exportação executável nem manutenção periódica implícita.

Recorte inicial: heap permanente independente com uma única coluna `int4 NOT NULL`, valores únicos (até 4 096 em cada lado), restrição imediata nomeada vinculada ao btree ordinário, origem marcada, mesmo proprietário legítimo e catálogo compatível, WAL não lógico, ausência de publicações, triggers, outros índices e dependências especiais. Leitores autenticados independentes, writer proprietário ordinário, backup restaurado distinto, manutenção exclusiva e lock verificado. A reescrita requer consentimento de espaço e alteração física/CTIDs; a criação da PK exige aceitar que DEFAULT replica identity passa a usar a PK. A UNIQUE não é convertida em PK. Dados, catálogo e objetos não selecionados são preservados; cada revisão de execução é de uso único. Outras estruturas, tipos, colunas, índices, permissões e dependências permanecem por alargar. [Semântica e evidência](POSTGRESQL-CLUSTER-PREFERENCE.md).

## Criar PK clustered SQL Server

**Recorte integrado na PR #48.** SQL Server 2022, uma PK clustered explicitamente nomeada, uma coluna nativa `int NOT NULL`, heap independente de uma coluna, valores únicos, filegroup normal e metadados completos. Prova nativa DESC 17/17 e aplicação normal 29/29. Os percursos existentes PK ASC e UNIQUE ASC (mesmo recorte de heap/coluna, constraint nomeada) passaram também 28/28 cada na árvore combinada. A variante UNIQUE DESC passou separadamente 17/17 nativas e 29/29 pela aplicação normal, com os controlos PK DESC (29/29) e UNIQUE ASC (28/28) no mesmo produto. [Prova e recorte](F1-SQL-CLUSTERED-UNIQUE-DESC-WEB-CANDIDATE.md). Converte o layout físico: requer espaço, log, backup, manutenção exclusiva e revisão da direção, não é uma operação metadata-only. Mantém valores, identidade da tabela, catálogo não selecionado e ACL observada. Admite também a [família de PK/UNIQUE compostas qualificada](F1-SQL-CLUSTERED-PAIR-FAMILY-WEB-CANDIDATE.md): exatamente duas colunas `int NOT NULL`, nas duas ordens possíveis e nas quatro combinações ASC/DESC, 16/16 casos, 272/272 nativas, 464/464 Web e 114 controlos de chaves simples. Mantém tuplos completos, identidade, ordem de chave e ordem física das estatísticas como observações distintas. Não abrange três ou mais colunas, tipos diferentes, estruturas dependentes ou PK/UNIQUE clustered especiais. [Escopo e provas](F1-SQL-CLUSTERED-PK-DESC-WEB-CANDIDATE.md).

## Criar PK ou UNIQUE em tabela existente

- **SQL Server:** PK/UNIQUE nomeada nonclustered elegível em tabela ordinária; backing index, chave, dependências, duplicados e bloqueios comprovados. Não clustered/rebuild arbitrário.
- **PostgreSQL 17:** apenas constraint UNIQUE única nova e independente sobre uma coluna `int4` existente já `NOT NULL`, NULLS DISTINCT padrão, não deferrable, btree implícito exato e heap equivalente sem índices/constraints/FK/dependentes adicionais. Não cria PK numa tabela existente, não torna a coluna NOT NULL, nem cria um índice autónomo por este recorte.

O índice implícito faz parte da constraint, não uma seleção independente; duplicados provocam rollback. [Detalhe técnico](CAPABILITY-DETAILS.md#1-estrutura-ddl).

## UNIQUE composto PostgreSQL

**Percurso revalidado na PR #48.** PostgreSQL 17.12, constraint UNIQUE independente nova e não deferrable sobre duas ou três colunas nativas `int4 NOT NULL` distintas, índice btree implícito e ordem de chaves exatos, NULLS DISTINCT padrão, owner e dependências observadas, heap independente. O recorte de duas colunas `(code,id)` passou 28/28 pela aplicação no candidato atual: repetição por coluna, tuplos distintos, commit, recomparação igual, preservação de dados/identidade/ACL/backup. A prova histórica de três colunas 22/22 é distinta, não a regressão atual. Não se infere suporte universal de outros tipos, composições, nullability, índices ou dependências. O catálogo também contém percurso separado bigint NOT NULL, sem afirmar novo ensaio aqui.


<a id="pk-postgresql-em-validação"></a>

### PK PostgreSQL — validado em bancada

Recorte validado em bancada: uma única nova PK lógica, nomeada, imediata, validada e não deferrable numa coluna int4 já `NOT NULL` de uma heap ordinária equivalente existente. Requer btree implícito exato, sem outros índices, constraints, ACL de coluna ou dependências adicionais, owner legítimo distinto, revisão e transação sob lock exclusivo, validação de duplicados e pós-condições do catálogo e dos objetos não selecionados.

A identidade efetiva de replicação DEFAULT passa a usar a nova PK; não é uma preservação da identidade efetiva anterior. A configuração `REPLICA IDENTITY DEFAULT` permanece inalterada. O recorte exige `wal_level` não lógico e ausência de publicações comprovada nos dois endpoints; roles e dependências também têm de ser provadas. Não altera configuração de WAL nem de replica identity, não modifica nulabilidade, não copia dados, não exige elevação. Revalida o contexto de replicação atual do writer no destino antes do SQL e antes do COMMIT, usando as sessões independentes de leitura já vinculadas ao destino e ao writer. Revisão obrigatória de futura ativação de replicação lógica e janela de manutenção exclusiva; sem prova destes requisitos, a aplicação continua bloqueada. PK composta, nullable, dependente, deferrable, clustered ou outras variantes continuam fora deste recorte. [Evidência F1](TESTING.md#validação-integral-f1).

## Criar FK NO ACTION

- **SQL Server:** FK nomeada nova trusted/enabled NO ACTION, chave referenciada equivalente e comprovada já existente, catálogo e dependências verificadas.
- **PostgreSQL 17:** FK nova validada, imediata, MATCH SIMPLE, NO ACTION em UPDATE/DELETE, duas heaps independentes no mesmo schema e colunas `int4` já NOT NULL de cada lado. A [FK composta](#fk-composta-postgresql-17) de duas ou mais colunas distintas só aceita uma constraint PK ou UNIQUE nomeada, imediata e validada. A ordem de REFERENCES tem de coincidir com a chave e o btree implícito, sem INCLUDE. Cada posição mantém o par filha/pai, a opclass nativa e as dependências observadas. O índice autónomo só é elegível para FK simples. A UNIQUE, PK ou o btree UNIQUE autónomo referenciado já tem de existir e ser equivalente nas duas bases; prova das quatro triggers RI nativas, dependências e owner ordinário. Selecionar FK não cria nem muda essa chave ou replica identity.

Sem cascatas nem auto-referência neste recorte; bloqueia as duas tabelas e verifica órfãos. Uma violação reverte a operação. [Detalhe técnico](CAPABILITY-DETAILS.md#1-estrutura-ddl).

### FK composta PostgreSQL 17

**🟡 Sim, com restrições.** Aplicação automática de uma única FK nova entre heaps elegíveis com colunas `int4` distintas e já NOT NULL, sobre PK ou constraint UNIQUE preexistente, equivalente e comprovada. Os testes reais cobrem pares e trios ordenados, incluindo nomes diferentes entre filha e pai e ordem física diferente da referência. A ordem da chave pai tem de corresponder à ordem das colunas referenciadas; cada correspondência filha/pai e as dependências nativas têm de ser comprovadas. Mantém os dados, a chave referenciada e o seu índice intactos.

Não inclui criação da chave referenciada, FK composta sobre índice UNIQUE autónomo, referências a colunas nullable, tipos não int4, outra forma de relação ou outra versão não retestada. Mantêm-se todas as guardas gerais de DDL e as restrições acima; variantes não comprovadas permanecem manuais ou bloqueadas. [Resultados de bancada](TESTING.md#validação-exata-de-fk-composta-postgresql-17).

## Criar índice não UNIQUE

- **SQL Server:** índice novo nonunique nonclustered ordinário sobre colunas inteiras, heap existente equivalente, índices ordinários e metadata comprovados, sem filtro ou INCLUDE.
- **PostgreSQL 17:** um índice novo btree nonunique simples, heap equivalente ordinária, chaves inteiras nativas ASC padrão, sem filtro, expressão, INCLUDE, opclass especial ou tablespace custom; writer proprietário ordinário.

Lock exclusivo, definição e pós-condições verificadas; não abrange reconstrução ou índices especiais. [Detalhe técnico](CAPABILITY-DETAILS.md#1-estrutura-ddl).

## Criar índice UNIQUE autónomo

- **SQL Server 2022:** um índice UNIQUE nonclustered novo autónomo, uma coluna `int` nativa existente já `NOT NULL`, ASC padrão, heap independente equivalente, sem outros índices/constraints ou dependências incompatíveis, filtro, INCLUDE ou opções especiais. `IGNORE_DUP_KEY=OFF`. Os recortes adicionais composto, smallint/bigint e DESC são descritos separadamente abaixo.
- **SQL Server 2022 — variante nullable validada:** mesma política restrita, uma única chave `int` existente ASC que aceita `NULL` explicitamente nas duas tabelas ordinárias equivalentes. Sem defaults/computed, outras constraints/índices/FK/dependentes, filtro, INCLUDE ou opções especiais. `IGNORE_DUP_KEY=OFF` e aviso no SQL revisto/download: índice UNIQUE simples não filtrado permite no máximo um NULL. Dois NULLs existentes causam rollback integral; um NULL existente ou primeiro futuro é permitido, o segundo futuro é recusado. Não altera a coluna/linhas, não deduz correções nem autoriza seleções mistas. [PR #42](https://github.com/mmpmendes/bluegate-community/pull/42) integrada após gate real e CI; limitações continuam a aplicar-se.
- **PostgreSQL 17:** um índice UNIQUE btree novo autónomo independente sobre colunas distintas `smallint`, `integer` ou `bigint` existentes, nullable ou NOT NULL, incluindo composição, ASC/DESC e posição dos NULL por chave; política NULLS DISTINCT/NULLS NOT DISTINCT preservada. Heap equivalente independente, dependências nativas e opclasses comprovadas, sem constraint/PK/FK/índice adicional, filtro, expressão, INCLUDE, opções especiais ou alteração da replica identity.

- **PostgreSQL 17 — UUID (validado em bancada):** uma única chave nativa `uuid` já `NOT NULL`, ASC e posição de NULL padrão, NULLS DISTINCT padrão, `uuid_ops` nativa; heap equivalente independente e restantes colunas inteiras ordinárias sem default. UUID nullable, composta ou DESC, outra coluna UUID, opções/dependências especiais ficam fora do recorte. [Evidência F1](TESTING.md#validação-integral-f1).

Writer autorizado, bloqueio exclusivo, definição e dependências revalidadas; não modifica dados nem nullability. Duplicados causam rollback conforme a política do índice. [Cobertura técnica](DOCKER-CATALOG-SUPPORT.md) · [Detalhe técnico](CAPABILITY-DETAILS.md#1-estrutura-ddl).

<a id="guid-sql-server-2022"></a>

### GUID SQL Server 2022 — índice UNIQUE autónomo

**🟡 Sim, com restrições.** Recorte validado em bancada, ainda sujeito à regressão integrada e ao CI: um único índice novo nonclustered UNIQUE autónomo, numa única chave nativa `sys.uniqueidentifier` (16 bytes, precisão/escala 0), já NOT NULL nos dois lados e ASC. As restantes colunas são `sys.int` ordinárias; heaps independentes equivalentes com schema dbo-owned herdado, ausência de outros índices/constraints e dependências incompatíveis, opções e filegroup padrão comprovados. Apenas o índice em falta é selecionado. Exige revisão do SQL exato com `IGNORE_DUP_KEY=OFF`, writer separado com permissões legítimas, metadados completos, backup atualizado e janela de manutenção exclusiva, identidade/locks/revalidação e pós-condições transacionais. Duplicados provocam rollback integral sem alteração de linhas, tipo, nullability ou propriedade; não implica que a ordem textual de GUID seja a ordem nativa.

GUID nullable ou DESC, chave mista/composta, outro GUID na tabela, alias de tipo, ROWGUIDCOL, defaults/computed/identity, ACL de coluna, índice adicional, constraints/PK/FK, dependentes, filtro/INCLUDE, opções especiais, seleção múltipla, replacement e outras versões/edições não comprovadas não são abrangidos pela aplicação automática deste recorte. Outras variantes continuam manuais quando comprovadas ou bloqueadas; não se alargam os recortes nonunique nem PostgreSQL UUID. [Evidência focada](TESTING.md#sql-guid-focal).

<a id="índice-unique-composto-sql-server-em-validação"></a>

### Índice UNIQUE composto SQL Server — validado em bancada

Recorte validado em bancada: um único índice UNIQUE nonclustered autónomo novo, exatamente duas colunas `int` nativas distintas já `NOT NULL` nos dois endpoints, ambas ASC e com ordem de chaves exata. Heap ordinária equivalente independente SQL Server 2022, owner dbo herdado, sem outros índices, constraints, ACL de coluna, dependências adicionais, filtro, INCLUDE ou opções especiais. `IGNORE_DUP_KEY=OFF`. Duplicados do tuplo completo provocam rollback; valores repetidos numa única coluna não são, por si sós, duplicados do tuplo. O SQL revisto e descarregado explicita esta semântica e não altera as colunas nem os dados.

Mantêm-se as guardas existentes de identidade física dos endpoints, writer distinto com ALTER legítimo, revisão individual, bloqueios, metadata independente, triggers DDL, pós-condições exatas do índice e heap e catálogo não selecionado. Outros comprimentos de chave, qualquer chave nullable, DESC, outros tipos ou variantes especiais continuam manuais ou bloqueados; não se altera a política nullable simples validada. [Evidência F1](TESTING.md#validação-integral-f1).

<a id="índice-unique-inteiro-sql-server-em-validação"></a>

### Índice UNIQUE inteiro SQL Server — validado em bancada

Recorte validado: uma única coluna nativa `smallint` ou `bigint` já NOT NULL, ASC, demais colunas int, sem conversão, dependências, defaults ou opções especiais. Mesmas guardas do UNIQUE independente, com dimensões nativas confirmadas. Fixture descartável `BLUEGATE_SQL_UNIQUE_INDEX_ONLY=1` estendida para dados e catálogo preservados, duplicados/rollback e seleção. [Evidência F1](TESTING.md#validação-integral-f1).

<a id="índice-unique-desc-sql-server-em-validação"></a>

### Índice UNIQUE DESC SQL Server — validado em bancada

Apenas uma chave nativa int, smallint ou bigint já NOT NULL, com direção DESC observada e preservada na revisão, SQL tipado e pós-condições de catálogo. SQL Server não oferece especificação independente da posição dos NULL; nenhum recorte nullable ou composto DESC é habilitado. Mesmas verificações de identidade, independência, writer, locks, dados e rollback do índice UNIQUE. Fixture `BLUEGATE_SQL_UNIQUE_INDEX_ONLY=1` estendida; ensaio real aprovado no recorte. [Evidência F1](TESTING.md#validação-integral-f1).

## Criar view simples

- **SQL Server:** apenas CREATE de view nova de projeção direta simples, tabela ordinária equivalente existente no mesmo schema, definição/referências comprovadas.
- **PostgreSQL 17:** uma view nova de projeção direta de uma ou mais colunas `int4` distintas, heap equivalente no mesmo schema, owner ordinário, namespaces e ACL comprovados. Sem alias, função, cast, join, filtro, agregação ou opções especiais.

Não abrange substituir views existentes, copiar grants ou alterar forma de saída. [Detalhe técnico](CAPABILITY-DETAILS.md#1-estrutura-ddl).

## Criar enum independente

- **PostgreSQL 17:** um único enum novo independente, schema já existente equivalente, labels ordenados, array implícito, namespace e ausência de dependências/colisões comprovados; papel ordinário equivalente e writer distinto proprietário revisto. Sem copiar ownership/ACL, nem alterar/remover enum ou sincronizar dados custom. Outros recortes têm linhas próprias.
- **SQL Server:** enum PostgreSQL não se aplica.

[Limites específicos de enum](DOCKER-CATALOG-SUPPORT.md#enum-postgresql--limites-específicos).

## Comparar dados de uma tabela

- **Ambos os motores:** uma tabela de cada vez, estrutura, tipo, nullability e collation compatíveis. Alinhamento por chave inequívoca; NULL, valor vazio e ausência de linha são distintos. Sem chave válida, esquema incompatível ou tipos especiais não comprovados, não se promete alinhamento de linhas; vê-se relatório/contagens quando possível.

[Dados](CAPABILITY-DETAILS.md#2-dados-dml).

## Chave de comparação

- **Ambos os motores:** deteção de PK/UNIQUE estável, enforced, não-null e com colunas/tipos compatíveis em ambos os lados. A chave composta é suportada no recorte comprovado.
- A chave indicada manualmente exige validação de unicidade e ausência de NULL nos dois snapshots; até 32 colunas na Web. Não se assume uma constraint persistente ou correspondência por ordinal.

[Dados](CAPABILITY-DETAILS.md#2-dados-dml).

## Tipos de dados comparáveis

- **Ambos os motores:** subconjuntos de tipos nativos verificados pelo provider: inteiros, decimal/numeric, money, booleanos, textos, binários, GUID/UUID, datas, timestamps/time e ponto flutuante suportados. Tipo, precisão, representação canónica e collation têm de ser compatíveis; nem todo tipo comparável é elegível para chave. Texto/agrupamento por chave byte-exact, colisões equivalentes na BD verificadas.
- Valores custom/spatial/array/domain e masked/encrypted/hidden fora do subconjunto não são automaticamente comparáveis; limites de tamanho também se aplicam.

[Dados](CAPABILITY-DETAILS.md#2-dados-dml) · [Volume e limites](#volume-e-paginação).

## Comparar JSON nativo

- **PostgreSQL:** `json`/`jsonb` dentro do subconjunto de dados suportados, tabela/chave e valores compatíveis.
- **SQL Server:** não compara JSON nativo semanticamente nesta edição; JSON armazenado em texto suportado pode ser comparado como texto.

[Dados](CAPABILITY-DETAILS.md#2-dados-dml).

## Volume e paginação

- **Ambos os motores:** spool efémero, Web com quota 1–2048 MiB e reserva livre de 2 GiB, páginas 25/50/100; CLI 1–32768 MiB conforme espaço. Limites por célula binária superior a 4 MiB, texto superior a 1 Mi-caracter e linha superior a 8 MiB param com erro seguro sem truncar.
- Não existe garantia de volume arbitrário ou SLA; volume e recursos disponíveis condicionam comparação.

[Dados](CAPABILITY-DETAILS.md#2-dados-dml).

## Inserir linhas em falta

- **Ambos os motores:** tabela compatível, chave e dados elegíveis, verifica ausência da linha, dependências e número esperado de linhas. Identity/serial/generated não são elegíveis para inserção automática fora da política comprovada. Não aplicar com cascatas, triggers/RLS ou dependências invisíveis não comprovadas.

[Dados e aplicação](DOCKER-CATALOG-SUPPORT.md#dados-ambos-os-motores).

## Atualizar células selecionadas

- **Ambos os motores:** tabela compatível, chave inequívoca, valores e células selecionadas elegíveis; valores originais, fingerprints, permissões, locks e dependências revalidados. Não altera chaves, identity ou generated arbitrariamente nem células não selecionadas. Sem efeitos indiretos não comprovados.

[Dados e aplicação](DOCKER-CATALOG-SUPPORT.md#dados-ambos-os-motores).

## Eliminar linhas exclusivas

- **Ambos os motores:** tabela compatível, chave e linha elegíveis, opção e confirmação destrutivas adicionais, metadata e dependências seguras, número esperado de linhas. Cascatas, SET NULL/DEFAULT, filhos invisíveis, RLS ou triggers de efeito desconhecido impedem aplicação automática.

[Dados e aplicação](DOCKER-CATALOG-SUPPORT.md#dados-ambos-os-motores).

## Exportar DML de risco

- **Ambos os motores:** pode exportar SQL/parâmetros verificáveis somente quando o plano e a operação forem efetivamente comprovados; casos de risco continuam para revisão/execução manual, nunca aplicação automática por esta linha. Metadata insuficiente ou SQL não comprovado pode impedir mesmo a exportação. Não fabricar uma correspondência de linhas.

[Dados e aplicação](DOCKER-CATALOG-SUPPORT.md#dados-ambos-os-motores).

**Manutenção:** quando o recorte comprovado muda, atualizar a matriz rápida, esta secção restritiva, o detalhe técnico, os testes e a checklist do [roadmap](ROADMAP.md) no mesmo changeset. Não converter um Não que apenas gera SQL ou deteta num Sim de escrita sem prova de aplicação.
