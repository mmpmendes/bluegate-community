# Evidência pendente: alteração de DEFAULT SQL Server 2022

**Gate fechado.** Este diretório contém apenas uma fixture descartável e uma experiência de motor; não acrescenta exportação, seleção nem aplicação de alteração de DEFAULT ao Bluegate. Nenhum ensaio de motor foi executado. O resultado de uma experiência isolada não autoriza abrir o gate nem alterar a matriz de cobertura.

## Recorte candidato

Uma única constraint DEFAULT existente, explicitamente nomeada, sobre coluna ordinária `int` ou `bigint` de heap independente. O nome da constraint, tipo, nullability e restantes metadados elegíveis devem ser iguais entre origem e destino, com exceção do literal. Sem expressões, casts, default ligado legado, dependências ou metadados sem prova; sem atualizar ou preencher linhas antigas. O novo literal afeta INSERT futuro que omita a coluna ou use DEFAULT. DROP/ADD altera a identidade do objeto constraint: não presumir continuidade do `object_id` ou `create_date`; preservar o nome não equivale a preservar a identidade. Qualquer metadado que não sobreviva à substituição deve bloquear a operação até ser comprovadamente preservado.

O caminho atual para alteração de nullability exige ausência de defaults e de constraints; o caminho de criação de DEFAULT exige ausência do default anterior. Nenhum comprova replacement. A experiência abaixo também não prova segurança do produto, visibilidade de catálogo, ausência de consumidores externos, ou exclusão de DDL concorrente.

## Preparação manual da experiência

1. Criar uma base nova e descartável **separadamente**, de nome iniciado por `Bluegate_DefaultFixture_`, num SQL Server 2022 de teste. Usar apenas dados sintéticos e uma ligação administrativa de teste. Rever a instância e a base antes de executar qualquer SQL; não usar bases reais. Os scripts não criam nem eliminam bases.
2. Executar `fixture.sql` uma vez e guardar os resultados e versões do motor. Uma execução repetida falha se o schema já existir. Confirmar que os IDs, definições e linhas iniciais são os esperados. A fixture usa uma única coluna `bigint NULL`; `int`, `NOT NULL` e limites de literais continuam por provar.
3. Rever `rollback-probe.sql` e ativar explicitamente o opt-in de sessão indicado no próprio script. Executar na mesma sessão e base descartável. O teste faz DROP/ADD apenas na fixture, insere uma linha dentro da transação e termina com ROLLBACK. Guardar saída e erros. As comparações de texto `((1))` e `((2))` são hipóteses de representação do catálogo que devem ser observadas no motor; se forem falsas, o teste falha e o gate continua fechado.
4. Confirmar externamente o estado após rollback, incluindo linhas, IDs e definição original, e o estado completo do objeto sentinel. O teste observa um sentinel, não todos os objetos da base. Não usar os scripts como operação de sincronização.

## Gate antes de qualquer implementação executável

- Provar metadados nativos completos dos dois lados, inclusive nome explícito, associação coluna/constraint, ausência de extended properties, permissões e dependências que DROP/ADD perca; não interpretar visibilidade incompleta como ausência. Investigar também dependências dinâmicas e externas, que exigem revisão operacional.
- Conceber plano tipado específico com identificação exata da tabela, coluna, constraint, literal antigo e novo, e análise sintática restrita e limites numéricos; nunca usar operações DROP genéricas nem SQL enviado pelo cliente. Uma só seleção, sem mudanças de tipo, nullability, dados ou objetos não selecionados.
- Observar identidade física distinta de origem e destino, e writer distinto das credenciais de leitura, autorizado apenas no destino. Não inferir identidade física a partir de nomes; revalidar ligação, autorização, catálogo, triggers DDL e plano após locks e antes de commit.
- Demonstrar com sessões independentes e tempos limitados que DDL e DML concorrentes não podem invalidar a revisão durante toda a transação. Testar alterações entre comparação, lock e commit; abortar em drift. `TABLOCKX` isolado não constitui prova de exclusão de todas as alterações de catálogo.
- Demonstrar com snapshots completos antes/depois que todos os objetos não selecionados e seus metadados permanecem iguais, que linhas antigas permanecem iguais, que INSERT futuro usa o novo valor e que erro injetado após DROP e após ADD restaura integralmente constraint, dados e estado transacional. Testar commit e rollback em fixtures independentes, inclusive nomes com escaping e colisões.
- Exercitar recusas para permissões/visibilidade insuficientes, writer errado, instâncias/bases iguais, versões não suportadas, defaults de sistema ou ligados, expressões, overflow, índices, triggers, FK, referências, extended properties, drift e alterações concorrentes. Ensaiar `int`/`bigint`, nullability e limites para cada variante a abrir.
- Só após implementação específica, revisão, testes leves e gate real SQL Server 2022 reproduzível com evidência guardada se pode considerar promoção da cobertura. Esta fixture isolada não satisfaz esse gate.

A observação de catálogo específica desta revisão é intencionalmente separada do fingerprint global usado por outros recortes. O fingerprint de revisão associa os dois fingerprints de catálogo à identidade física observada da base, tabela, coluna e constraint. Esta observação continua experimental e não comprova consumidores externos, writer, locks ou a identidade da nova constraint após DROP/ADD; não é uma capacidade de execução.
