# F1 — candidato funcional em revisão (não publicado como versão)

Este rascunho contém a árvore de produto do candidato local validado, sobre a main pública. Não constitui aceitação integral de F1, publicação de imagem ou autorização para uso em produção.

## Cobertura funcional histórica (candidato anterior)
- 25 cenários em PostgreSQL 17 e SQL Server 2022: 685/685 verificações reais aprovadas no candidato local, incluindo revisão individual, aplicação normal, nova comparação e preservação dos dados e objetos não selecionados nos recortes ensaiados.
- 2.091 verificações unitárias, 6 testes offline do executor e testes de contrato/interface aprovados nesse candidato. A árvore src é idêntica à árvore que foi ensaiada. Os ensaios locais incluem fixtures suplementares que não integram este rascunho; não constituem resultados do CI desta PR.
- Inclui as extensões de colunas e DEFAULT elegíveis, CHECK, PK/UNIQUE, índices, schemas e FK composta PostgreSQL, dentro dos recortes comprovados; não equivale à conclusão de cada família.

## Recortes integrados no rascunho (não integrados na main)

- O preenchimento de NULL com o DEFAULT existente, seguido de imposição de NOT NULL, teve aplicação real e recomparação igual em recortes ordinários e independentes do PostgreSQL 17 (`int4`) e do SQL Server 2022 (`int`, DEFAULT nomeado). Dois NULL foram substituídos pelo literal 7 em cada ensaio, preservando a origem, valores não selecionados, DEFAULT e identidades observadas. A prova SQL Server usou um perfil de escrita ordinário elegível e backup efetivamente restaurado.
- A [matriz](CAPABILITY-MATRIX.md#tabelas-e-colunas) identifica estes recortes como **candidato em revisão, não integrado na main**. [Limites](CAPABILITY-RESTRICTIONS.md#preencher-null-com-default-existente) e [evidência de bancada](TESTING.md#preencher-null-com-default-existente). São provas locais distintas: ainda não existe aceitação integral da revisão combinada ou merge, e a prova do preenchimento é distinta da alteração direta com ACL explícita.

- A criação composta tipada de uma nova tabela SQL Server com IDENTITY inteiro, DEFAULT literal nomeado e CHECK nomeado foi qualificada em recorte independente com 18/18 provas nativas e 26/26 verificações pela aplicação normal, commit, recomparação igual e preservação do contador e dados da origem, objetos não selecionados, ACL observada e backup restaurado. [Limites](F1-SQL-COMPOUND-CREATE-WEB-CANDIDATE.md). A regressão 745/745 refere-se à árvore de produto anterior; a nova composição não está incluída nela.

- A extensão parametrizada da tabela composta SQL Server teve 56/56 provas nativas e 44/44 pela aplicação normal em duas variantes, com preservação dos dados, alocadores e objetos existentes. [Recorte e limites](F1-SQL-COMPOUND-PARAMETERS-WEB-CANDIDATE.md). A regressão 745/745 não inclui esta extensão.

- A adição tipada de uma coluna bigint NOT NULL com DEFAULT nomeado em SQL Server passou 24/24 provas nativas, 26/26 pela aplicação normal e 26/26 no controlo do percurso int anterior, incluindo consentimento do efeito, commit, recomparação e preservação de valores e identidade. [Recorte e limites](F1-SQL-REQUIRED-BIGINT-WEB-CANDIDATE.md). A regressão 745/745 não inclui esta extensão.

- O alargamento SQL Server `varchar(10) NULL → varchar(40) NULL` passou 16/16 provas nativas e 27/27 pela aplicação normal, com commit e recomparação igual, preservação binária dos dados/NULL, identidade/estatísticas observadas e backup. [Limites](F1-SQL-NULLABLE-VARCHAR-WIDENING-WEB-CANDIDATE.md). A regressão 745/745 não inclui este recorte.

- A remoção de DEFAULT nomeado em SQL Server int NULL teve 18/18 provas nativas, 30/30 pela aplicação normal e 30/30 no controlo bigint anterior, com efeito de inserções futuras revisto, preservação dos dados/identidade/ACL/backup e recomparação. [Limites](F1-SQL-REMOVE-INT-DEFAULT-WEB-CANDIDATE.md). A regressão 745/745 não inclui este recorte.

- A criação de DEFAULT SQL Server `ABS(-7)` em coluna int NULL independente passou 19/19 provas nativas e 30/30 pela aplicação normal, com dados existentes intactos, recomparação igual e futura omissão 7. [Limites](F1-SQL-ABS-DEFAULT-CLOSED-REFERENCE.md). Não abrange expressões gerais. A regressão 745/745 é histórica e não inclui esta alteração.

- O CHECK SQL Server de intervalo `n >= -5 AND n <= 12` passou 29/29 verificações pela aplicação normal na árvore anterior e novamente no candidato combinado, sem alteração de produto para CHECK. A PK clustered DESC passou 17/17 nativas e 29/29 Web no novo candidato, com reorganização de heap, dados e restante catálogo preservados. PK ASC e UNIQUE ASC passaram também 28/28 cada no mesmo código. [Limites](F1-SQL-CLUSTERED-PK-DESC-WEB-CANDIDATE.md). A regressão 745/745 não inclui estes recortes.

- Três percursos PostgreSQL já existentes e ativos foram revalidados no candidato combinado sem alteração do produto: UNIQUE composto de duas colunas 28/28, DEFAULT date com make_date(2032,2,29) 23/23 e VARCHAR(12) NOT NULL → VARCHAR(48) NOT NULL 26/26. Corrigimos a matriz de acordo com estes recortes reais; os restantes limites e a regressão integral continuam pendentes.

- Dois outros percursos PostgreSQL já existentes foram também validados sem alterar o produto: CHECK intervalo inclusivo 30/30 e novo schema com uma heap vazia 27/27. Os recortes de CHECK IN e de dois heaps num schema não estão qualificados por estas provas.

- A via PostgreSQL NULL ↔ NOT NULL já existente passou 38/38 no perfil ordinário de ACL explícita equivalente de leitura e owner writer distinto, dois commits reais, igualdade após nova comparação e preservação de dados/identidades/ACL/backup. [Limites](CAPABILITY-RESTRICTIONS.md#alterar-nullability-com-acl-explícita-postgresql). Não equivale a uma cobertura universal de permissões.

## Validações pendentes antes do merge
- O CI de build/testes unitários da revisão de produto `cb35b35` passou. A regressão funcional ordinária nessa árvore de produto passou 745/745 verificações em 27 cenários, com origem do código, build e inventário preservados. A antiga fixture SQL Server com perfil fora do catálogo admitido não foi reclassificada como aprovada.
- A alteração direta SQL Server NULL ↔ NOT NULL com ACL explícita legítima foi qualificada nos dois sentidos num recorte distinto e limitado: uma coluna `int` independente, proprietário real como leitor e writer ordinário separado, dois commits reais, recomparação igual e dados, identidade e atribuições observadas preservados. [Limites](SQLSERVER-EXPLICIT-ACL-NULLABILITY.md).
- A regressão funcional selecionada, os dois commits diretos e a reconstrução real não demonstram por si só aceitação integral; a validação de segurança/concorrência restante é separada.
- Cobertura transversal de segurança e concorrência ainda por comprovar na revisão final. Sem relaxar as guardas existentes, sem usar dados de produção.
- A matriz principal conserva as capacidades da versão pública, exceto linhas assinaladas expressamente como candidato em revisão, não integrado na main. Os novos recortes continuam em revisão e as lacunas F1 não são tratadas como concluídas. A matriz atual tem 39 linhas F1, das quais 8 têm pelo menos uma célula de motor Não (8 células). Isto não é uma percentagem de conclusão nem significa que as restantes famílias estejam completas.

O rascunho não contém imagem Docker, executáveis, histórico privado ou os ensaios experimentais locais. Não fazer merge até completar as verificações de aceitação.

### Reconstrução ordinal SQL Server — recorte em revisão

A [revisão tipada, preparação com reversão obrigatória e substituição definitiva](SQLSERVER-REORDER-DRAFT.md) são operações separadas. A preparação passou em ensaio real descartável e foi revertida sem alterações. Num ensaio local distinto da substituição definitiva, SQL Server 2022, heap dbo independente, duas colunas `int NOT NULL` com ordem inversa, leitor proprietário real e writer ordinário separado, a operação normal reviu a cópia restaurada e recebeu consentimento específico; confirmou `committed:reorder_final_verified` (uma alteração), nova comparação igual, nova identidade física e ordem, preservação do multiconjunto de linhas por nome e dos metadados/ACL protegidos observados. Origem, cópia restaurada e objetos não selecionados mantiveram-se intactos, sem tabela auxiliar. Este recorte está agora em revisão neste candidato combinado; a prova local distinta não certifica a regressão integral da árvore combinada, permissões universais ou outras reconstruções. O Apply genérico permanece indisponível para reconstrução. A reconstrução voltou a passar na árvore de produto combinada `cb35b35`: substituição confirmada, recomparação igual, nova identidade e linhas exatas, origem e cópia restaurada intactas, metadados protegidos preservados, sem Apply genérico e com limpeza do laboratório.
