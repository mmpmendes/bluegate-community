# F1 — candidato funcional em revisão (não publicado como versão)

Este rascunho contém a árvore de produto do candidato local validado, sobre a main pública. Não constitui aceitação integral de F1, publicação de imagem ou autorização para uso em produção.

## Cobertura funcional já observada
- 25 cenários em PostgreSQL 17 e SQL Server 2022: 685/685 verificações reais aprovadas no candidato local, incluindo revisão individual, aplicação normal, nova comparação e preservação dos dados e objetos não selecionados nos recortes ensaiados.
- 2.091 verificações unitárias, 6 testes offline do executor e testes de contrato/interface aprovados nesse candidato. A árvore src é idêntica à árvore que foi ensaiada. Os ensaios locais incluem fixtures suplementares que não integram este rascunho; não constituem resultados do CI desta PR.
- Inclui as extensões de colunas e DEFAULT elegíveis, CHECK, PK/UNIQUE, índices, schemas e FK composta PostgreSQL, dentro dos recortes comprovados; não equivale à conclusão de cada família.

## Recortes locais posteriores ao rascunho (não publicados)

- O preenchimento de NULL com o DEFAULT existente, seguido de imposição de NOT NULL, teve aplicação real e recomparação igual em recortes ordinários e independentes do PostgreSQL 17 (`int4`) e do SQL Server 2022 (`int`, DEFAULT nomeado). Dois NULL foram substituídos pelo literal 7 em cada ensaio, preservando a origem, valores não selecionados, DEFAULT e identidades observadas. A prova SQL Server usou um perfil de escrita ordinário elegível e backup efetivamente restaurado.
- A [matriz](CAPABILITY-MATRIX.md#tabelas-e-colunas) identifica estes recortes como **candidato em revisão, não integrado na main**. [Limites](CAPABILITY-RESTRICTIONS.md#preencher-null-com-default-existente) e [evidência de bancada](TESTING.md#preencher-null-com-default-existente). São provas locais distintas: ainda não existe aceitação integral da revisão combinada ou merge, e o cenário de ACL explícita no aperto direto SQL Server permanece por qualificar.

## Validações pendentes antes do merge
- Regressão integral e CI da revisão publicada.
- SQL Server NULL ↔ NOT NULL: a fixture adicional não foi qualificada por estar fora do perfil de catálogo admitido. A operação permanece limitada às condições documentadas e não se assume aprovação desse cenário.
- Cobertura transversal de segurança e concorrência ainda por comprovar na revisão final. Sem relaxar as guardas existentes, sem usar dados de produção.
- A matriz principal conserva as capacidades da versão pública, exceto linhas assinaladas expressamente como candidato em revisão, não integrado na main. Os novos recortes continuam em revisão e as lacunas F1 não são tratadas como concluídas.

O rascunho não contém imagem Docker, executáveis, histórico privado ou os ensaios experimentais locais. Não fazer merge até completar as verificações de aceitação.

### Reconstrução ordinal SQL Server — recorte em revisão

A [revisão tipada, preparação com reversão obrigatória e substituição definitiva](SQLSERVER-REORDER-DRAFT.md) são operações separadas. A preparação passou em ensaio real descartável e foi revertida sem alterações. Num ensaio local distinto da substituição definitiva, SQL Server 2022, heap dbo independente, duas colunas `int NOT NULL` com ordem inversa, leitor proprietário real e writer ordinário separado, a operação normal reviu a cópia restaurada e recebeu consentimento específico; confirmou `committed:reorder_final_verified` (uma alteração), nova comparação igual, nova identidade física e ordem, preservação do multiconjunto de linhas por nome e dos metadados/ACL protegidos observados. Origem, cópia restaurada e objetos não selecionados mantiveram-se intactos, sem tabela auxiliar. Este recorte está agora em revisão neste candidato combinado; a prova local distinta não certifica a regressão integral da árvore combinada, permissões universais ou outras reconstruções. O Apply genérico permanece indisponível para reconstrução. O cenário de aperto direto com ACL explícita permanece por qualificar.
