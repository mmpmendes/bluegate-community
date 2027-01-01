# Plano de conclusão da F1 — DDL essencial

**Base:** [PR #52](https://github.com/mmpmendes/bluegate-community/pull/52), main `8d84f01d`, CI da main aprovado. 39 linhas F1, 76 combinações operação/motor com aplicação restrita, duas não aplicáveis e zero sem aplicação no âmbito nativo acordado. Esta contagem não é uma percentagem de conclusão: a cobertura das variantes ordinárias ainda tem de ser alargada.

Este documento é o backlog executável para fechar **todas** as sete tarefas da F1. Complementa a [matriz](CAPABILITY-MATRIX.md), as [restrições concretas](CAPABILITY-RESTRICTIONS.md) e o [roadmap](ROADMAP.md). Cada sub-tarefa começa pendente; os recortes anteriores são a base a conservar, não trabalho a repetir.

## Âmbito e critérios comuns

- SQL Server 2022 ↔ SQL Server e PostgreSQL 17 ↔ PostgreSQL, sempre entre bases do mesmo motor. As variantes ordinárias nativas do motor são o objetivo; não se promete paridade artificial de mecanismos físicos inexistentes.
- Seleção individual ou grupo de dependências **explicitamente revisto**; SQL exato, autorização, efeito em dados e recursos, execução tipada, recomparação e resultado confirmado. Não executar SQL arbitrário, fazer alterações de privilégios automaticamente ou copiar credenciais/contas.
- A ligação fornecida pelo operador tem de possuir as permissões legítimas requeridas. A aplicação não necessita de uma conta administrativa por princípio; identificar a autorização nativa concreta, distinguir proprietário, leitura de catálogo e escrita, e não impor restrições adicionais sem justificação técnica. Rejeitar quando não se consegue observar o contexto indispensável, explicando o motivo.
- Cada classe deve provar equivalência lógica e preservação dos dados, metadados, ACL, dependências e objetos não selecionados. Observar identidade física apenas quando relevante; uma alteração deliberada de identidade física carece de consentimento, não de uma falsa garantia de preservação. Distinguir rollback, commit, resultado desconhecido e rejeição antes de despacho.
- Ficam em F2 os objetos e operações que a matriz já atribui a F2 (tipos custom, computed/generated, partições, triggers, alterações de owner/ACL, remoções, conversões destrutivas e manipulação de contadores vivos). Não remover uma capacidade F1 para declarar a fase concluída. Se houver impossibilidade material, documentar o limite nativo e obter decisão explícita sobre o âmbito.

## Organização do trabalho

| Frente | Responsabilidade | Pode começar | Dependências principais |
|---|---|---|---|
| F1-01 | Schemas compostos e grafo ordinário | Já | F1-02/05 para componentes comuns; F1-03/04 para tipos/expressões |
| F1-02 | Tabelas compostas e IDENTITY | Já | F1-03, F1-04, F1-05 |
| F1-03 | Tipos e operações sobre colunas | Já | F1-04 para DEFAULT; F1-06 em casos de reconstrução |
| F1-04 | DEFAULT e CHECK tipados | Em paralelo | Gramática canónica e tipos F1-03 |
| F1-05 | Chaves, índices e FKs ordinários | Em paralelo | Tipos F1-03; composição F1-01/02 |
| F1-06 | Reconstrução de tabelas | Preparação em paralelo | F1-02/03/04/05, inventário completo e precondições |
| F1-07 | Aceitação transversal e fecho | Preparação desde início | F1-01 a F1-06 |

**Estratégia:** primeiras entregas independentes: F1-01 (schema com conteúdo), F1-02 (tabela composta parametrizada) e F1-03 (tipos/coluna obrigatória). Separar os ficheiros por domínio, usar worktrees independentes e reservar integração das interfaces partilhadas ao coordenador. F1-04 e 05 podem desenvolver AST, catálogo e testes enquanto as primeiras frentes avançam. Não esperar por CI para começar a próxima tarefa. Fazer testes focados durante desenvolvimento, combinar o lote e correr **uma regressão integral no candidato final** antes de merge, mais os ensaios específicos que demonstrem novas classes. Repetir apenas por alteração material/falha ou candidato diferente. Aproveitar os recursos disponíveis sem sobrepor laboratórios que exigem inventário Docker isolado; ajustar executores com base em memória, disco e rendimento medido. Não alterar bases existentes para obter uma prova.

## F1-01 — Schemas compostos

**Estado inicial:** SQL Server, schema `dbo` com duas heaps e grafo fixo PK/UNIQUE/IX/FK; PostgreSQL, schema novo com uma heap ordinária. Schemas vazios têm recortes restritos de owner. Não basta criar cada objeto manualmente na ordem correta.

### Tarefas
- [x] **01.1 — Inventário e grafo:** representar namespace, tabelas, colunas, constraints, índices e FKs ordinárias como nós tipados, com arestas de dependência; distinguir objeto pré-existente equivalente, ausente e colisão. Produzir ordenação topológica determinística, recusando dependentes incompletos e ciclos que o plano não sabe decompor.
- [x] **01.2 — SQL Server:** generalizar o grafo de duas tabelas para número variável de heaps, múltiplas chaves/índices/FKs NO ACTION (incluindo listas de colunas compatíveis) e proprietário legítimo não-dbo, além do caso dbo. Evitar duplicar índices implícitos. Provar criação dentro da mesma transação e preservação de restantes schemas/owners.
- [x] **01.3 — PostgreSQL:** schema novo com duas ou mais tabelas, primeiro independentes, depois grafos pai/filho e várias FKs; namespaces e tipos implícitos corretos; owner autenticado autorizado, sem grants gerados. Reutilizar os componentes qualificados de F1-02/05.
- [x] **01.4 — Seleção e revisão:** mostrar o grupo atómico, cada comando e ordem, objetos que entram por dependência, número estimado de objetos e conflitos; não aplicar implicitamente dependências fora da seleção revista. Se o schema já existe, rever as diferenças de conteúdo sem recriá-lo ou trocar owner.
- [x] **01.5 — Provas:** casos com 1, 2, 3 e mais tabelas; várias FKs e dependências em ordem diferente, owner válido/insuficiente, colisão tardia de schema/nome, dependência ausente e falha no último comando. Validar rollback integral, novos objetos vazios, equivalência após recomparar e estruturas existentes intactas.

**Entrega qualificada:** [PR #53](https://github.com/mmpmendes/bluegate-community/pull/53), integrada na main. O grafo variável, revisão por recorte e criação atómica foram implementados e validados com 79/79 casos de regressão (2.245/2.245 verificações) e provas específicas de SQL Server/PostgreSQL.

- SQL Server: 1–32 heaps de inteiros elegíveis, owner legítimo não-dbo, chaves/índices/FKs NO ACTION, FK composta ordenada, schema novo ou existente equivalente com novos membros; o percurso histórico dbo mantém-se.
- PostgreSQL: 2–32 heaps int4 independentes ou relacionadas no recorte ordinário, schema novo/vazio existente ou pai equivalente com FK para PK/UNIQUE; witness limitado de dados/restore e owner legítimo, sem copiar linhas ou grants.
- Os cinco pontos acima referem-se à entrega deste âmbito ordinário. As combinações não qualificadas, outros tipos, chaves e componentes adicionais continuam explicitamente em F1-02, F1-03, F1-04 e F1-05; a F1 **não** está concluída. Consulte [restrições SQL Server](https://github.com/mmpmendes/bluegate-community/blob/main/docs/CAPABILITY-RESTRICTIONS.md#criar-schema-composto-sql-server), [restrições PostgreSQL](https://github.com/mmpmendes/bluegate-community/blob/main/docs/CAPABILITY-RESTRICTIONS.md#criar-schema-postgresql-com-uma-tabela) e [provas](https://github.com/mmpmendes/bluegate-community/blob/main/docs/TESTING.md#f1-01-grupos-ordinários-de-schema) na main.

**Aceitação:** o plano de um schema ordinário não depende de um número ou nome fixo de tabelas/colunas, executa o grafo elegível completo após revisão e explica explicitamente cada classe ainda não elegível. Operações sobre owner/ACL existentes pertencem a F2.

## F1-02 — Tabelas compostas, IDENTITY, DEFAULT e CHECK

**Estado atual — recortes ordinários F1-02 entregues:** [PR #54](https://github.com/mmpmendes/bluegate-community/pull/54) integrada na main. Foram qualificados o modelo comum, IDENTITY parametrizada nos dois motores e a composição de tabelas variáveis com DEFAULT/CHECK/PK/UNIQUE/índices em recortes tipados. As restantes famílias de tipos, expressões, chaves e dependências da composição geral mantêm as tarefas F1-03/04/05, sem declarar F1 concluída.

**Execução aprovada:** 02.1 (modelo comum), 02.2 (SQL Server), 02.3 (PostgreSQL) e 02.5 (provas) em paralelo e cópias independentes. A 02.4 integra os contratos à medida que ficarem prontos, incluindo reutilização dos DEFAULT, CHECK, PK/UNIQUE e índices ordinários já qualificados. Não bloquear esta entrega à espera de todas as famílias F1-03/04/05, mas não abrir recortes sem prova nativa e pela aplicação. Manter as operações de contador vivo e estruturas especiais separadas. Uma regressão integral no candidato final, CI e evidência antes de merge.

### Tarefas
- [x] **02.1 — Modelo de tabela ordinária:** criar especificação tipada com N colunas ordenadas, nulabilidade, tipo, identidade, defaults e constraints; dependências locais resolvidas por identificadores, não por substituição textual do SQL.
- [x] **02.2 — IDENTITY SQL Server:** parametrizar tipos inteiros elegíveis, seed/increment positivos e negativos dentro dos limites nativos, limites e overflow; preservar propriedades de declaração, sem reseed de tabela existente. Qualificar matriz de parâmetros, não apenas os exemplos.
- [x] **02.3 — IDENTITY PostgreSQL:** ALWAYS/BY DEFAULT, nome da sequência owned, START/INCREMENT/MIN/MAX/CACHE/CYCLE conforme suportados e combinações válidas, incremento nos dois sentidos e tipos inteiros nativos; distinguir a configuração inicial do contador vivo. Não copiar o estado do contador da origem.
- [x] **02.4 — Composição de componentes:** combinar mais colunas com tipos/DEFAULT/CHECK de F1-03/04 e PK/UNIQUE/índices de F1-05; impedir FK ou expressão não resolvida e composição sem prova de cada elemento. Criar os componentes atómicos com semântica correta de valores omitidos e restrições.
- [x] **02.5 — Provas:** tabelas vazias novas, configurações variadas e limites, omissão de valores, primeira atribuição de IDENTITY em ambas as modalidades, rejeição de CHECK, unicidade, colisão de sequência/constraint, falha posterior e rollback. Confirmar que os objetos/contadores vivos da origem e destino pré-existentes não mudam.

**Entrega comprovada:** SQL Server IDENTITY nove cenários e 230 verificações Web; PostgreSQL quatro configurações e 176 verificações + 38 de colisão; composição variável 95 provas nativas e 240 provas Web em tabelas de 3 e 5 colunas. Árvore integrada `a28b82f3e245e94b397c401f76efdbf44d9214f5`: regressão 79/79 (2.245/2.245), 161 verificações de compatibilidade F1-01, 1.880 unitários, 141 focadas, 95 Python; CI da PR aprovado. Os cinco pontos assinalados referem-se ao âmbito qualificado, não a todos os tipos e combinações. [Ficha F1-02 e restrições](https://github.com/mmpmendes/bluegate-community/blob/main/docs/F1-ORDINARY-TABLE-COMPOSITION.md).

**Aceitação:** a operação de criar tabela ordinária composta é dirigida pela estrutura validada, não por tuplos fixos como `IDENTITY START 10`/`DEFAULT 7`. Comparação e aplicação preservam parâmetros, definição, índices implícitos e ordem ordinal; tabelas especiais e manipulação de contador vivo continuam F2.

## F1-03 — Tipos nativos e operações sobre colunas

[Plano de implementação detalhado F1-03](F1-03-IMPLEMENTATION-PLAN.md): frentes paralelas, contratos, prioridades por família e critérios de aceitação.

**Estado — implementação iniciada em paralelo por aprovação do Márcio:** nullable simples funciona para tipos já admitidos; ADD COLUMN NOT NULL/default tem recortes muito estreitos (PG int4 DEFAULT 7); widening sobretudo VARCHAR e nullability/ACL com tipos e estruturas limitados.

### Tarefas
- [ ] **03.1 — Catálogo de tipos por motor:** construir tabela de famílias e limites nativos efetivamente representáveis (inteiros, decimal/numeric, char/varchar e variantes Unicode no SQL Server, binários, date/time/timestamp e precisão, boolean/bit, UUID/GUID e outros escalares ordinários); distinguir suportado para criação, adição, widening e alterações de nullability. Testar precisão/escala, tamanho/unidades, collation, timezone e nullability sem coerção silenciosa. Não admitir tipos custom por esta via.
- [ ] **03.2 — ADD nullable:** ampliar às famílias nativas qualificadas, várias colunas selecionadas e tabelas ordinárias com outros componentes, permitindo plano representativo de dependências; caso de coluna inserida na posição intermédia pode exigir F1-06 e não deve ser disfarçado como alteração ordinal igual.
- [ ] **03.3 — ADD NOT NULL/default:** generalizar literais tipados de zero/positivos/negativos e famílias elegíveis, múltiplas colunas, tabelas vazias e preenchidas; distinguir efeito em linhas históricas de futuras omissões. Em PostgreSQL observar mecanismo native fast-default/missing value e comportamento pós-reescrita; em SQL Server validar `WITH VALUES` quando explicitamente necessário. Não inventar preenchimento quando o utilizador não o autorizou.
- [ ] **03.4 — Widening:** SQL Server VARCHAR/NVARCHAR/VARBINARY e tipos numéricos/temporais em transições comprovadamente não destrutivas; PostgreSQL VARCHAR, numeric precisão/escala e tipos temporais/inteiros quando a transição nativa preserva valores. Admitir apenas widening compatível, distinguir reescrita exigida e confirmar custo/efeito. Redução/conversão destrutiva não é widening.
- [ ] **03.5 — NULL ↔ NOT NULL:** generalizar de int/bigint para tipos nativos elegíveis, tabelas de várias colunas com índices/constraints dependentes compatíveis e ACL explícitas legítimas ao nível da coluna, tabela e schema. Separar direct ALTER, preenchimento do DEFAULT existente com confirmação, e reconstrução quando necessário. Validar NULL existente e permissões efetivas; nunca alterar direitos para fazer passar um ensaio.
- [ ] **03.6 — Provas de equivalência:** em cada família testar valores mínimos/máximos, NULL, textos Unicode e binários quando aplicável, precisão/escala e datas, collation/limites, alteração após revisão e rollback. Validar bytes/valores segundo semântica nativa, valores históricos e futuros, ACL e objetos preservados. Testar perfil ordinário autorizado e perfil sem o direito necessário.

**Aceitação:** o utilizador consegue aplicar ADD, widening, alteração de nullability e preenchimento revisto nas variantes ordinárias listadas na tabela de tipos. Restrições restantes apontam para causa concreta/nativa ou trabalho ainda pendente, não para um literal de teste.

## F1-04 — Generalização de DEFAULT e CHECK

[Plano de implementação detalhado F1-04](F1-04-IMPLEMENTATION-PLAN.md).

**Estado inicial:** literais inteiros, alguns limites/aritimética e funções concretas qualificados; criação, substituição e remoção ainda dependem do tipo/nulabilidade e expressões muito específicas.

### Tarefas
- [ ] **04.1 — AST e semântica normalizada:** extrair definição de catálogo e metadata, converter para representação tipada comum por motor, distinguir literal, função nativa, expressão aritmética/comparação, cast compatível e dependências. Excluir expressões não verificadas, nunca executar SQL fornecido como texto arbitrário.
- [ ] **04.2 — DEFAULT literal:** famílias qualificadas de F1-03, valores assinados, zero, texto/Unicode/escape, decimal, data/tempo, boolean/bit e UUID/GUID quando representáveis; considerar escala, collation, precisão e nomenclatura SQL Server. Validar efeito nas inserções futuras sem alteração de dados já existentes, salvo operação distinta explicitamente aprovada.
- [ ] **04.3 — DEFAULT expressão/função:** generalizar as funções e expressões nativas determinísticas já provadas (e.g. ABS e make_date) para argumentos válidos e operadores tipados; admitir novas famílias apenas com evidência nativa e validação de domínio. Tratar expressões com semântica temporal/não determinística como classe própria, mostrar efeito futuro e não prometer valor idêntico em sessões diferentes.
- [ ] **04.4 — Substituir e remover:** mesmo modelo de revisão para SET/DROP PostgreSQL e par de operações SQL Server quando necessário, com nome/association/deps, NULL/NOT NULL e tipos distintos; manter valores existentes e observar futura inserção omitida. Quando o plano tiver dois comandos, provar falha do segundo e rollback transacional.
- [ ] **04.5 — CHECK:** ampliar comparações, intervalos/range, igualdade/desigualdade, aritmética e conjunções/disjunções tipadas; múltiplas colunas ordinárias, NULL segundo lógica ternária do motor, estado validado/trusted. Analisar dependências e collation, recusar operadores/casts não comprovados. A validação deve usar a semântica nativa, não avaliação aproximada da aplicação.
- [ ] **04.6 — Provas:** testes de gramática e limites positivos/negativos, dados incompatíveis e exceções nativas, rollback, nenhuma escrita em rejeição prévia, alteração após revisão, comparações lógicas equivalentes distinguidas de texto idêntico. Verificar os valores históricos e futuros, incluindo NULL.

**Aceitação:** definição e semântica específicas de cada motor preservadas para as famílias de expressões ordinárias aceites. Criar, alterar e remover defaults e criar checks válidos pela aplicação; classes exóticas/dependências custom ficam explícitas para F2.

## F1-05 — Chaves, índices e FKs ordinários

**Estado inicial:** PK/UNIQUE, FK NO ACTION e índices têm vários recortes testados, mas combinam tipos, número de colunas, direção, política NULL e estruturas específicas. PR #52 concluiu o recorte de clustering nativo PostgreSQL sobre uma única coluna int4 NOT NULL.

### Tarefas
- [ ] **05.1 — Definição canónica:** representar colunas e ordem de chave, direção, opclasses/collation ordinárias, unicidade, política NULL e backing index/constraint, naming e vínculo de dependências. Diferenciar UNIQUE autónomo, constraint UNIQUE e PK. A PK e a identidade efetiva de replicação permanecem distintas.
- [ ] **05.2 — PK/UNIQUE em heap existente:** expandir às famílias de tipos indexáveis ordinários, várias colunas, múltiplos índices existentes compatíveis e ordens nativas; detectar duplicados do tuplo completo, não confundir duplicado de uma coluna com duplicado de chave composta; manter semântica SQL Server vs PostgreSQL para NULL, sem tornar coluna NOT NULL implicitamente.
- [ ] **05.3 — Índices ordinários não únicos e UNIQUE autónomos:** generalizar tipos, número de chaves, ASC/DESC e, no PostgreSQL, NULLS FIRST/LAST e NULLS DISTINCT/NOT DISTINCT quando nativo; preservar collation e opclass padrão/qualificada, nomes e tipo. Evitar tratar INCLUDE/filtros/expressões como índice ordinário: essas classes seguem o âmbito definido na matriz.
- [ ] **05.4 — FKs NO ACTION:** expandir simples e compostas sobre PK, UNIQUE e índice UNIQUE autónomo elegível, em ambos os motores; ordem, tipos/compatibilidade, chave referenciada real, validação de órfãos, casos nullable com semântica nativa e dependências. Preservar triggers RI nativas e estado validado/trusted. CASCADE, SET NULL/DEFAULT e estruturas especiais mantêm F2.
- [ ] **05.5 — Clustering SQL Server:** ampliar PK/UNIQUE clustered qualificada a famílias de tipos e chaves maiores/compostas; revisão de reorganização, espaço e log, preservar conteúdo e catálogo, um índice clustered quando aplicável. Não recriar automaticamente estrutura já equivalente.
- [ ] **05.6 — PostgreSQL clustering nativo:** alargar criação lógica ausente, preferência e reorganização única para chaves compostas/outros tipos e grafos ordinários elegíveis; vínculo ao índice real, origem marcada, reescrita explicitamente autorizada; não criar scheduler, triggers ou prometer ordem mantida. A criação lógica de PK requer confirmação da replica identity DEFAULT efetiva; UNIQUE nunca muda essa política para PK.
- [ ] **05.7 — Provas:** chaves simples/compostas, permutações de direção e NULL, duplicados/órfãos, índice associado vs autónomo, namespace/identidade/metadata stale, outras tabelas intactas e rollback. Critérios de marcação sem reescrita e de reescrita pontual com dados iguais e futura inserção não fisicamente mantida.

**Aceitação:** as linhas de chave/índice da F1 são aplicáveis às variantes ordinárias enumeradas por motor. Não basta comparar ou gerar SQL; provar aplicação e recomparação sem substituir semântica de constraints nem dados.

## F1-06 — Reconstrução ordinal e tabelas que exigem reconstrução

**Estado inicial:** inversão ordinal de exatamente duas colunas ordinárias e recortes definidos de reconstrução; sem promessa de reconstrução genérica. A reconstrução é alternativa distinta quando a operação direta não é possível, não fallback silencioso.

### Tarefas
- [ ] **06.1 — Classificar a necessidade:** preferir ALTER nativo quando compatível; quando o motor não permite alterar ordem/definição diretamente, criar plano de reconstrução separado e avisar sobre mudança de identidade física, lock, espaço, tempo e dados. Diferença de ordem só é corrigida se selecionada.
- [ ] **06.2 — Inventário de retenção:** capturar todos os campos, tipos/ordens, defaults, identidade (configuração e comportamento, sem manipular contador vivo fora do âmbito), PK/UNIQUE/CHECK/FKs e índices ordinários, dependências, ownership e ACL; prever componentes que têm de ser recriados e suas diferenças legítimas. Se a prova de uma dependência ou perfil não for suficiente, não executar a troca.
- [ ] **06.3 — Plano de reconstrução:** novas tabelas de trabalho com nomes verificados, copiar colunas por nome e tipo (não por posição), multiconjunto exato inclusive duplicados/NULL, validação pré-troca, preservar a origem, reinstalar componentes e permissões originalmente legítimas; revisão mostra toda a sequência e efeitos. Não elevar privilégios ou copiar grants de outra base.
- [ ] **06.4 — Reconstrução variável:** N colunas com permutação arbitrária, famílias de tipos de F1-03, defaults/checks de F1-04 e chaves/índices ordinários de F1-05; depois combinações com dependências elegíveis de F1-01/02. Distinguir recriação de tabela para cumprir F1 de operações destrutivas de F2.
- [ ] **06.5 — Troca definitiva:** ensaio de restauração válido, locks/revalidação do snapshot, confirmar dados, catálogo e nomes de substituição, troca transacional comprovada e recuperação segura de resultado desconhecido. Impedir reenvio de uma revisão consumida.
- [ ] **06.6 — Provas:** tabela com 3+ colunas, ordens distintas, valores repetidos e NULL, tipos/ACL/índices/constraints elegíveis, falha no meio da cópia ou da troca, colisão tardia e dependência não observada. Confirmar contagem e multiconjunto antes/depois, preservação de objetos existentes, backup e rollback real.

**Aceitação:** quando o motor exige reconstrução para a mudança F1 solicitada, o produto consegue oferecer um plano revisto, recuperar a tabela e os dados sem perda involuntária, e confirmar equivalência. Sem esconder o efeito físico ou remover dependências não selecionadas.

## F1-07 — Aceitação transversal, regressão e encerramento

### Tarefas
- [ ] **07.1 — Inventário de cobertura:** manter a tabela de rastreabilidade abaixo. Para cada combinação e variante ordinária, guardar recorte, SQL observado, commit/PR, teste positivo/negativo e restrições concretas. As atualizações de estado são feitas quando implementações são integradas; nunca por expectativa ou cor desejada.
- [ ] **07.2 — Testes durante desenvolvimento:** unitários de catálogo/AST/planeamento/identidade; testes focados por família no motor real; percurso Web de seleção → revisão → confirmação → aplicação → recomparação, incluindo controlos de autorizações legítimas e recusa clara quando metadata insuficiente.
- [ ] **07.3 — Segurança e resultados da execução:** validar duplicados, órfãos, NULL, conflitos/stale revisão, objetos não selecionados, rollback, revisão consumida e estado desconhecido. Para falhas físicas sem cenário determinístico seguro, manter prova simulada explicitamente identificada e complementar com ensaios reais ordinários (nunca confundir simulação com falha física comprovada).
- [ ] **07.4 — Interface e documentação:** matriz com `Sim`, `Sim, com restrições` e `Não`, links por operação, avisos diferenciados de limitações que efetivamente bloqueiam; SQL e efeito legíveis, confirmação adequada, seleção de dependências, erro acionável, screenshots de exemplos, sem revelar dados/credenciais. Atualizar este plano e roadmap com PR e evidência à medida que cada trabalho for integrado.
- [ ] **07.5 — Regressão final congelada:** build Release locked, unitários e testes offline, browser e cenário real por família, regressão integral funcional uma vez sobre o mesmo código final (baseline atual da PR #52: 79 cenários/2.245 checks, além de 246 novos checks Web). Integrar os novos cenários no conjunto final sem duplicar provas equivalentes. Comparar hash do produto, build e inventário, manter labs descartáveis. CI verde obrigatório; se houver alteração de código material após regressão, congelar candidato corrigido e repetir o necessário.
- [ ] **07.6 — Fecho de F1:** confirmar que todas as classes ordinárias exigidas em cada linha/motor estão funcionalmente implementadas, restrições residuais justificadas pelo motor/âmbito aprovado ou mantidas explicitamente como pendência. Não certificar F1 enquanto existir recorte ordinário esperado por implementar. PR e merge com checks aprovados, CI da main, documentação/evidência e status do roadmap atualizados. Publicação de imagem/deploy é separada.

## Rastreabilidade das 39 linhas F1

Os números abaixo referem-se à ordem das linhas F1 da matriz na base #52. Cada linha tem uma frente primária responsável pela sua cobertura; F1-07 é transversal e verifica todas. Manter a correspondência quando a matriz evoluir.

| Linha | Operação da matriz | Frente primária | Fecho da família |
|---:|---|---|---|
| 1 | Comparar objetos de origem e destino pelo catálogo | F1-07 | ⬜ Pendente de alargamento/aceitação |
| 2 | Criar schema vazio independente, owner = writer elegível | F1-01 | ⬜ Pendente de alargamento/aceitação |
| 3 | Criar schema dbo-owned elegível (SQL Server) | F1-01 | ⬜ Pendente de alargamento/aceitação |
| 4 | Criar outros schemas (com conteúdo, dependências ou owner diferente) | F1-01 | ⬜ Pendente de alargamento/aceitação |
| 5 | Criar tabela ordinária simples em schema existente | F1-02 | ⬜ Pendente de alargamento/aceitação |
| 6 | Criar tabela simples com PK elegível | F1-02 | ⬜ Pendente de alargamento/aceitação |
| 7 | Criar tabela simples com constraint UNIQUE elegível | F1-02 | ⬜ Pendente de alargamento/aceitação |
| 8 | Criar tabela nova com IDENTITY inteiro/DEFAULT/CHECK nomeados | F1-02 | ⬜ Pendente de alargamento/aceitação |
| 9 | Adicionar coluna simples nullable, sem default ou geração | F1-03 | ⬜ Pendente de alargamento/aceitação |
| 10 | Reconstrução para inverter a ordem ordinal de duas colunas | F1-06 | ⬜ Pendente de alargamento/aceitação |
| 11 | Adicionar coluna NOT NULL ou com default, incluindo migração de dados | F1-03 | ⬜ Pendente de alargamento/aceitação |
| 12 | Aumentar tamanho/capacidade de coluna (widening) | F1-03 | ⬜ Pendente de alargamento/aceitação |
| 13 | Relaxar NOT NULL → NULL sem converter tipo | F1-03 | ⬜ Pendente de alargamento/aceitação |
| 14 | Apertar NULL → NOT NULL em coluna existente, sem preencher valores | F1-03 | ⬜ Pendente de alargamento/aceitação |
| 15 | Alterar NULL ↔ NOT NULL com ACL explícita legítima | F1-03 | ⬜ Pendente de alargamento/aceitação |
| 16 | Preencher NULL com DEFAULT existente e impor NOT NULL | F1-03 | ⬜ Pendente de alargamento/aceitação |
| 17 | Usar tipos de coluna nativos ordinários em DDL tipado | F1-03 | ⬜ Pendente de alargamento/aceitação |
| 18 | Criar DEFAULT literal elegível em coluna sem default (PG: int4 não negativo) | F1-04 | ⬜ Pendente de alargamento/aceitação |
| 19 | Criar DEFAULT com outras expressões/funções válidas | F1-04 | ⬜ Pendente de alargamento/aceitação |
| 20 | Alterar DEFAULT existente | F1-04 | ⬜ Pendente de alargamento/aceitação |
| 21 | Remover DEFAULT existente | F1-04 | ⬜ Pendente de alargamento/aceitação |
| 22 | Criar CHECK nomeado e validado (PG: integer ≥ literal não negativo) | F1-04 | ⬜ Pendente de alargamento/aceitação |
| 23 | Criar CHECK com outros predicados válidos | F1-04 | ⬜ Pendente de alargamento/aceitação |
| 24 | Criar PRIMARY KEY lógica (SQL Server: nonclustered) | F1-05 | ⬜ Pendente de alargamento/aceitação |
| 25 | Criar PRIMARY KEY lógica independente sobre uma coluna PostgreSQL int4 já NOT NULL | F1-05 | ⬜ Pendente de alargamento/aceitação |
| 26 | Criar constraint UNIQUE independente numa coluna int já NOT NULL (SQL Server: nonclustered) | F1-05 | ⬜ Pendente de alargamento/aceitação |
| 27 | Criar outras constraints UNIQUE ordinárias (SQL Server: nonclustered) | F1-05 | ⬜ Pendente de alargamento/aceitação |
| 28 | Criar PRIMARY KEY clustered (SQL Server) / preferência e reorganização pontual (PG) | F1-05 | ⬜ Pendente de alargamento/aceitação |
| 29 | Criar constraint UNIQUE clustered (SQL Server) / preferência e reorganização pontual (PG) | F1-05 | ⬜ Pendente de alargamento/aceitação |
| 30 | Criar FK NO ACTION com constraint UNIQUE referenciada já existente (PG: simples ou composta elegível) | F1-05 | ⬜ Pendente de alargamento/aceitação |
| 31 | Criar FK NO ACTION com PK referenciada já existente (PG: simples ou composta elegível) | F1-05 | ⬜ Pendente de alargamento/aceitação |
| 32 | Criar FK NO ACTION com índice UNIQUE autónomo referenciado já existente (PG: só FK simples) | F1-05 | ⬜ Pendente de alargamento/aceitação |
| 33 | Criar índice ordinário não único (nonclustered/btree; sem filtro ou INCLUDE) | F1-05 | ⬜ Pendente de alargamento/aceitação |
| 34 | Criar índice UNIQUE autónomo numa coluna int já NOT NULL | F1-05 | ⬜ Pendente de alargamento/aceitação |
| 35 | Criar índice UNIQUE autónomo numa coluna GUID/UUID nativa já NOT NULL | F1-05 | ⬜ Pendente de alargamento/aceitação |
| 36 | Criar índice UNIQUE autónomo de uma coluna int nullable com política de NULL verificada | F1-05 | ⬜ Pendente de alargamento/aceitação |
| 37 | Criar índice UNIQUE autónomo composto em colunas int com ordenação padrão | F1-05 | ⬜ Pendente de alargamento/aceitação |
| 38 | Criar índice UNIQUE autónomo em smallint ou bigint com ordenação padrão | F1-05 | ⬜ Pendente de alargamento/aceitação |
| 39 | Criar índice UNIQUE autónomo com DESC e posição explícita dos NULL quando suportada pelo motor | F1-05 | ⬜ Pendente de alargamento/aceitação |

## Registo de entregas

| Frente/sub-tarefa | Recorte efetivamente integrado | PR | Evidência | Estado |
|---|---|---|---|---|
| Base #52 | PK/UNIQUE PostgreSQL nativas: criação lógica, preferência e reescrita pontual | [#52](https://github.com/mmpmendes/bluegate-community/pull/52) | 2.491 verificações reais; [TESTING](TESTING.md#validação-final-f1-clustering-nativo-postgresql) | ✅ Recorte inicial integrado |

Adicionar uma linha por entrega real e atualizar as checkboxes correspondentes. Não marcar uma frente inteira como concluída apenas porque um novo recorte passou.
