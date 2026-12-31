# F1 — candidato funcional em revisão (não publicado como versão)

Este rascunho contém a árvore de produto do candidato local validado, sobre a main pública. Não constitui aceitação integral de F1, publicação de imagem ou autorização para uso em produção.

## Cobertura funcional já observada
- 25 cenários em PostgreSQL 17 e SQL Server 2022: 685/685 verificações reais aprovadas no candidato local, incluindo revisão individual, aplicação normal, nova comparação e preservação dos dados e objetos não selecionados nos recortes ensaiados.
- 2.091 verificações unitárias, 6 testes offline do executor e testes de contrato/interface aprovados nesse candidato. A árvore src é idêntica à árvore que foi ensaiada. Os ensaios locais incluem fixtures suplementares que não integram este rascunho; não constituem resultados do CI desta PR.
- Inclui as extensões de colunas e DEFAULT elegíveis, CHECK, PK/UNIQUE, índices, schemas e FK composta PostgreSQL, dentro dos recortes comprovados; não equivale à conclusão de cada família.

## Validações pendentes antes do merge
- Regressão integral e CI da revisão publicada.
- SQL Server NULL ↔ NOT NULL: a fixture adicional não foi qualificada por estar fora do perfil de catálogo admitido. A operação permanece limitada às condições documentadas e não se assume aprovação desse cenário.
- Cobertura transversal de segurança e concorrência ainda por comprovar na revisão final. Sem relaxar as guardas existentes, sem usar dados de produção.
- A matriz principal conserva as capacidades da versão pública; os novos recortes continuam em revisão e as lacunas F1 não são tratadas como concluídas.

O rascunho não contém imagem Docker, executáveis, histórico privado ou os ensaios experimentais locais. Não fazer merge até completar as verificações de aceitação.
