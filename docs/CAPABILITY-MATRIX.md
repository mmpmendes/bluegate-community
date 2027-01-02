# Matriz de capacidades — Bluegate Community

> **F1 — lote integrado:** a [PR #48](https://github.com/mmpmendes/bluegate-community/pull/48) foi integrada na main. Os recortes identificados como funcionais continuam sujeitos aos limites por operação. [Validação e limites do lote](F1-DRAFT-REVIEW.md). A integração não significa conclusão da fase, publicação de imagem ou validação de falhas físicas de rede/concorrência.

> **F1-03 — candidato local:** os recortes adicionais de operações sobre colunas assinalados nas restrições foram qualificados no percurso normal Web em árvores específicas. Não são uma release nem uma PR integrada; dependem ainda da regressão integral e CI da árvore final. [Provas e estado por recorte](F1-03-COLUMN-OPERATIONS-EVIDENCE.md).

**Estado atual ≠ objetivo final.** As colunas SQL Server e PostgreSQL mostram o que está validado hoje; a coluna **Alvo** indica em que fase do [roadmap](ROADMAP.md) queremos concluir a funcionalidade esperada. O objetivo é implementar **todas as operações no âmbito**, incluindo as que hoje estão restritas, só geram SQL, só detetam diferenças ou não estão implementadas, e não simplesmente aumentar o número de células verdes.

- **Comparar:** estrutura (DDL) e dados, entre bases do mesmo motor.
- **Selecionar e rever:** escolher diferenças individualmente, analisar riscos e pré-visualizar o SQL exato.
- **Aplicar:** nas operações de escrita com ✅ Sim ou 🟡 Sim, com restrições, se o plano cumprir todas as condições de segurança. Uma operação de leitura ou seleção disponível não autoriza escrita.

## Legenda

**Esta operação funciona hoje?**

| Estado | O que significa |
|---|---|
| ✅ **Sim** | A operação indicada funciona, com as guardas gerais de segurança aplicáveis. |
| 🟡 **Sim, com restrições** | A operação indicada funciona dentro do subconjunto indicado no link da célula. |
| ❌ **Não — só gera SQL** | Não executa a operação; gera SQL nos casos elegíveis para revisão e execução manual pelo operador. |
| ❌ **Não — só deteta** | Não realiza a operação completa indicada; só mostra metadados, diferenças, contagens ou estado indeterminado quando observáveis (inventário/relatório). Não gera nem aplica SQL para essa operação. |
| ❌ **Não** | A operação ainda não está implementada. A fase-alvo identifica a lacuna. |
| — **Não aplicável** | A operação não se aplica a esse motor. |
| — **Fora do âmbito** | Decisão explícita de não incluir esta funcionalidade no âmbito atual do projeto. |

Nas operações de escrita, Sim significa que o Bluegate pode aplicar a alteração no destino após revisão, aprovação e verificações de segurança. Nas operações de leitura, seleção, exportação ou interface, Sim significa que a própria funcionalidade indicada funciona. Os links nas células 🟡 levam às [restrições por operação e motor](CAPABILITY-RESTRICTIONS.md).

**Ambiente atualmente validado:** SQL Server 2022 e PostgreSQL 17, Web/Docker Linux x86-64, com bases sintéticas. SQL Server 2025 é reconhecido pelo catálogo, mas ainda não foi retestado nesta evolução. Outras versões SQL Server: apenas inventário quando a leitura é possível. A cobertura atual não certifica igualdade global nem todos os objetos; a evolução de cobertura está no alvo.

As condições resumidas na coluna da operação não substituem o plano de elegibilidade. Para decidir sobre uma base concreta, consulta o [detalhe de capacidades](CAPABILITY-DETAILS.md), a [cobertura técnica por motor](DOCKER-CATALOG-SUPPORT.md) e os [testes](TESTING.md). **As linhas não representam uma percentagem de conclusão.** Sim e Sim, com restrições indicam cobertura atual comprovada para a operação indicada, não que toda a família esteja completa. Quando a linha descreve uma classe mais ampla do que o recorte atualmente testado, essa lacuna continua no roadmap. As funcionalidades deliberadamente fora do âmbito estão separadas no final. Não aplicável é reservado às operações que não se aplicam a um dos motores; Fora do âmbito identifica decisões de produto, não lacunas por completar.

## Fases-alvo

| Alvo | Cobertura esperada |
|---|---|
| F1 | DDL essencial: schemas, tabelas, colunas, defaults, chaves e índices ordinários. |
| F2 | DDL completo: sequências, alterações/remoções, módulos, tipos, objetos especiais, segurança e planos estruturais complexos. |
| F3 | Dados: comparação e aplicação seletiva, tipos e relações avançados, planos de múltiplas tabelas. |
| F4 | Compatibilidade, escala, utilização, instalação e validação transversal. |

Para as operações de escrita, o alvo é uma operação funcional que pode ser planeada, revista e aplicada com os controlos e decisões explícitas necessários. Um caso complexo exige desenho e testes; não se considera concluído por haver apenas inventário ou por existir SQL manual para um subconjunto. A segurança não se contorna: operações sem identidade, autorização, metadados ou dependências comprováveis devem continuar bloqueadas até se resolver o requisito.

## 1. Estrutura (DDL)

### Schemas e sequências

| Operação esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Comparar objetos de origem e destino pelo catálogo | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#comparar-estrutura-e-dados) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#comparar-estrutura-e-dados) | F1 |
| Criar schema vazio independente, owner = writer elegível | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-schema-vazio-independente) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-schema-vazio-independente) | F1 |
| Criar schema dbo-owned elegível (SQL Server) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-schema-vazio-independente) | — Não aplicável | F1 |
| Criar ou completar schemas com conteúdo e dependências ordinárias | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-schema-composto-sql-server) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-schema-postgresql-com-uma-tabela) | F1 |
| Alterar owner, permissões ou configuração de schema existente | ❌ Não — só deteta | ❌ Não — só deteta | F2 |
| Criar sequência inteira independente | ❌ Não — só gera SQL | ❌ Não — só gera SQL | F2 |
| Criar sequência de outros tipos numéricos admitidos pelo motor | ❌ Não — só deteta | — Não aplicável | F2 |
| Alterar configuração de sequência existente sem manipular contador vivo | ❌ Não — só gera SQL | ❌ Não — só deteta | F2 |
| Sincronizar estado de contador vivo (sequence, identity ou serial), com plano explícito | ❌ Não | ❌ Não | F2 |
| Reiniciar/reseed contador de forma controlada | ❌ Não | ❌ Não | F2 |

### Tabelas e colunas

| Operação esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Criar tabela ordinária simples em schema existente | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-tabela-ordinária-simples) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-tabela-ordinária-simples) | F1 |
| Criar tabela simples com PK elegível | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-tabela-simples-com-pk-ou-unique) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-tabela-simples-com-pk-ou-unique) | F1 |
| Criar tabela simples com constraint UNIQUE elegível | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-tabela-simples-com-pk-ou-unique) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-tabela-simples-com-pk-ou-unique) | F1 |
| Criar tabela nova com IDENTITY inteiro/DEFAULT/CHECK nomeados | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-tabela-composta-sql-server) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-tabela-composta-postgresql) | F1 |
| Criar tabela com dependências adicionais e estrutura complexa | ❌ Não — só deteta | ❌ Não — só gera SQL | F2 |
| Adicionar coluna ou sufixo ordinal contíguo nullable, sem DEFAULT ou geração | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#adicionar-coluna-nullable-simples) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#adicionar-coluna-nullable-simples) | F1 |
| Reconstrução para inverter a ordem ordinal de duas colunas | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#reconstrucao-ordinal-sql-server) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#reconstrucao-ordinal-postgresql) | F1 |
| Criar coluna computed/generated, com dependências da expressão | ❌ Não — só deteta | ❌ Não — só deteta | F2 |
| Adicionar coluna NOT NULL com DEFAULT literal e efeito histórico revisto (SQL individual e sufixos finitos/mistos comprovados; PG sufixos qualificados) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#adicionar-coluna-obrigatória-com-default-sql-server) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#adicionar-coluna-obrigatória-com-default-postgresql) | F1 |
| Adicionar coluna nullable com DEFAULT apenas para omissões futuras (histórico NULL) | [🟡 Sim, individual e sufixos finitos/mistos comprovados](CAPABILITY-RESTRICTIONS.md#adicionar-coluna-obrigatória-com-default-sql-server) | [🟡 Sim, intenção explícita e recorte comprovado](CAPABILITY-RESTRICTIONS.md#adicionar-coluna-obrigatória-com-default-postgresql) | F1 |
| Adicionar coluna nullable com DEFAULT e efeito histórico literal explícito | [🟡 Sim, WITH VALUES explícito em recorte individual](CAPABILITY-RESTRICTIONS.md#adicionar-coluna-obrigatória-com-default-sql-server) | [🟡 Sim, sufixos qualificados](CAPABILITY-RESTRICTIONS.md#adicionar-coluna-obrigatória-com-default-postgresql) | F1 |
| Adicionar várias colunas DEFAULT (sufixo ordenado) | [🟡 Recortes finito, misto não-MAX e MAX específico qualificados](CAPABILITY-RESTRICTIONS.md#adicionar-coluna-obrigatória-com-default-sql-server) | [🟡 Coortes ordinárias e misto qualificado](CAPABILITY-RESTRICTIONS.md#adicionar-coluna-obrigatória-com-default-postgresql) | F1 |
| Adicionar coluna ou sufixo ordinal NOT NULL sem DEFAULT a tabela genuinamente vazia | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#adicionar-coluna-nullable-simples) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#adicionar-coluna-nullable-simples) | F1 |
| Aumentar tamanho/capacidade de coluna (widening) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#alargamento-varchar-nullable-sql-server) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#alargamento-varchar-postgresql) | F1 |
| Reduzir tamanho de coluna com prova de valores e dependências | ❌ Não — só deteta | ❌ Não — só deteta | F2 |
| Converter tipo de coluna com estratégia de conversão revista | ❌ Não — só deteta | ❌ Não — só deteta | F2 |
| Alterar collation com validação de valores e dependências | ❌ Não — só deteta | ❌ Não — só deteta | F2 |
| Relaxar NOT NULL → NULL sem converter tipo | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#relaxar-not-null) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#relaxar-not-null) | F1 |
| Apertar NULL → NOT NULL em coluna existente, sem preencher valores | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#apertar-not-null) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#apertar-not-null) | F1 |
| Alterar NULL ↔ NOT NULL com ACL explícita legítima | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#alterar-nullability-com-acl-explícita) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#alterar-nullability-com-acl-explícita-postgresql) | F1 |
| Preencher NULL com DEFAULT existente e impor NOT NULL | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#preencher-null-com-default-existente) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#preencher-null-com-default-existente) | F1 |
| Usar tipos de coluna nativos ordinários em DDL tipado | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#tipos-nativos-em-ddl) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#tipos-nativos-em-ddl) | F1 |

### Defaults e chaves (tabelas existentes)

| Operação esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Criar DEFAULT literal elegível em coluna sem default (PG: int4 não negativo) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-default-literal) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-default-literal) | F1 |
| Criar DEFAULT com outras expressões/funções válidas | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-default-com-expressão-sql-server) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-default-com-função-postgresql) | F1 |
| Alterar DEFAULT existente | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#alterar-default-existente) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#alterar-e-remover-default-postgresql) | F1 |
| Remover DEFAULT existente | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#remover-default-nomeado-sql-server) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#alterar-e-remover-default-postgresql) | F1 |
| Criar CHECK nomeado e validado (PG: integer ≥ literal não negativo) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-check-nomeado) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-check-nomeado) | F1 |
| Criar CHECK com outros predicados válidos | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-check-com-outros-predicados-sql-server) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-check-com-outros-predicados-postgresql) | F1 |
| Criar PRIMARY KEY lógica (SQL Server: nonclustered) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-pk-ou-unique-em-tabela-existente) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#pk-postgresql-em-validação) | F1 |
| Criar PRIMARY KEY lógica independente sobre uma coluna PostgreSQL int4 já NOT NULL | — Não aplicável | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#pk-postgresql-em-validação) | F1 |
| Criar constraint UNIQUE independente numa coluna int já NOT NULL (SQL Server: nonclustered) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-pk-ou-unique-em-tabela-existente) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-pk-ou-unique-em-tabela-existente) | F1 |
| Criar outras constraints UNIQUE ordinárias (SQL Server: nonclustered) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-pk-ou-unique-em-tabela-existente) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#unique-composto-postgresql) | F1 |
| Criar PRIMARY KEY clustered (SQL Server) / preferência e reorganização pontual (PG) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-pk-clustered-sql-server) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#clustering-nativo-postgresql) | F1 |
| Criar constraint UNIQUE clustered (SQL Server) / preferência e reorganização pontual (PG) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-pk-clustered-sql-server) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#clustering-nativo-postgresql) | F1 |
| Criar FK NO ACTION com constraint UNIQUE referenciada já existente (PG: simples ou composta elegível) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-fk-no-action) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-fk-no-action) | F1 |
| Criar FK NO ACTION com PK referenciada já existente (PG: simples ou composta elegível) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-fk-no-action) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-fk-no-action) | F1 |
| Criar FK NO ACTION com índice UNIQUE autónomo referenciado já existente (PG: só FK simples) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-fk-no-action) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-fk-no-action) | F1 |
| Criar FK com CASCADE/SET NULL/SET DEFAULT, com efeitos revistos | ❌ Não — só deteta | ❌ Não — só gera SQL | F2 |
| Criar FK auto-referente, com dependências revistas | ❌ Não — só deteta | ❌ Não — só gera SQL | F2 |
| Criar outras FK válidas (com validação de restrições e dependências) | ❌ Não — só deteta | ❌ Não — só gera SQL | F2 |
| Criar FK com chave referenciada inicialmente não comprovada (recolher prova) | ❌ Não — só deteta | ❌ Não — só deteta | F2 |
| Alterar/substituir constraint existente com plano de dependências | ❌ Não — só deteta | ❌ Não — só deteta | F2 |

> No PostgreSQL 17, a FK elegível referencia uma constraint UNIQUE, uma PK ou um btree UNIQUE autónomo já presente e equivalente nas duas bases. A [FK composta sobre PK ou constraint UNIQUE](CAPABILITY-RESTRICTIONS.md#fk-composta-postgresql-17) está validada no recorte de colunas int4 distintas, com ordem e correspondência comprovadas (ensaios de duas e três colunas). As operações simples mantêm o recorte anterior. O índice autónomo só serve para FK simples. Exige colunas int4 já NOT NULL, duas heaps independentes e prova de catálogo. Selecionar a FK aplica apenas a constraint nova. As variantes por validar continuam manuais ou bloqueadas. [Evidência de validação deste recorte](TESTING.md#validação-exata-de-fk-composta-postgresql-17).

### Índices autónomos (não associados a PK/constraint)

| Operação esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Criar índice ordinário não único (nonclustered/btree; sem filtro ou INCLUDE) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-índice-não-unique) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-índice-não-unique) | F1 |
| Criar índice UNIQUE autónomo numa coluna int já NOT NULL | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-índice-unique-autónomo) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-índice-unique-autónomo) | F1 |
| Criar índice UNIQUE autónomo numa coluna GUID/UUID nativa já NOT NULL | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#guid-sql-server-2022) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-índice-unique-autónomo) | F1 |
| Criar índice UNIQUE autónomo de uma coluna int nullable com política de NULL verificada | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-índice-unique-autónomo) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-índice-unique-autónomo) | F1 |
| Criar índice UNIQUE autónomo composto em colunas int com ordenação padrão | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#índice-unique-composto-sql-server-em-validação) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-índice-unique-autónomo) | F1 |
| Criar índice UNIQUE autónomo em smallint ou bigint com ordenação padrão | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#índice-unique-inteiro-sql-server-em-validação) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-índice-unique-autónomo) | F1 |
| Criar índice UNIQUE autónomo com DESC e posição explícita dos NULL quando suportada pelo motor | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#índice-unique-desc-sql-server-em-validação) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-índice-unique-autónomo) | F1 |
| Criar outros índices ordinários (incl. filtro, INCLUDE ou expressão, conforme o motor) | ❌ Não — só gera SQL | ❌ Não — só gera SQL | F2 |
| Criar índices especiais fora das classes ordinárias | ❌ Não — só deteta | ❌ Não — só deteta | F2 |
| Alterar/substituir índice existente com plano revisto | ❌ Não — só deteta | ❌ Não — só deteta | F2 |

### Views, funções, procedures e triggers

| Operação esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Criar view nova de projeção direta simples (PG: colunas int4) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-view-simples) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-view-simples) | F2 |
| Criar views com joins, filtros e outras expressões válidas | ❌ Não — só gera SQL | ❌ Não — só gera SQL | F2 |
| Alterar view existente sem mudança da forma de saída | ❌ Não — só gera SQL | ❌ Não — só gera SQL | F2 |
| Alterar forma de saída de view com plano de dependências | ❌ Não — só deteta | ❌ Não — só deteta | F2 |
| Criar função escalar (PG: SQL-standard RETURN) | ❌ Não — só gera SQL | ❌ Não — só gera SQL | F2 |
| Criar outras funções escalares PostgreSQL (corpo texto, PL/pgSQL) | — Não aplicável | ❌ Não — só deteta | F2 |
| Criar função de tabela | ❌ Não — só gera SQL | ❌ Não — só deteta | F2 |
| Criar procedure | ❌ Não — só gera SQL | ❌ Não — só deteta | F2 |
| Alterar procedure existente | ❌ Não — só gera SQL | ❌ Não — só deteta | F2 |
| Criar trigger de tabela AFTER | ❌ Não — só gera SQL | ❌ Não — só deteta | F2 |
| Criar outros triggers suportados pelo motor | ❌ Não — só deteta | ❌ Não — só deteta | F2 |
| Alterar trigger existente fora do recorte comprovado | ❌ Não — só deteta | ❌ Não — só deteta | F2 |
| Alterar/substituir funções existentes | ❌ Não — só gera SQL | ❌ Não — só deteta | F2 |

### Tipos especiais

| Operação esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Criar enum novo independente (PostgreSQL) | — Não aplicável | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#criar-enum-independente) | F2 |
| Criar enum com dependências elegíveis (PostgreSQL) | — Não aplicável | ❌ Não — só gera SQL | F2 |
| Adicionar coluna enum direta nullable sem default (PostgreSQL) | — Não aplicável | ❌ Não — só gera SQL | F2 |
| Adicionar coluna enum com default ou NOT NULL (PostgreSQL) | — Não aplicável | ❌ Não — só deteta | F2 |
| Adicionar labels a enum existente, mantendo ordem (PostgreSQL) | — Não aplicável | ❌ Não — só gera SQL | F2 |
| Remover ou reordenar labels, renomear/remover enum (PostgreSQL) | — Não aplicável | ❌ Não — só deteta | F2 |
| Criar outros tipos custom, arrays, domains, UDT, spatial/XML/vector (quando aplicáveis) | ❌ Não — só deteta | ❌ Não — só deteta | F2 |
| Alterar outros tipos custom com migração de dados/dependências | ❌ Não — só deteta | ❌ Não — só deteta | F2 |

### Remoções (DROP)

Hoje, nas linhas SQL Server assinaladas **Não — só gera SQL**, aplica-se exclusivamente a classe independente comprovada; PostgreSQL usa **RESTRICT** nos casos exportáveis. Ainda não existe DROP DDL automático. Alvo: remoções controladas em planos de dependências e aprovação destrutiva, não CASCADE indiscriminado.

| Operação esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Remover schema vazio (SQL Server: hoje dbo elegível) | ❌ Não — só gera SQL | ❌ Não — só gera SQL | F2 |
| Remover sequência independente | ❌ Não — só gera SQL | ❌ Não — só gera SQL | F2 |
| Remover view ordinária sem dependentes incompatíveis | ❌ Não — só gera SQL | ❌ Não — só gera SQL | F2 |
| Remover tabela ordinária elegível | ❌ Não — só deteta | ❌ Não — só gera SQL | F2 |
| Remover coluna elegível | ❌ Não — só deteta | ❌ Não — só gera SQL | F2 |
| Remover constraint elegível | ❌ Não — só deteta | ❌ Não — só gera SQL | F2 |
| Remover índice elegível | ❌ Não — só deteta | ❌ Não — só gera SQL | F2 |
| Aplicar remoções DDL revistas, com dependências e aprovação destrutiva | ❌ Não | ❌ Não | F2 |
| Remover schema com objetos através de plano explícito de dependências | ❌ Não — só deteta | ❌ Não — só gera SQL | F2 |
| Remover rotinas e triggers através de plano de dependências | ❌ Não — só deteta | ❌ Não — só deteta | F2 |
| Remover outros tipos custom através de plano de dependências | ❌ Não — só deteta | ❌ Não — só deteta | F2 |

### Outros objetos e sincronização estrutural

| Operação esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Comparar e sincronizar partições e estruturas físicas especiais | ❌ Não — só deteta | ❌ Não — só deteta | F2 |
| Comparar e sincronizar tabelas temporais/ledger (quando aplicáveis) | ❌ Não — só deteta | ❌ Não — só deteta | F2 |
| Comparar e sincronizar foreign tables (quando aplicáveis) | ❌ Não — só deteta | ❌ Não — só deteta | F2 |
| Comparar e sincronizar materialized views ou equivalentes (quando aplicáveis) | ❌ Não — só deteta | ❌ Não — só deteta | F2 |
| Comparar e sincronizar RLS e políticas de segurança | ❌ Não — só deteta | ❌ Não — só deteta | F2 |
| Comparar roles, users, policies, ownership e grants | ❌ Não — só deteta | ❌ Não — só deteta | F2 |
| Sincronizar logins/roles, permissões, ownership e grants com aprovação explícita | ❌ Não | ❌ Não | F2 |
| Sincronizar todo o esquema através de plano explícito e dependências | ❌ Não | ❌ Não | F2 |

Hoje não há aplicação automática para funções, procedures ou triggers novos; a exportação é restrita a definições verificadas. As restantes classes ainda são lacunas F2, aplicáveis apenas quando a implementação e prova existirem.

A edição não inclui DacFx. Um trigger DDL/event trigger ativo, metadados incompletos, dependências ou identidade física não comprovadas podem impedir a aplicação. A inexistência de SQL selecionável não significa que não existam diferenças.

## 2. Dados (DML)

### Comparação e seleção

| Operação esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Comparar uma tabela compatível | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#comparar-dados-de-uma-tabela) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#comparar-dados-de-uma-tabela) | F3 |
| Identificar linhas iguais/diferentes e exclusivas de cada lado | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#comparar-dados-de-uma-tabela) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#comparar-dados-de-uma-tabela) | F3 |
| Detetar PK/UNIQUE estável, incluindo chave composta | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#chave-de-comparação) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#chave-de-comparação) | F3 |
| Indicar manualmente chave de comparação | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#chave-de-comparação) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#chave-de-comparação) | F3 |
| Comparar tabela sem chave válida (hoje relatório, alvo: estratégia de alinhamento explícita) | ❌ Não — só deteta | ❌ Não — só deteta | F3 |
| Comparar dados de esquemas incompatíveis com mapeamento revisto | ❌ Não — só deteta | ❌ Não — só deteta | F3 |
| Comparar dados em estruturas especiais | ❌ Não — só deteta | ❌ Não — só deteta | F3 |
| Comparar inteiros, decimal/numeric, money, booleanos suportados | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#tipos-de-dados-comparáveis) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#tipos-de-dados-comparáveis) | F3 |
| Comparar texto, binário, GUID/UUID suportados | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#tipos-de-dados-comparáveis) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#tipos-de-dados-comparáveis) | F3 |
| Comparar datas, timestamps/time e ponto flutuante suportados | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#tipos-de-dados-comparáveis) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#tipos-de-dados-comparáveis) | F3 |
| Comparar JSON nativo (PG: json/jsonb) | ❌ Não — só deteta | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#comparar-json-nativo) | F3 |
| Comparar valores de tipos custom, arrays/domains e spatial | ❌ Não — só deteta | ❌ Não — só deteta | F3 |
| Comparar dados masked/encrypted/hidden pelas interfaces e autorizações legítimas | ❌ Não — só deteta | ❌ Não — só deteta | F3 |
| Selecionar uma linha ou só uma célula | ✅ Sim | ✅ Sim | F3 |
| Paginar e comparar volumes sem carregar toda a grelha | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#volume-e-paginação) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#volume-e-paginação) | F3 |

### Aplicar ou exportar diferenças

| Operação esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Inserir linhas em falta, quando elegíveis | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#inserir-linhas-em-falta) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#inserir-linhas-em-falta) | F3 |
| Atualizar células selecionadas, quando elegíveis | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#atualizar-células-selecionadas) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#atualizar-células-selecionadas) | F3 |
| Eliminar linhas exclusivas, com revisão destrutiva | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#eliminar-linhas-exclusivas) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#eliminar-linhas-exclusivas) | F3 |
| Inserir preservando identity/serial com estratégia de contador | ❌ Não — só gera SQL | ❌ Não — só gera SQL | F3 |
| Alterar chave ou identity por migração coordenada e revista | ❌ Não | ❌ Não | F3 |
| Sincronizar valores de coluna generated através de definição/recomputação | ❌ Não | ❌ Não | F3 |
| Aplicar DML com cascatas, triggers/RLS, efeitos e dependências comprovados | ❌ Não | ❌ Não | F3 |
| Aplicar sincronização seletiva de múltiplas tabelas, respeitando dependências | ❌ Não | ❌ Não | F3 |
| Exportar DML de risco apenas quando o SQL estiver comprovado | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#exportar-dml-de-risco) | [🟡 Sim, com restrições](CAPABILITY-RESTRICTIONS.md#exportar-dml-de-risco) | F3 |
| Exportar SQL/JSON verificável para revisão manual | ✅ Sim | ✅ Sim | F3 |
| Sincronizar todas as tabelas num plano explícito aprovado | ❌ Não | ❌ Não | F3 |
| Resolver conflitos em massa segundo estratégia explícita e revista | ❌ Não | ❌ Não | F3 |

Hoje é uma tabela de cada vez; tipos, chave, tamanhos e quota de armazenamento têm limites. A F3 inclui planos de múltiplas tabelas com validação de dependências. JSON guardado em texto SQL Server pode comparar-se como texto, não semanticamente como JSON. A [secção de dados no detalhe](CAPABILITY-DETAILS.md#2-dados-dml) preserva as condições exatas, incluindo quotas, paginação e limites por célula/linha.

## 3. Utilização, segurança e instalação

| Funcionalidade esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Dois painéis, filtros Tudo / Iguais / Diferentes | ✅ Sim | ✅ Sim | F4 |
| Interface Web responsiva, detalhe, paginação e tema | ✅ Sim | ✅ Sim | F4 |
| Pré-visualizar SQL integral antes de aplicar | ✅ Sim | ✅ Sim | F4 |
| Validar identidade física, com writer separado | ✅ Sim | ✅ Sim | F4 |
| Validar TLS normal (exceção de laboratório restrita) | ✅ Sim | ✅ Sim | F4 |
| Autenticação Microsoft Entra/Azure no perfil SQL Server | ❌ Não | — Não aplicável | F4 |
| Aprovar plano de uso único, hash, prazo e confirmação de backup | ✅ Sim | ✅ Sim | F4 |
| Transação, locks, rollback e tratamento de COMMIT desconhecido | ✅ Sim | ✅ Sim | F4 |
| Pedir cancelamento e recomparar | ✅ Sim | ✅ Sim | F4 |
| Sessão efémera, inatividade, fecho e revogação | ✅ Sim | ✅ Sim | F4 |
| Histórico temporário de operações | ✅ Sim | ✅ Sim | F4 |
| CLI para comparar e gerar planos | ✅ Sim | ✅ Sim | F4 |
| Docker/Linux x86-64 local (construção a partir do código) | ✅ Sim | ✅ Sim | F4 |
| Cliente desktop/instalador nativo Windows/macOS (packaging futuro) | ❌ Não | ❌ Não | F4 |
| Validar SQL Server 2025 e outras versões SQL Server | ❌ Não — só deteta | — Não aplicável | F4 |
| Validar outras versões PostgreSQL | — Não aplicável | ❌ Não | F4 |
| Construir e validar artefactos de instalação por plataforma | ❌ Não | ❌ Não | F4 |

### Fora do âmbito atual (decisões deliberadas)

Estas linhas são limites do projeto, não metas por cumprir nesta edição. Mantêm-se visíveis e só mudam mediante decisão de âmbito. A distribuição de binários/imagens é decisão adicional: preparar e validar packaging faz parte de F4; publicar requer autorização específica.

| Operação | SQL Server | PostgreSQL |
|---|---|---|
| Serviço Internet multiutilizador, autenticação de contas, utilizadores não confiáveis | — Fora do âmbito | — Fora do âmbito |
| Migrar entre SQL Server e PostgreSQL | — Fora do âmbito | — Fora do âmbito |
| Executar SQL arbitrário, reconstrução nativa sem prova ou DROP CASCADE indiscriminado | — Fora do âmbito | — Fora do âmbito |
| Contornar permissões, dependências invisíveis ou guardas de revisão para aplicar alterações | — Fora do âmbito | — Fora do âmbito |

O operador confirma backup e restauro; o Bluegate não faz backup autónomo. Não repetir se o estado de COMMIT for desconhecido. Sessão única, sem exposição a utilizadores não confiáveis. Para instalação e utilização, consulta o [guia ilustrado](USAGE.md); para os limites, o [detalhe de segurança](CAPABILITY-DETAILS.md#3-fluxo-de-utilização-segurança-e-disponibilidade) e [SECURITY.md](SECURITY.md).

## 4. O que falta / próximos passos

O [roadmap do Bluegate](ROADMAP.md) regista as quatro fases-alvo, com checklist de entrega e critérios de aceitação. **Todas as linhas com fase-alvo devem ficar funcionais.** Se a implementação só cobre parte de uma classe, manter a parte restante em aberto. Uma operação restrita ou assinalada com Não é trabalho a completar, planear e testar; não se considera concluída por estar documentada.

A evolução começa por DDL essencial, segue para cobertura DDL, dados avançados e validação/utilização. Migração entre motores e multiutilizador ficam fora do âmbito atual; construir e validar packaging está no plano futuro, publicar binários é uma decisão separada. A [evolução detalhada](CAPABILITY-DETAILS.md#4-evolução-esperada--sem-percentagens-ou-compromisso-de-datas) preserva o contexto anterior.

**Referências:** [roadmap](ROADMAP.md) · [detalhe de capacidades](CAPABILITY-DETAILS.md) · [matriz técnica DDL](DOCKER-CATALOG-SUPPORT.md) · [guia ilustrado](USAGE.md) · [segurança](SECURITY.md) · [testes](TESTING.md) · [distribuição](DISTRIBUTION.md).

> Manutenção: quando uma PR altera a cobertura, atualizar no mesmo changeset esta matriz, o detalhe correspondente e a checklist do [roadmap](ROADMAP.md), com estado e evidência dos testes/PR. Conservar um estado atual por motor e a fase-alvo. Dividir recortes quando necessário, sem retirar a lacuna maior nem marcar a classe completa por um recorte inicial. Não marcar uma operação de escrita como Sim (mesmo com restrições) sem aprovação, guardas, pós-condições, provas negativas e ensaios reais descartáveis. Atualizar o link e o respetivo limite nas [restrições por operação e motor](CAPABILITY-RESTRICTIONS.md). Não inferir cobertura a partir de SQL sintaticamente válido ou de testes unitários isolados.
