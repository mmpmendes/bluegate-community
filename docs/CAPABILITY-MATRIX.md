# Matriz de capacidades — Bluegate Community

**Estado atual ≠ objetivo final.** As colunas SQL Server e PostgreSQL mostram o que está validado hoje; a coluna **Alvo** indica em que fase do [roadmap](ROADMAP.md) queremos concluir a funcionalidade esperada. O objetivo é implementar **todas as operações no âmbito**, incluindo as que hoje estão em Inventário ou Não, e não simplesmente aumentar o número de células verdes.

- **Comparar:** estrutura (DDL) e dados, entre bases do mesmo motor.
- **Selecionar e rever:** escolher diferenças individualmente, analisar riscos e pré-visualizar o SQL exato.
- **Aplicar:** só as operações assinaladas como **Auto**, se o plano cumprir todas as condições de segurança.

## Legenda

| Estado | O que significa |
|---|---|
| ✅ **Auto** | Bluegate pode executar a alteração no destino, depois de revisão e aprovação, no subconjunto comprovado. |
| ✅ **Sim** | Funcionalidade de leitura, seleção, revisão, interface ou execução local disponível. Não significa autorização de escrita. |
| 🟡 **Manual** | Gera SQL para revisão e execução **manual pelo operador** quando elegível. Bluegate não o aplica automaticamente. |
| 👁 **Inventário** | Mostra diferenças, metadados, contagens ou estado indeterminado quando observáveis; não gera/aplica SQL para esse caso. |
| ❌ **Não** | Não suporta a operação descrita. |
| — **N/A** | Não se aplica a esse motor. |

**Ambiente atualmente validado:** SQL Server 2022 e PostgreSQL 17, Web/Docker Linux x86-64, com bases sintéticas. SQL Server 2025 é reconhecido pelo catálogo, mas ainda não foi retestado nesta evolução. Outras versões SQL Server: apenas inventário quando a leitura é possível. A cobertura atual não certifica igualdade global nem todos os objetos; a evolução de cobertura está no alvo.

As condições resumidas na coluna da operação não substituem o plano de elegibilidade. Para decidir sobre uma base concreta, consulta o [detalhe de capacidades](CAPABILITY-DETAILS.md), a [cobertura técnica por motor](DOCKER-CATALOG-SUPPORT.md) e os [testes](TESTING.md). **As linhas não representam uma percentagem de conclusão.** Auto e Sim indicam cobertura atual comprovada, não que toda a família esteja completa. Quando a linha descreve uma classe mais ampla do que o recorte atualmente testado, essa lacuna continua no roadmap. As funcionalidades deliberadamente fora do âmbito estão separadas no final. N/A aplica-se apenas quando o motor não possui a funcionalidade correspondente.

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
| Comparar objetos de origem e destino pelo catálogo | ✅ Sim | ✅ Sim | F1 |
| Criar schema vazio independente, owner = writer elegível | ✅ Auto | ✅ Auto | F1 |
| Criar schema dbo-owned elegível (SQL Server) | 🟡 Manual | — N/A | F1 |
| Criar outros schemas (com conteúdo, dependências ou owner diferente) | 👁 Inventário | 🟡 Manual | F1 |
| Alterar owner, permissões ou configuração de schema existente | 👁 Inventário | 👁 Inventário | F2 |
| Criar sequência inteira independente | 🟡 Manual | 🟡 Manual | F2 |
| Criar sequência de outros tipos numéricos admitidos pelo motor | 👁 Inventário | — N/A | F2 |
| Alterar configuração de sequência existente sem manipular contador vivo | 🟡 Manual | 👁 Inventário | F2 |
| Sincronizar estado de contador vivo (sequence, identity ou serial), com plano explícito | ❌ Não | ❌ Não | F2 |
| Reiniciar/reseed contador de forma controlada | ❌ Não | ❌ Não | F2 |

### Tabelas e colunas

| Operação esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Criar tabela ordinária simples em schema existente | ✅ Auto | ✅ Auto | F1 |
| Criar tabela simples com PK elegível | ✅ Auto | ✅ Auto | F1 |
| Criar tabela simples com constraint UNIQUE elegível | ✅ Auto | ✅ Auto | F1 |
| Criar tabela nova com IDENTITY inteiro/DEFAULT/CHECK nomeados | 🟡 Manual | 👁 Inventário | F1 |
| Criar tabela com dependências adicionais e estrutura complexa | 👁 Inventário | 🟡 Manual | F2 |
| Adicionar coluna simples nullable, sem default ou geração | ✅ Auto | ✅ Auto | F1 |
| Criar coluna computed/generated, com dependências da expressão | 👁 Inventário | 👁 Inventário | F2 |
| Adicionar coluna NOT NULL ou com default, incluindo migração de dados | 👁 Inventário | 👁 Inventário | F1 |
| Aumentar tamanho/capacidade de coluna (widening) | 🟡 Manual | 👁 Inventário | F1 |
| Reduzir tamanho de coluna com prova de valores e dependências | 👁 Inventário | 👁 Inventário | F2 |
| Converter tipo de coluna com estratégia de conversão revista | 👁 Inventário | 👁 Inventário | F2 |
| Alterar collation com validação de valores e dependências | 👁 Inventário | 👁 Inventário | F2 |
| Relaxar NOT NULL → NULL sem converter tipo | 🟡 Manual | ✅ Auto | F1 |
| Apertar NULL → NOT NULL em coluna existente | 👁 Inventário | ✅ Auto (uma coluna int4 PG17) | F1 |
| Usar tipos de coluna nativos ordinários em DDL tipado | ✅ Sim | ✅ Sim | F1 |

### Defaults e chaves (tabelas existentes)

| Operação esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Criar DEFAULT literal elegível em coluna sem default (PG: int4 não negativo) | ✅ Auto | ✅ Auto | F1 |
| Criar DEFAULT com outras expressões/funções válidas | 👁 Inventário | 🟡 Manual | F1 |
| Alterar DEFAULT existente | 👁 Inventário | 🟡 Manual | F1 |
| Remover DEFAULT existente | 👁 Inventário | 🟡 Manual | F1 |
| Criar CHECK nomeado e validado (PG: integer ≥ literal não negativo) | ✅ Auto | ✅ Auto | F1 |
| Criar CHECK com outros predicados válidos | 👁 Inventário | 🟡 Manual | F1 |
| Criar PRIMARY KEY lógica (SQL Server: nonclustered) | ✅ Auto | 🟡 Manual | F1 |
| Criar constraint UNIQUE independente numa coluna int já NOT NULL (SQL Server: nonclustered) | ✅ Auto | ✅ Auto | F1 |
| Criar outras constraints UNIQUE ordinárias (SQL Server: nonclustered) | ✅ Auto | 🟡 Manual | F1 |
| Criar PRIMARY KEY clustered ou equivalente físico em heap | 🟡 Manual | 👁 Inventário | F1 |
| Criar constraint UNIQUE clustered ou equivalente físico em heap | 🟡 Manual | 👁 Inventário | F1 |
| Criar FK NO ACTION com constraint UNIQUE referenciada já existente | ✅ Auto | ✅ Auto | F1 |
| Criar FK NO ACTION com PK referenciada já existente | ✅ Auto | ✅ Auto | F1 |
| Criar FK NO ACTION com índice UNIQUE autónomo referenciado já existente | ✅ Auto | ✅ Auto | F1 |
| Criar FK com CASCADE/SET NULL/SET DEFAULT, com efeitos revistos | 👁 Inventário | 🟡 Manual | F2 |
| Criar FK auto-referente, com dependências revistas | 👁 Inventário | 🟡 Manual | F2 |
| Criar outras FK válidas (com validação de restrições e dependências) | 👁 Inventário | 🟡 Manual | F2 |
| Criar FK com chave referenciada inicialmente não comprovada (recolher prova) | 👁 Inventário | 👁 Inventário | F2 |
| Alterar/substituir constraint existente com plano de dependências | 👁 Inventário | 👁 Inventário | F2 |

> No PostgreSQL 17, a FK elegível referencia uma constraint UNIQUE, uma PK ou um btree UNIQUE autónomo já presente e equivalente nas duas bases. Exige colunas int4 já NOT NULL, duas heaps independentes e prova de catálogo. Selecionar a FK aplica apenas a constraint nova. As variantes por validar continuam manuais ou bloqueadas.

### Índices autónomos (não associados a PK/constraint)

| Operação esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Criar índice ordinário não único (nonclustered/btree; sem filtro ou INCLUDE) | ✅ Auto | ✅ Auto | F1 |
| Criar índice UNIQUE autónomo numa coluna int já NOT NULL | ✅ Auto | ✅ Auto | F1 |
| Criar índice UNIQUE autónomo de uma coluna int nullable com política de NULL verificada | 🟡 Manual | ✅ Auto | F1 |
| Criar índice UNIQUE autónomo composto em colunas int com ordenação padrão | 🟡 Manual | ✅ Auto | F1 |
| Criar índice UNIQUE autónomo em smallint ou bigint com ordenação padrão | 🟡 Manual | ✅ Auto | F1 |
| Criar índice UNIQUE autónomo com DESC e posição explícita dos NULL quando suportada pelo motor | 🟡 Manual | ✅ Auto | F1 |
| Criar outros índices ordinários (incl. filtro, INCLUDE ou expressão, conforme o motor) | 🟡 Manual | 🟡 Manual | F2 |
| Criar índices especiais fora das classes ordinárias | 👁 Inventário | 👁 Inventário | F2 |
| Alterar/substituir índice existente com plano revisto | 👁 Inventário | 👁 Inventário | F2 |

### Views, funções, procedures e triggers

| Operação esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Criar view nova de projeção direta simples (PG: colunas int4) | ✅ Auto | ✅ Auto | F2 |
| Criar views com joins, filtros e outras expressões válidas | 🟡 Manual | 🟡 Manual | F2 |
| Alterar view existente sem mudança da forma de saída | 🟡 Manual | 🟡 Manual | F2 |
| Alterar forma de saída de view com plano de dependências | 👁 Inventário | 👁 Inventário | F2 |
| Criar função escalar (PG: SQL-standard RETURN) | 🟡 Manual | 🟡 Manual | F2 |
| Criar outras funções escalares PostgreSQL (corpo texto, PL/pgSQL) | — N/A | 👁 Inventário | F2 |
| Criar função de tabela | 🟡 Manual | 👁 Inventário | F2 |
| Criar procedure | 🟡 Manual | 👁 Inventário | F2 |
| Alterar procedure existente | 🟡 Manual | 👁 Inventário | F2 |
| Criar trigger de tabela AFTER | 🟡 Manual | 👁 Inventário | F2 |
| Criar outros triggers suportados pelo motor | 👁 Inventário | 👁 Inventário | F2 |
| Alterar trigger existente fora do recorte comprovado | 👁 Inventário | 👁 Inventário | F2 |
| Alterar/substituir funções existentes | 🟡 Manual | 👁 Inventário | F2 |

### Tipos especiais

| Operação esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Criar enum novo independente (PostgreSQL) | — N/A | ✅ Auto | F2 |
| Criar enum com dependências elegíveis (PostgreSQL) | — N/A | 🟡 Manual | F2 |
| Adicionar coluna enum direta nullable sem default (PostgreSQL) | — N/A | 🟡 Manual | F2 |
| Adicionar coluna enum com default ou NOT NULL (PostgreSQL) | — N/A | 👁 Inventário | F2 |
| Adicionar labels a enum existente, mantendo ordem (PostgreSQL) | — N/A | 🟡 Manual | F2 |
| Remover ou reordenar labels, renomear/remover enum (PostgreSQL) | — N/A | 👁 Inventário | F2 |
| Criar outros tipos custom, arrays, domains, UDT, spatial/XML/vector (quando aplicáveis) | 👁 Inventário | 👁 Inventário | F2 |
| Alterar outros tipos custom com migração de dados/dependências | 👁 Inventário | 👁 Inventário | F2 |

### Remoções (DROP)

Hoje, nas linhas SQL Server assinaladas **Manual**, aplica-se exclusivamente a classe independente comprovada; PostgreSQL usa **RESTRICT** nos casos exportáveis. Ainda não existe DROP DDL automático. Alvo: remoções controladas em planos de dependências e aprovação destrutiva, não CASCADE indiscriminado.

| Operação esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Remover schema vazio (SQL Server: hoje dbo elegível) | 🟡 Manual | 🟡 Manual | F2 |
| Remover sequência independente | 🟡 Manual | 🟡 Manual | F2 |
| Remover view ordinária sem dependentes incompatíveis | 🟡 Manual | 🟡 Manual | F2 |
| Remover tabela ordinária elegível | 👁 Inventário | 🟡 Manual | F2 |
| Remover coluna elegível | 👁 Inventário | 🟡 Manual | F2 |
| Remover constraint elegível | 👁 Inventário | 🟡 Manual | F2 |
| Remover índice elegível | 👁 Inventário | 🟡 Manual | F2 |
| Aplicar remoções DDL revistas, com dependências e aprovação destrutiva | ❌ Não | ❌ Não | F2 |
| Remover schema com objetos através de plano explícito de dependências | 👁 Inventário | 🟡 Manual | F2 |
| Remover rotinas e triggers através de plano de dependências | 👁 Inventário | 👁 Inventário | F2 |
| Remover outros tipos custom através de plano de dependências | 👁 Inventário | 👁 Inventário | F2 |

### Outros objetos e sincronização estrutural

| Operação esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Comparar e sincronizar partições e estruturas físicas especiais | 👁 Inventário | 👁 Inventário | F2 |
| Comparar e sincronizar tabelas temporais/ledger (quando aplicáveis) | 👁 Inventário | 👁 Inventário | F2 |
| Comparar e sincronizar foreign tables (quando aplicáveis) | 👁 Inventário | 👁 Inventário | F2 |
| Comparar e sincronizar materialized views ou equivalentes (quando aplicáveis) | 👁 Inventário | 👁 Inventário | F2 |
| Comparar e sincronizar RLS e políticas de segurança | 👁 Inventário | 👁 Inventário | F2 |
| Comparar roles, users, policies, ownership e grants | 👁 Inventário | 👁 Inventário | F2 |
| Sincronizar logins/roles, permissões, ownership e grants com aprovação explícita | ❌ Não | ❌ Não | F2 |
| Sincronizar todo o esquema através de plano explícito e dependências | ❌ Não | ❌ Não | F2 |

Hoje não há aplicação automática para funções, procedures ou triggers novos; a exportação é restrita a definições verificadas. As restantes classes ainda são lacunas F2, aplicáveis apenas quando a implementação e prova existirem.

A edição não inclui DacFx. Um trigger DDL/event trigger ativo, metadados incompletos, dependências ou identidade física não comprovadas podem impedir a aplicação. A inexistência de SQL selecionável não significa que não existam diferenças.

## 2. Dados (DML)

### Comparação e seleção

| Operação esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Comparar uma tabela compatível | ✅ Sim | ✅ Sim | F3 |
| Identificar linhas iguais/diferentes e exclusivas de cada lado | ✅ Sim | ✅ Sim | F3 |
| Detetar PK/UNIQUE estável, incluindo chave composta | ✅ Sim | ✅ Sim | F3 |
| Indicar manualmente chave de comparação | ✅ Sim | ✅ Sim | F3 |
| Comparar tabela sem chave válida (hoje relatório, alvo: estratégia de alinhamento explícita) | 👁 Inventário | 👁 Inventário | F3 |
| Comparar dados de esquemas incompatíveis com mapeamento revisto | 👁 Inventário | 👁 Inventário | F3 |
| Comparar dados em estruturas especiais | 👁 Inventário | 👁 Inventário | F3 |
| Comparar inteiros, decimal/numeric, money, booleanos suportados | ✅ Sim | ✅ Sim | F3 |
| Comparar texto, binário, GUID/UUID suportados | ✅ Sim | ✅ Sim | F3 |
| Comparar datas, timestamps/time e ponto flutuante suportados | ✅ Sim | ✅ Sim | F3 |
| Comparar JSON nativo (PG: json/jsonb) | 👁 Inventário | ✅ Sim | F3 |
| Comparar valores de tipos custom, arrays/domains e spatial | 👁 Inventário | 👁 Inventário | F3 |
| Comparar dados masked/encrypted/hidden pelas interfaces e autorizações legítimas | 👁 Inventário | 👁 Inventário | F3 |
| Selecionar uma linha ou só uma célula | ✅ Sim | ✅ Sim | F3 |
| Paginar e comparar volumes sem carregar toda a grelha | ✅ Sim | ✅ Sim | F3 |

### Aplicar ou exportar diferenças

| Operação esperada | SQL Server | PostgreSQL | Alvo |
|---|---|---|---|
| Inserir linhas em falta, quando elegíveis | ✅ Auto | ✅ Auto | F3 |
| Atualizar células selecionadas, quando elegíveis | ✅ Auto | ✅ Auto | F3 |
| Eliminar linhas exclusivas, com revisão destrutiva | ✅ Auto | ✅ Auto | F3 |
| Inserir preservando identity/serial com estratégia de contador | 🟡 Manual | 🟡 Manual | F3 |
| Alterar chave ou identity por migração coordenada e revista | ❌ Não | ❌ Não | F3 |
| Sincronizar valores de coluna generated através de definição/recomputação | ❌ Não | ❌ Não | F3 |
| Aplicar DML com cascatas, triggers/RLS, efeitos e dependências comprovados | ❌ Não | ❌ Não | F3 |
| Aplicar sincronização seletiva de múltiplas tabelas, respeitando dependências | ❌ Não | ❌ Não | F3 |
| Exportar DML de risco apenas quando o SQL estiver comprovado | 🟡 Manual | 🟡 Manual | F3 |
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
| Autenticação Microsoft Entra/Azure no perfil SQL Server | ❌ Não | — N/A | F4 |
| Aprovar plano de uso único, hash, prazo e confirmação de backup | ✅ Sim | ✅ Sim | F4 |
| Transação, locks, rollback e tratamento de COMMIT desconhecido | ✅ Sim | ✅ Sim | F4 |
| Pedir cancelamento e recomparar | ✅ Sim | ✅ Sim | F4 |
| Sessão efémera, inatividade, fecho e revogação | ✅ Sim | ✅ Sim | F4 |
| Histórico temporário de operações | ✅ Sim | ✅ Sim | F4 |
| CLI para comparar e gerar planos | ✅ Sim | ✅ Sim | F4 |
| Docker/Linux x86-64 local (construção a partir do código) | ✅ Sim | ✅ Sim | F4 |
| Cliente desktop/instalador nativo Windows/macOS (packaging futuro) | ❌ Não | ❌ Não | F4 |
| Validar SQL Server 2025 e outras versões SQL Server | 👁 Inventário | — N/A | F4 |
| Validar outras versões PostgreSQL | — N/A | ❌ Não | F4 |
| Construir e validar artefactos de instalação por plataforma | ❌ Não | ❌ Não | F4 |

### Fora do âmbito atual (decisões deliberadas)

Estas linhas são limites do projeto, não metas por cumprir nesta edição. Mantêm-se visíveis e só mudam mediante decisão de âmbito. A distribuição de binários/imagens é decisão adicional: preparar e validar packaging faz parte de F4; publicar requer autorização específica.

| Operação | SQL Server | PostgreSQL |
|---|---|---|
| Serviço Internet multiutilizador, autenticação de contas, utilizadores não confiáveis | ❌ Não | ❌ Não |
| Migrar entre SQL Server e PostgreSQL | ❌ Não | ❌ Não |
| Executar SQL arbitrário, reconstrução nativa sem prova ou DROP CASCADE indiscriminado | ❌ Não | ❌ Não |
| Contornar permissões, dependências invisíveis ou guardas de revisão para aplicar alterações | ❌ Não | ❌ Não |

O operador confirma backup e restauro; o Bluegate não faz backup autónomo. Não repetir se o estado de COMMIT for desconhecido. Sessão única, sem exposição a utilizadores não confiáveis. Para instalação e utilização, consulta o [guia ilustrado](USAGE.md); para os limites, o [detalhe de segurança](CAPABILITY-DETAILS.md#3-fluxo-de-utilização-segurança-e-disponibilidade) e [SECURITY.md](SECURITY.md).

## 4. O que falta / próximos passos

O [roadmap do Bluegate](ROADMAP.md) regista as quatro fases-alvo, com checklist de entrega e critérios de aceitação. **Todas as linhas com fase-alvo devem ficar funcionais.** Se a implementação só cobre parte de uma classe, manter a parte restante em aberto. Uma operação em Inventário/Não é trabalho a planear e testar; não se considera concluída por estar documentada.

A evolução começa por DDL essencial, segue para cobertura DDL, dados avançados e validação/utilização. Migração entre motores e multiutilizador ficam fora do âmbito atual; construir e validar packaging está no plano futuro, publicar binários é uma decisão separada. A [evolução detalhada](CAPABILITY-DETAILS.md#4-evolução-esperada--sem-percentagens-ou-compromisso-de-datas) preserva o contexto anterior.

**Referências:** [roadmap](ROADMAP.md) · [detalhe de capacidades](CAPABILITY-DETAILS.md) · [matriz técnica DDL](DOCKER-CATALOG-SUPPORT.md) · [guia ilustrado](USAGE.md) · [segurança](SECURITY.md) · [testes](TESTING.md) · [distribuição](DISTRIBUTION.md).

> Manutenção: quando uma PR altera a cobertura, atualizar no mesmo changeset esta matriz, o detalhe correspondente e a checklist do [roadmap](ROADMAP.md), com estado e evidência dos testes/PR. Conservar um estado atual por motor e a fase-alvo. Dividir recortes quando necessário, sem retirar a lacuna maior nem marcar a classe completa por um recorte inicial. Não promover uma classe a Auto sem aprovação, guardas, pós-condições, provas negativas e ensaios reais descartáveis. Não inferir cobertura a partir de SQL sintaticamente válido ou de testes unitários isolados.
