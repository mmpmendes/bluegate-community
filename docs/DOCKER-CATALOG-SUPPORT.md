# Âmbito do MVP Docker Linux-x64 — comparação e sincronização

**Âmbito atual:** edição Docker Linux-x64 sem DacFx, com redução explícita da exportação DDL SQL Server. PostgreSQL e comparação de dados mantêm o motor existente. Esta matriz descreve o âmbito suportado pela política do candidato, não certifica cobertura de toda a base de dados nem autorização de distribuição.

Para uma visão transversal comparando capacidades esperadas e implementadas, incluindo dados, UX, instalação e próximos passos, consulta a [matriz de capacidades](CAPABILITY-MATRIX.md).

## Ler a matriz

- **Detetar:** observação de catálogo ou valores, quando a metadata e o tipo permitem. Igualdade é apenas igualdade da definição observada. Objeto/funcionalidade não comprovados têm estado indeterminado ou delta de inventário, nunca uma declaração de igualdade global.
- **Pré-visualizar / exportar:** somente diferenças selecionáveis com geração SQL comprovada; o texto integral e SHA-256 são apresentados antes de qualquer execução. O SQL não é gerado por aproximação.
- **Aplicar:** apenas operações para as quais o servidor tem uma estratégia automática validada e um plano elegível, com todos os controlos de identidade, metadados, dependências, permissões, revalidação, writer distinto, backup, prazo e confirmação. Se falhar uma condição, não aplicar. Export-only não é aplicação automática.

## SQL Server — apenas catálogo + ScriptDom

Prova real SQL Server 2022 (major 16). O código admite catálogo major 17 (SQL Server 2025) mas esse motor ainda não foi retestado nesta evolução; noutras versões, se a leitura da metadata funcionar, inventário apenas e sem DDL exportável/aplicável. Não há paridade de comparação nativa DacFx.

| Família / diferença | Detetar / alinhar | Pré-visualizar SQL | Exportar | Aplicar |
|---|---|---|---|---|
| Adição independente de coluna simples nullable em tabela ordinária compatível | Sim, definição observada | Sim, SQL tipado | Sim | Sim, se elegível |
| Criação de tabela ordinária simples, todas as colunas comprovadas e PK/unique comuns no mesmo esquema existente | Sim, grupo atómico explícito | Sim, geração integral do grupo | Sim | Sim, se elegível e sem dependências não comprovadas |
| Criação de view nova de projeção direta simples sobre tabela ordinária idêntica, mesmo esquema | Sim | Sim, CREATE específico | Sim | Sim, somente CREATE elegível |
| Views, funções e procedimentos com definição/assinatura/dependências verificáveis; trigger de tabela apenas quando comprovado pelo parser/catálogo | Delta observado, ou indeterminado se metadata insuficiente | Apenas classe restrita comprovada | **Manual**, sem aplicação automática (exceto view simples anterior) | Não |
| EXEC estático de procedimento T-SQL a procedimento ordinário com schema/nome explícitos, resolução exata AST + catálogo, dependências ordenadas | Delta observado, sem declarar igualdade global | Sim, corpo/declaracões intactos e dependências verificadas | **Manual** | Não |
| Criação de trigger de tabela ordinária, AFTER e sem replication/ordem especial, com parent equivalente (incluindo heap sem constraints/índices) e referências comprovadas | Delta observado | Sim, definição exata; sem alterações a owner/permissões | **Manual** | Não |
| Índice novo nonclustered ordinário, inclusive UNIQUE autónomo, em tabela compatível e filegroup predefinido comprovado | Sim, se metadata presente | Apenas índice suportado, opções/colunas/filtro comprovadas | **Manual** | Não |
| PK/UNIQUE nonclustered nomeado novo em tabela ordinária, chave e índice de suporte atómicos; FK nomeada nova trusted/enabled NO ACTION, key referenciada equivalente já presente | Sim | Sim, DDL tipado; valida dados existentes | Sim | Sim, exclusivamente se elegível, com backing index/pós-condições e bloqueio da tabela referenciada |
| PK/UNIQUE clustered nomeado novo em heap sem índices existentes e filegroup predefinido comprovado | Sim | Sim, DDL tipado/risco físico explicitado | **Manual** | Não |
| Widening finito de varchar/nvarchar/varbinary, ou widening numérico sem redução de capacidade (tinyint→smallint→int→bigint, decimal/numeric preservando dígitos inteiros e fracionários), nullability e collation preservadas e metadata/dependências comprovadas | Sim | Sim, ALTER COLUMN restrito; não shrink/conversão arbitrária/rebuild | **Manual** | Não |
| Schema novo dbo-owned sem grants explícitos; sequência inteira nova independente (configuração, não contador vivo), schema equivalente ou dependência de criação | Sim | Sim, CREATE tipado e dependências explícitas | **Manual** | Não |
| Configuração de sequência inteira existente independente, sem cycle/restart, tipo/start/sentido preservado e limites nunca reduzidos | Sim | Sim, ALTER SEQUENCE tipado, sem espelhar contador atual | **Manual**, rever cadência/cache | Não |
| DEFAULT literal nomeado em coluna existente compatível sem default; CHECK nomeado restrito e confiável, coluna(s) e collation verificadas | Sim | Sim, expressão validada por AST; sem WITH VALUES; CHECK valida as linhas existentes | Sim, não converter expressão arbitrária | Sim, só se elegível e com postcondições do catálogo selecionado e não selecionado |
| DROP de schema vazio dbo-owner, sequência inteira independente, ou view ordinária sem dependentes/permissões, observado apenas no destino | Sim, se identidade e metadata completas | Sim, após opção destrutiva explícita e guardas de execução | **Manual**, backup atualizado e janela exclusiva | Não |
| Schema existente diferente, sequência existente não elegível (RESTART, tipo/cycle/sentido/start diferentes ou limites reduzidos), grupos estruturais nativos complexos, outras operações DROP (incluindo tabela/coluna), alterações complexas de tabela/coluna, FK cascade/auto-referência/key ausente, clustered rebuild de tabela com índices existentes e outras constraints ainda não comprovadas | Inventário observado, diferenças visíveis, não selecionáveis | Não | Não | Não |
| Objeto físico especial, ledger, tabela/definição não comprovada, referências dinâmicas/cross-DB, permissões/security/owners ou outro não suportado | Inventário quando detetável; indeterminado se não comprovado | Não, salvo classe restrita comprovada anterior | Não | Não |
| Marcador global **Native schema comparison not included** | Sempre indeterminado, não selecionável, mesmo sem deltas observados | Não | Não | Não |

Um trigger DDL ativo na base **ou no servidor** impede a aplicação DDL mesmo para classes tipadas. A prova de ausência requer visibilidade integral de metadata server/database para leitor destino e writer. Não conceder sysadmin para desbloquear. Os grupos atómicos DacFx da versão histórica deixaram de existir: não confundir deteção de delta com geração/aplicação de qualquer DDL arbitrário. Criação de sequência utiliza START WITH configurado e nunca copia/reinicia o contador atual. ALTER SEQUENCE independente só sincroniza configuração verificada sem restart, não garante a mesma sequência de valores já emitidos. Criar clustered key em heap reorganiza páginas e continua manual; não mover filegroups nem reconstruir índices existentes. Widening numérico conserva capacidade integral/fracionária; continua manual devido a bloqueios e dependências. Schema/sequence com ownership/permissões ou dependentes não comprovados bloqueia. DEFAULT não altera linhas existentes; CHECK exige metadata trusted/enabled, sem NOT FOR REPLICATION e exatamente a associação de colunas/collation observada, com predicados limitados. Se dados existentes não cumprirem a restrição, a transação falha e reverte; não desativar CHECK para contornar. A aplicação automática de DEFAULT/CHECK, PK/UNIQUE nonclustered e FK NO ACTION elegíveis reconstrói os comandos tipados e exige o SQL exato aprovado, bloqueio exclusivo das tabelas, revalidação, trigger safety do servidor/base e pós-condições do catálogo alterado (incluindo índice de suporte) e dos objetos não selecionados. FK bloqueia também a tabela referenciada; dados duplicados ou órfãos provocam rollback. Misturas com classes não comprovadas ficam export-only.

O DROP manual restrito exige identidade física distinta e estável; o script verifica o servidor/base/interface de destino, metadados, inventário e hashes de módulos, dependências, permissões e triggers DDL, além do contador da sequência quando aplicável. Não usa CASCADE, não permite DROP TABLE/COLUMN e não autoriza aplicação automática. Executar só numa janela exclusiva com backup atual: os guardas não substituem o controlo de concorrência externo e não descobrem consumidores externos à base.

## PostgreSQL — motor de catálogo anterior, mantido

Prova real PostgreSQL 17. Igualdade global não é certificada.

| Família / diferença | Detetar / alinhar | Pré-visualizar SQL | Exportar | Aplicar |
|---|---|---|---|---|
| Nova tabela ordinária heap simples, colunas comprovadas e PK/unique elegíveis | Sim | Sim | Sim | Sim, se conjunto elegível e schema já existente |
| Adição independente nullable sem default/identity/generated em tabela ordinária | Sim | Sim | Sim | Sim, se elegível |
| Schemas, sequências independentes, views ordinárias, constraints PK/FK/unique/check válidas, índices btree ordinários, outros casos tipados comprovados | Sim, dentro da cobertura | Sim nas alterações comprovadas, dependências explícitas | Manual; operações destrutivas exigem opção específica e revisão | Não fora das duas classes anteriores |
| Alteração de tipo, apertar NOT NULL, replacement não comprovado, defaults não elegíveis, views com forma de saída alterada | Delta observado / bloqueio | Só casos expressamente comprovados pelo planner, sem conversão arbitrária | Manual quando suportado | Não |
| Enum independente novo (labels e ordem do catálogo) e colunas diretas enum novas, sem default/ACL; tabela nova ou coluna nullable independente | Sim | Sim, CREATE TYPE e tipo qualificado, dependências schema→type→table/column | **Manual**, sem owners/grants | Não |
| Labels aditivos em enum existente ordinário, mantendo todos os labels anteriores e respetiva ordem | Sim, PostgreSQL 17 | Sim, ALTER TYPE ADD VALUE, pre/postcondition e ordem de âncoras antigas; plano separado | **Manual**, sem aplicação automática | Não |
| Função escalar SQL-standard nova `RETURN`, assinatura e dependências estáticas completas, schema existente equivalente, PostgreSQL 17 | Sim | Sim, definição canónica do servidor, CREATE estrito e dependências ordenadas com guardas pre/post | **Manual**, sem aplicação automática | Não |
| Restantes funções/procedures/triggers/policies/permissões/owners, tipos definidos pelo utilizador não elegíveis (incl. remoção/rename/reorder de enum), extensões, particionamento/foreign/materialized, identity/generated, owned sequences e demais objetos/metadata não suportados | Inventário quando disponível; indeterminado sem prova | Não | Não | Não |
| Event trigger ativo, identidade de origem/destino não comprovada ou metadata relevante incompleta | Risco explicitado / recusa | Revisão/exportação manual conforme cobertura | Manual conforme elegibilidade de exportação | Não |

### Enum PostgreSQL — limites específicos

Criação manual apenas de enum independente novo, labels ordenados pelo catálogo e texto SQL com escape explícito. Requer metadata observada, UTF8, capacidade de bytes dos identificadores/labels do destino verificada, sem ACL explícita, custom default type privileges (incluindo entradas per-schema/global), pertença a extensões ou outras dependências de tipo não comprovadas. Permissões do schema devem ser compatíveis; a identidade do proprietário do novo tipo depende do operador que executa manualmente o SQL, não se copiam grants ou ownership. Se enum equivalente já existe no destino, pode adicionar uma coluna enum direta nullable sem default a uma tabela existente compatível. Para tabela nova, a dependência de tipo/schema é incluída no plano e ordenada antes da tabela. Não autoriza aplicação automática de enum/custom types, enum arrays, domains, conversão de tipos, alterações não aditivas/remoções de enum ou colunas enum existentes, nem promete cobertura de dados de tipos custom.

A adição manual de labels a um enum existente exige PostgreSQL 17, ambos os catálogos ordinários equivalentes exceto labels (o destino é uma subsequência estrita), sem ACL explícita, custom default type privileges, extensões ou event trigger ativo, e schema/permissões comprovados. As novas labels são inseridas com `ADD VALUE BEFORE/AFTER` e âncoras antigas, sem `IF NOT EXISTS`; o script verifica as labels e metadata pré/pós-operação. Selecionar estas alterações separadamente de qualquer outro DDL, pois as labels só podem ser usadas depois de COMMIT. Verificar a identidade do destino, backup atualizado e executar manualmente numa janela exclusiva; repetir comparação após commit. Estes guardas do script comparam o catálogo, não a identidade física: uma terceira base com metadata idêntica à revista pode satisfazê-los; a validação do destino manual continua responsabilidade do operador. Não remove, renomeia nem reordena labels, não altera dados existentes, e não sincroniza tipos custom em DML.

Referências: [ALTER TYPE](https://www.postgresql.org/docs/17/sql-altertype.html), [CREATE TYPE](https://www.postgresql.org/docs/17/sql-createtype.html), [pg_enum](https://www.postgresql.org/docs/17/catalog-pg-enum.html), [pg_default_acl](https://www.postgresql.org/docs/17/catalog-pg-default-acl.html) e [pg_depend](https://www.postgresql.org/docs/17/catalog-pg-depend.html).

### Funções SQL-standard PostgreSQL — limites específicos

Exportação manual de funções escalares novas com corpo SQL-standard `RETURN` efetivamente parseado pelo motor (`pg_proc.prosqlbody` presente, perfil PostgreSQL 17), argumentos/resultados nativos escalares comprovados, sem defaults, variadic, modos especiais, custom ACL/default routine privileges, extensões, SECURITY DEFINER ou contexto de execução especial. A origem do SQL é a definição canónica reconstruída pelo servidor (`pg_get_functiondef`), não o texto original da criação. Só é trocado o cabeçalho `CREATE OR REPLACE FUNCTION` por `CREATE FUNCTION`, nunca substituir uma rotina existente. A identidade da assinatura é o tipo dos argumentos, e não o nome dos parâmetros. A criação verifica schema existente equivalente e fecho de dependências entre funções parseadas; dependentes novos ordenados antes dos callers, dependentes equivalentes verificados, ciclos e referências não comprovadas bloqueadas. Funções com corpos string/BEGIN ATOMIC, procedures, triggers, alterações/remoções de rotinas, assinaturas especiais continuam fora desta classe. Rever funções separadamente e recomparar antes de DDL que as use.

O script verifica ambiente, schema, assinatura, ausência de colisão e definições/dependências pre/post. Não executa funções nem copia owners/grants; o proprietário será o operador da criação. Uma função pode ter efeitos quando chamada, pelo que a definição integral deve ser revista. Os guardas são de catálogo, não garantem identidade física: uma terceira base com a mesma metadata pode passar. Verificar o destino, backup atualizado e janela exclusiva antes da execução manual. Não há aplicação automática.

Referências: [CREATE FUNCTION](https://www.postgresql.org/docs/17/sql-createfunction.html), [pg_proc](https://www.postgresql.org/docs/17/catalog-pg-proc.html) e [rastreio de dependências](https://www.postgresql.org/docs/17/ddl-depend.html).

## Dados, ambos os motores

| Caso | Comparação | SQL/Exportação | Aplicação |
|---|---|---|---|
| Mesma tabela compatível, chave estável válida, valores suportados | Alinhamento por chave; Tudo/Iguais/Diferentes, valores NULL/vazio/ausência/binário distinguíveis, paginação | Seleção individual de linha/célula, SQL exato e parâmetros | INSERT/UPDATE/DELETE apenas quando elegíveis, conforme políticas e confirmação |
| Alterar valor não referenciado de forma independente | Sim | Sim quando comprovado | Pode ser elegível; demais células e originais são revalidados |
| Remoções/updates com FK ON DELETE/UPDATE CASCADE, SET NULL/DEFAULT/desconhecidos, dependências RLS/metadata incompletas, triggers/regras inseguros | Risco visível ou revisão export-only | Apenas revisão manual se suportada, não inferir ausência de filhos | Não |
| Chave inexistente/não válida, schema incompatível, tipo não suportado ou tabela especial | Relatório ou indeterminado, sem fabricar alinhamento elegível | Não se não comprovado | Não |

Mesmo motor entre origem/destino; sem transformação SQL Server ↔ PostgreSQL, sem sincronização automática de toda a base. Não expor o Bluegate a utilizadores não confiáveis. O writer é sempre separado, a origem/destino devem ser fisicamente distintas, e revisão caduca em até dez minutos. Estado de COMMIT desconhecido não é autorização para repetir.

Ver também [segurança e instalação](SECURITY.md), [licenças e distribuição](DISTRIBUTION.md) e [testes](TESTING.md).

## Possíveis melhorias futuras

Sem compromisso de implementação. Cada classe exige fixtures reais, definição canónica completa, prova negativa de metadata incompleta, pré-visualização SQL exata, dependências, revalidação e oráculos independentes antes de desbloquear exportação ou aplicação.

| Prioridade | Lacuna | Primeira meta |
|---|---|---|
| P1 | SQL Server: schemas e sequências independentes; FKs e constraints ordinárias; alterações seguras de coluna, defaults e índices | Recuperar comparação detalhada e exportação manual tipada por classe, antes de aplicação automática |
| P1 | SQL Server: construção e alteração de tabelas com dependências entre objetos e operações destrutivas/rebuild | Plano explícito, nunca simular grupos nativos DacFx; bloqueio se conversão ou perda de dados não comprovada |
| P2 | SQL Server: views, funções, procedures, triggers e índices fora do subconjunto restrito | Alargar gramática/catálogo e exportação manual; preservar dependências e contexto de execução |
| P2 | Compatibilidade de motores e metadados | Ensaiar SQL Server major 17 e outras versões reais separadamente; não prometer equivalência de catálogo |
| P3 | Tipos/objetos especiais, security/owners, ledger/partições, referências dinâmicas/cross-DB | Inventário e classificação explícita primeiro; avaliar benefício e risco caso a caso |
| P3 | PostgreSQL: classes hoje indeterminadas e DDL não elegível; dados com tipos/dependências ainda não suportados | Backlog anterior ao abandono de DacFx, não regressão desta migração |

A aplicação automática de operações mais complexas é uma fase distinta da recuperação de exportação manual. Um catálogo de maior cobertura não equivale a certificação de igualdade global.


## Evolução incremental da cobertura

As classes independentes PK/UNIQUE/FK, índices ordinários e widening finito foram alargadas apenas para os casos tipados da matriz; widening não permite índices dependentes, filtros, computed columns ou estatísticas explícitas. Próximas classes: ampliar aplicações automáticas comprovadas, alterações estruturais complexas, módulos/objetos mais complexos e versões de motor adicionais. Recuperar exportação tipada de cada classe com fixtures reais e dependências completas antes de considerar aplicação automática. Nenhum caso não comprovado equivale a igualdade global; não gerar DDL arbitrário por aproximação.


### Limites dos módulos SQL Server

A exportação de chamadas EXEC estáticas exige uma correspondência exata entre as chamadas de procedimento identificadas pela AST ScriptDom e o conjunto de referências de procedimento resolvidas pelo catálogo. Referências ambíguas, caller-dependent, dinâmicas, remotas, execução ad hoc, EXECUTE AS, INSERT EXEC, procedimentos de sistema, opções não comprovadas e ciclos permanecem bloqueados. Um procedimento já existente com a mesma definição só resolve uma dependência estática quando a sua cadeia transitiva também está comprovadamente equivalente (prova recursiva limitada a 128 níveis ainda não resolvidos, para evitar falhas em catálogos arbitrariamente profundos); alterações a um callee já compatível têm dependência explícita e ordenação topológica. O corpo e declarações de parâmetros não são reescritos. A criação de procedimentos e triggers novos utiliza CREATE (não CREATE OR ALTER), recusando uma colisão tardia em vez de substituir um objeto que apareceu desde a revisão. Alterações existentes mantêm os controlos de assinatura/metadata anteriores.

Trigger novo num heap ordinário sem elementos filhos pode ser exportado quando o catálogo contém explicitamente null para a coleção vazia (não quando omite o campo); parent ledger, especial, segurança/ownership não comprovado, coluna computada, metadata física desconhecida, trigger adicional, ordem ou replicação especial bloqueiam. Alterações à metadata de segurança/owner, permissões, módulos dinâmicos ou cross-database e identidade global continuam fora do âmbito. Estas classes **nunca** se tornam elegíveis para aplicação automática nesta evolução. Ver [testes do catálogo de módulos](TESTING.md#catálogo-sql-server--módulos-estáticos-e-trigger-manual).
Referências oficiais para as extensões manuais: [ALTER SEQUENCE](https://learn.microsoft.com/en-us/sql/t-sql/statements/alter-sequence-transact-sql), [ALTER TABLE / constraints](https://learn.microsoft.com/en-us/sql/t-sql/statements/alter-table-table-constraint-transact-sql) e [CREATE INDEX](https://learn.microsoft.com/en-us/sql/t-sql/statements/create-index-transact-sql).
