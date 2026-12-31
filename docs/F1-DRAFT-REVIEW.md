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

### Reconstrução SQL Server (revisão não executável)

O candidato inclui a [revisão de reconstrução e preparação transacional](SQLSERVER-REORDER-DRAFT.md), limitada à inversão ordinal de duas colunas `int NOT NULL` de uma heap independente. A verificação da cópia restaurada e do multiconjunto de dados foi demonstrada em bancada. O ensaio nativo de preparação de uma substituta com reversão obrigatória também passou, sem retirar ou renomear a tabela original. Uma versão experimental do percurso Bluegate separado de preparação, com autorização nativa revista, cópia restaurada independente e reversão obrigatória, também passou num ensaio real descartável (`rolled_back:trial_preparation_verified`, zero alterações, catálogos e dados das três bases intactos e auxiliar ausente). A preparação integra agora este candidato para revisão, sujeita às guardas nativas por operação. A substituição definitiva e o Apply normal de reconstrução continuam bloqueados. O ensaio experimental não prova a regressão integral da árvore combinada. Não se altera o estado da matriz de capacidades para execução automática, nem se considera concluída a validação integral.
