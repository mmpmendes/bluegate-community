# Candidato em revisão F1 — widening VARCHAR NULL SQL Server

Base pública: 3236a74aa3e3fa479f620f8a5f511527bf6a5acb. Referência nativa independente: 16/16 verificações reais, SQL Server 2022,
varchar(10) NULL para varchar(40) NULL, collation SQL_Latin1_General_CP1_CI_AS.
A referência demonstra bytes/NULL/duplicados/espaço final, rollback, commit, ausência de
estatísticas e preservação de identidade/alocação observadas, origem, ACL e backup restaurado.
Não demonstra que seja impossível qualquer reescrita física interna.

Este candidato mantém o planeador tipado e fluxo de revisão/execução existentes e
as provas de autorização efetiva, identidade, metadados/dependências, ausência
de estatísticas, transação, locks, backup, confirmação, catálogo não selecionado
e triggers. A nova variante tem um recorte separado, limitando-se a uma heap
ordinária independente de uma coluna varchar(10) NULL para varchar(40) NULL,
collation acima, sem outras diferenças. No máximo 10 000 linhas no destino;
observação binária completa (NULL distinto de vazio, multiplicidade, bytes e
espaços finais) antes e depois da alteração, na mesma transação serializável e
lock do writer, ligada à revisão, sem predicados sobre os valores. A leitura
incompleta, alteração dos bytes ou estatísticas/identidade divergentes bloqueia.
Não promove NVARCHAR NOT NULL, outros comprimentos/collations deste novo recorte,
dependências, tipos numéricos, LOB, conversão, rebuild ou redução de capacidade.
Não altera a política dos recortes históricos.

O ensaio histórico falhou apenas depois do commit e comparação igual, num
ensaio independente de inserção de limite seguido de rollback: linhas,
metadados e identidade preservados, estatísticas já não vazias. A causa exata
não ficou demonstrada. Não repetir nem alterar essa expectativa. A nova fixture
normal não executa uma inserção de limite nem qualquer ALTER nativo depois de
provisionar o laboratório; usa a revisão e Aplicar existentes. Compara
independentemente catálogo, bytes, estatísticas, identidade/alocação observada,
origem, ACL, sentinel e backup restaurado. Não constitui regressão integral.

**Estado:** build Release sem erros/avisos e 515 testes SQL Server aprovados. Aplicação normal real em laboratório descartável: 27/27 verificações, revisão exata, commit, recomparação igual e preservação independente dos dados/NULL, estatísticas, identidade e alocação observadas, ACL, origem e cópia restaurada. Candidato em revisão, não integrado na main; não é regressão integral.

A fixture positiva local (não incluída neste rascunho) foi executada em build Release exato, com os pré-requisitos e guardas de laboratório descartável. Não usar bases reais.
