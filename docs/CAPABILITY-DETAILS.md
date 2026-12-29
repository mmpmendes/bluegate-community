# Detalhe de capacidades — Bluegate Community

[← Voltar à matriz de leitura rápida](CAPABILITY-MATRIX.md) · [Roadmap](ROADMAP.md)

Este documento preserva os limites **atuais** de cada recorte. Para a cobertura final esperada de todas as funcionalidades no âmbito (incluindo as operações restritas ou ainda não implementadas), segue a fase-alvo da matriz e a checklist do roadmap. Packaging futuro está no plano; distribuição de binários exige decisão separada.

Esta matriz distingue o que se espera de uma ferramenta de comparação e sincronização de bases de dados do que o Bluegate Community já implementa. Não é uma percentagem de conclusão: uma capacidade pequena e uma classe inteira de DDL não têm o mesmo peso.

## Como ler os estados

A [matriz de leitura rápida](CAPABILITY-MATRIX.md) responde apenas à operação indicada: ✅ Sim, 🟡 Sim, com restrições, ou ❌ Não (eventualmente com capacidade auxiliar para gerar SQL ou detetar). As [restrições por operação e motor](CAPABILITY-RESTRICTIONS.md) explicam os recortes funcionais assinalados na matriz rápida. Nas tabelas técnicas abaixo, o texto junto de cada símbolo descreve o modo técnico e o seu limite, não um estado adicional da matriz rápida: inventário não equivale à operação completa, e exportação manual não equivale à aplicação.

| Estado | Significado |
|---|---|
| ✅ **Implementado e comprovado** | A funcionalidade existe. Nas linhas de escrita, há aplicação automática comprovada **apenas para o subconjunto elegível** e após aprovação e guardas. Nas linhas de leitura/interface, significa utilização implementada, não autorização para escrever. |
| 🟡 **Parcial / exportação manual** | Existe um subconjunto tipado, com limites; nas linhas DDL/DML marcadas manual, pode gerar e rever SQL para casos comprovados, mas **não** aplicar automaticamente. |
| 👁 **Inventário / relatório** | O objeto ou condição pode ser observado, comparado como metadata, ou mostrado como indeterminado/contagem; não se promete SQL selecionável nem alteração. |
| ❌ **Não suportado** | A funcionalidade ainda não existe no âmbito validado. Ver a fase-alvo na matriz de leitura rápida; não aplicável e fora do âmbito atual são distintos. |

A coluna **Capacidade esperada** é o objetivo funcional a avaliar, não uma promessa de implementação. Os estados indicam apenas a cobertura atual. Uma operação com parte do SQL comprovada, mas dependências desconhecidas, não herda elegibilidade. Para as condições exatas por classe e motor, a [matriz técnica de cobertura](DOCKER-CATALOG-SUPPORT.md) é a referência detalhada; os [testes](TESTING.md) e o código são a prova.

**Ambiente comprovado:** SQL Server 2022, PostgreSQL 17 e interface Web local/Docker Linux-x64 com bases sintéticas. SQL Server 2025 pertence à família de catálogo reconhecida, mas ainda não foi retestado nesta evolução; outras versões SQL Server ficam limitadas a inventário se a metadata puder ser lida. Igualdade global não é certificada.

## 1. Estrutura (DDL)

| Capacidade esperada | SQL Server | PostgreSQL | Limite atual / próximo passo |
|---|---|---|---|
| Inventariar e alinhar objetos da origem e destino | ✅ Catálogo + ScriptDom restrito | ✅ Catálogo | Definição observada, filtros e estado indeterminado explícito; não equivalem a igualdade global. |
| Criar schema novo | ✅ Schema independente vazio, owner SQL user = writer efetivo; 🟡 dbo manual | ✅ Um schema novo vazio independente, owner = writer efetivo PG17; 🟡 restantes manuais | SQL Server exige metadata do principal equivalente, sem objetos/tipos/XML/default schema/ACL/ext properties e CREATE SCHEMA; PostgreSQL exige empty namespace/dependências/ACL/defaults/search_path padrão sem reservas, writer ordinário equivalente com CREATE na base. Não altera grants/ownership existentes. |
| Alterar owner/permissões ou configuração de schema existente | 👁 Inventário | 👁 Inventário | Alterações de ownership/ACL não são geradas. |
| Criar sequência independente | 🟡 Manual, sequência inteira | 🟡 Manual, sequência independente | Configuração, não sincronização do contador vivo; dependências de schema verificadas. SQL Server não prova de forma inequívoca ausência histórica de alocação via catálogo suportado; automático permanece bloqueado. |
| Alterar configuração de sequência existente | 🟡 Manual, subconjunto restrito | 👁 Inventário | SQL Server sem RESTART/cycle/troca tipo/sentido/start ou redução de limites; PostgreSQL não gera ALTER SEQUENCE para alteração não comprovada. |
| Espelhar/reiniciar contador vivo, identity ou sequence owned/serial | ❌ Não suporta | ❌ Não suporta | Não manipula automaticamente o estado de alocação de identificadores. |
| Criar tabela ordinária simples com colunas e PK/unique elegíveis | ✅ Aplicação atómica | ✅ Aplicação atómica | Schema já existente, todos os componentes elegíveis; sem reconstrução arbitrária. |
| Criar tabela complexa, com objetos/dependências adicionais | 👁 Inventário se não comprovada | 🟡 Manual em classes ordinárias suportadas | Dependências explicitadas; apenas heap ordinária simples sem dependências fora da política pode ser aplicada. |
| Criar tabela nova com IDENTITY inteiro, DEFAULT literal nomeado e CHECK trusted, PK/UNIQUE comuns | 🟡 Manual restrito, grupo atómico | 👁 Inventário fora do subconjunto existente | SQL Server exige esquema/contexto equivalentes e criação integral; seed/increment não são o estado vivo. Não aplica automaticamente. |
| Adicionar coluna simples nullable a tabela existente | ✅ Aplicação | ✅ Aplicação | Coluna independente, tipo comprovado, sem default/computed/identity/generated/alterações indiretas. |
| Adicionar coluna NOT NULL/default em tabela com dados | 👁 Inventário | 👁 Inventário | Exige migração de dados comprovada; não deduz conversões. DEFAULT independente de coluna já existente é outra classe. |
| Alterar tipo/comprimento/precisão/collation de coluna | 🟡 Widening finito manual | 👁 Inventário para conversão de tipo | SQL Server varchar/nvarchar/varbinary e widening numérico sem perda de capacidade, preservando nullability/collation e dependências; não shrink, conversão arbitrária ou rebuild. |
| Alterar nullability sem converter tipo | 🟡 Relaxar NOT NULL automaticamente para int/bigint em heap independente; outros inteiros elegíveis apenas manuais | ✅ SET/DROP NOT NULL restritos a uma coluna int4 independente no PG17 | Exige restantes metadados equivalentes, dependências vazias comprovadas, writer autorizado e lock exclusivo. PostgreSQL verifica definição, cobertura de catálogo e os objetos não selecionados antes de commit. O SET NOT NULL valida as linhas existentes sob lock exclusivo e reverte se encontrar NULL. Nenhuma linha é preenchida. SQL Server 2022: aplicação automática apenas para uma coluna int/bigint em heap independente com evidência nativa e observação física, validada na PR #40. |
| Criar DEFAULT em coluna já existente | ✅ DEFAULT literal nomeado restrito | ✅ DEFAULT int4 literal não negativo independente, PG17; 🟡 restantes comprovados manuais | SQL Server sem default anterior, sem WITH VALUES, não preenche dados existentes; PostgreSQL coluna existente sem default, heap inteiro equivalente e owner ordinário, prova CONST nativo sem cast/função/dep, uma seleção. Só altera INSERTs futuros que omitem a coluna ou usam DEFAULT; linhas existentes não mudam. |
| Alterar/remover DEFAULT existente | 👁 Inventário | 🟡 Manual, casos comprovados | SQL Server não faz replacement de constraint; PostgreSQL SET/DROP DEFAULT em coluna suportada. |
| Criar CHECK independente de tabela/colunas | ✅ CHECK nomeado confiável restrito | ✅ CHECK inteiro >= literal não negativo restrito; 🟡 demais válidos manuais | SQL Server AST/metadata e collation comprovadas; PostgreSQL 17 operador nativo int4, VAR/CONST sem cast, heap equivalente com owner ordinário, sem índices/FK/triggers/ACL de coluna e dependências especiais. Valida linhas existentes; falha reverte seleção atómica. |
| Criar PK/UNIQUE nonclustered nomeado em tabela existente | ✅ Aplicação restrita | ✅ UNIQUE independente PG17 em uma coluna int4 já NOT NULL; 🟡 PK e demais UNIQUE manuais | SQL Server verifica índice de suporte, duplicados e locks. PG17 UNIQUE não deferrable, NULLS DISTINCT padrão, btree implícito exato/owner/namespace/deps, heap equivalente sem outros índices/constraints. Duplicados causam rollback, não altera dados/nullability. PK/unique de nova tabela simples continua elegível. PK independente em heap existente fica manual: REPLICA IDENTITY DEFAULT pode passar implicitamente a usar o novo PK; não alterar a configuração para desbloquear aplicação. |
| Criar PK/UNIQUE clustered ou equivalente físico em tabela existente | 🟡 Manual, heap sem índices existentes | 👁 Inventário de clustering físico | SQL Server apenas caso comprovado/filegroup predefinido; não mover filegroups nem reorganizar estruturas arbitrárias. |
| Criar FK nomeada entre tabelas existentes | ✅ Aplicação NO ACTION restrita | ✅ NO ACTION imediata restrita PG17, UNIQUE, PK ou índice UNIQUE autónomo preexistente; 🟡 outras FK válidas ordinárias | SQL Server trusted/enabled, key referenciada equivalente; PG17 duas heaps independentes no mesmo schema, int4 já NOT NULL, chave referenciada equivalente nas duas bases e quatro triggers RI nativas, com prova de dependência específica para o índice autónomo, owner ordinário. Sem auto-referência/cascatas; bloqueia ambas as tabelas e valida órfãos. FK com RI desativadas/ausentes ou não padrão apenas inventário (não igual a FK enforcing). |
| FK CASCADE/SET NULL/SET DEFAULT, auto-referência ou referenciada não certificada | 👁 Inventário quando bloqueada | 🟡 Manual, só FK válida provada | Sem aplicação automática dessas classes; DML com efeitos indiretos não comprováveis fica bloqueada nos dois motores. |
| Criar índice autónomo, inclusive UNIQUE | ✅ Nonunique nonclustered ordinário; ✅ UNIQUE autónomo nonclustered de uma coluna int já NOT NULL ou nullable no recorte restrito, SQL Server 2022, heap independente; 🟡 demais | ✅ Um índice btree nonunique simples elegível PG17; ✅ UNIQUE autónomo novo sobre colunas smallint, integer ou bigint distintas, nullable ou NOT NULL em heap independente, com direção e posição dos NULL por chave e política NULLS DISTINCT ou NULLS NOT DISTINCT; 🟡 outros btree manuais | Locks exclusivos, metadata/owner/namespace e índices existentes exatos, pós-condições; altera armazenamento/planos, não linhas. SQL UNIQUE seleciona apenas um, sem outros índices/constraints, dependências estáticas/ACL de coluna comprovadas, IGNORE_DUP_KEY=OFF explícito, duplicados revertem. PG: chave inteira nativa ASC default, sem filtro, expressão, INCLUDE, opclass especial ou tablespace custom. UNIQUE PG17 seleciona só um índice independente (sem constraint, PK ou outros índices/FK/dependentes), replica identity intacta e política de NULL preservada. Duplicados causam rollback conforme a política do índice. Não reconstruir índices especiais arbitrariamente. |
| Índice UNIQUE autónomo em coluna int nullable existente (SQL Server) | ✅ Auto, recorte SQL Server 2022 validado | ✅ Auto, recorte PG17 já validado | SQL Server 2022: uma única chave int nativa ASC em heaps ordinárias equivalentes, nullability explicitamente igual, sem defaults/computed, outros índices/constraints/FK/dependentes, com restrições de owner, catálogo/lock e writer anteriores. IGNORE_DUP_KEY=OFF explícito: no SQL Server um índice único simples não filtrado permite no máximo um NULL. Duplicados preexistentes (inclusive dois NULL) causam rollback integral; a coluna permanece nullable. [PR #42](https://github.com/mmpmendes/bluegate-community/pull/42) integrada com gate real e CI. |
| Alterar/substituir índice ou constraint existente | 👁 Inventário | 👁 Inventário | Não gerar replacement arbitrário nem fabricar estratégia de rebuild. |
| Criar view ordinária | ✅ Aplicação de projeção direta simples | ✅ View nova de projeção direta int4 restrita PG17; 🟡 demais ordinárias manuais | SQL Server e PostgreSQL só CREATE source-only no recorte automático. PG17 AST integral e SQL canónico, heap equivalente no mesmo schema, colunas/owner/ACL/default ACL e namespaces de view/rowtype/array comprovados. Sem joins, filtros, alias, funções ou casts, sem replacement/grants. |
| Alterar view existente e dependências | 🟡 Manual restrito | 🟡 Manual, igualdade da forma de saída | SQL Server parser/metadata/dependências verificáveis; PostgreSQL CREATE OR REPLACE sem alteração de forma de saída comprovada. |
| Funções SQL, procedures e módulos | 🟡 Manual restrito | 🟡 Manual, funções escalares SQL-standard novas; 👁 procedures e restantes | SQL Server assinatura/definição/referências verificáveis, incluindo EXEC estático com resolução AST/catálogo e dependências transitivas. PostgreSQL 17: RETURN SQL parseado, assinatura nativa escalar, dependências estáticas completas, CREATE estrito sem substituir; sem copiar owners/ACL nem aplicação automática. Referências não comprovadas não elegíveis. |
| Triggers de tabela (DDL de definição) | 🟡 Manual restrito | 👁 Inventário | SQL Server CREATE AFTER em tabela ordinária, incluindo heap vazio de índices/constraints, parent equivalente e referências comprovadas; sem replicação/ordem especial, nunca aplicação automática. |
| Tipos de coluna nativos ordinários | ✅ Classes tipadas elegíveis | ✅ Classes tipadas elegíveis | Apenas os tipos/configurações explicitamente provados pelo gerador DDL; não equivale a todos os tipos do motor. |
| Criar enum/custom type independente | 👁 Inventário de tipo custom | ✅ Aplicação de enum novo independente, PostgreSQL 17; 🟡 restantes criações comprovadas | Só um tipo, schema existente equivalente, labels/array implícito/namespace/metadata e independência completa comprovados; papel ordinário equivalente e writer distinto que seja o proprietário revisto. Sem copiar ownership/ACL. Enum com schema/coluna/dependências mantém-se manual; sem remoção de enum nem DML custom. |
| Adicionar labels a enum existente preservando ordem | 👁 Inventário | 🟡 Manual, PostgreSQL 17 | Subsequência estrita; sem remoção, rename ou reorder; sem ACL explícita, defaults custom ou event trigger ativo; metadata comprovada. Transação exclusiva só de ALTER TYPE, verificar identidade/backup e recomparar após commit. |
| Tipos especiais, arrays/domain/UDT, spatial/XML/vector fora da classe provada | 👁 Inventário quando observável | 👁 Inventário quando observável | Sem declaração de export/aplicação generalizada; ampliar classe por classe. |
| DROP schema/tabela/coluna/constraint/index/view/sequence | 🟡 Manual, schema vazio/sequence/view independente | 🟡 Manual, RESTRICT para classes suportadas | PostgreSQL apenas remoção suportada com opção destrutiva, revisão e dependências; sem enum DROP ou aplicação automática. SQL Server exige destino físico observado, opção destrutiva, backup, janela exclusiva e guardas atuais; sem DROP tabela/coluna/constraint/index ou aplicação automática. |
| Partições, temporal, ledger, RLS, foreign/materialized e outros objetos físicos especiais | 👁 Inventário quando observável | 👁 Inventário quando observável | Estado/cobertura indeterminados quando necessário; não reconstrói estas estruturas. |
| Permissões, roles/users, policies, ownership e grants | 👁 Inventário | 👁 Inventário | Não transfere logins, acessos, grants ou ownership. Verificar manualmente políticas/direitos. |
| Sincronização global de toda a BD ou grupos de DDL nativa arbitrária | ❌ Não suporta | ❌ Não suporta | Sem engine DacFx, rebuild/nativa arbitrária ou promessa de equivalência global; plano selecionado por classe. |

Em operações de aplicação, qualquer trigger DDL ativo na base ou servidor (SQL Server) ou event trigger ativo (PostgreSQL), metadata incompleta ou revisão do destino não comprovada pode impedir a aplicação. A inexistência de SQL selecionável é uma proteção e não uma indicação de que não há diferenças.

## 2. Dados (DML)

| Capacidade esperada | SQL Server | PostgreSQL | Limite atual / próximo passo |
|---|---|---|---|
| Comparar a mesma tabela compatível | ✅ | ✅ | Estrutura/tipo/nullability/collation suportados, identidade por coluna; uma tabela por comparação de dados. |
| Detetar linhas iguais, diferentes, só origem/só destino | ✅ | ✅ | Comparação por chave; valores NULL, vazio e ausência de linha distintos. |
| Identificar PK/unique estável e chave composta | ✅ | ✅ | PK/unique enforced, não-null e colunas/tipos compatíveis em ambos; não adivinhar ordinais ou chaves. |
| Indicar chave de comparação manual | ✅ | ✅ | Validação de unicidade e NULL dos dois snapshots, até 32 colunas na Web; não assumir constraint persistente. |
| Alinhar dados sem chave estável, esquema incompatível ou tabela especial | 👁 Relatório/contagens | 👁 Relatório/contagens | Sem fabricar alinhamento de linhas/escrita elegível; corrigir esquema ou mapa suportado primeiro. |
| Comparar inteiros, decimal/numeric, money e booleanos | ✅ Subconjunto tipado | ✅ Subconjunto tipado | Tipos nativos verificados pelo provider, incluindo números com representação canónica; operações sujeitas a limites. |
| Comparar textos, binários e identificadores GUID/UUID | ✅ Subconjunto tipado | ✅ Subconjunto tipado | Texto/agrupamento por chave byte-exact e collation compatível; colisões de chave equivalentes na BD são verificadas. |
| Comparar datas, timestamps/time e números de ponto flutuante | ✅ Subconjunto tipado | ✅ Subconjunto tipado | Tipo/precisão/canonicalização suportados; tipos não elegíveis para chave não se tornam chave. |
| Comparar JSON nativo | 👁 Tipos JSON nativos não suportados | ✅ json/jsonb suportados no subconjunto de dados | SQL Server JSON armazenado em texto suportado pode ser comparado como texto, não semanticamente como JSON. |
| Comparar dados de enum/custom types, arrays/domain/spatial, masked/encrypted/hidden | 👁 Contagens/inventário | 👁 Contagens/inventário | Enum DDL exportável não implica DML; não promete comparação de valores custom. |
| Selecionar uma linha ou apenas uma célula | ✅ | ✅ | As demais diferenças permanecem por aplicar; chave/identity/generated não são atualizados como células normais. |
| Inserir linhas em falta | ✅ Aplicação se elegível | ✅ Aplicação se elegível | Verifica ausência, existência de dependências e número esperado de linhas; identity/serial/generated não elegíveis para inserção automática. |
| Atualizar células selecionadas | ✅ Aplicação se elegível | ✅ Aplicação se elegível | Valores originais, fingerprints, permissões, dependências e locks revalidados; não atualiza chave arbitrariamente. |
| Eliminar linhas exclusivas | ✅ Aplicação se elegível | ✅ Aplicação se elegível | Destrutivo: exige opção/confirmação adicional, metadata e dependências seguras. |
| Editar valores de chave/identity/generated como célula | ❌ Não suporta | ❌ Não suporta | Sem alteração arbitrária de chave ou reatribuição/reseed; comparar/exportar só dentro dos limites comprovados. |
| Preservar identity/serial durante inserção | 🟡 Manual dentro do subconjunto | 🟡 Manual dentro do subconjunto | Não reseed/inserção automática não comprovada; revisar alocação e efeitos. |
| Automatizar DML com cascatas, filhos invisíveis RLS, triggers ou metadata incompleta | 🟡 Relatório/exportação só se comprovado | 🟡 Relatório/exportação só se comprovado | Bloqueio automático fail-closed, nunca inferir ausência de filhos não visíveis. |
| Sincronização automática de todas as tabelas / resolução de conflitos massiva | ❌ Não suporta | ❌ Não suporta | Operações selecionadas, com tabela e revisão explícitas; não modo replicação. |
| Comparação de volumes e paginação sem carregar toda a grelha | ✅ Fluxo para spool efémero | ✅ Fluxo para spool efémero | Web: quota 1–2048 MiB (reserva livre de 2 GiB), páginas 25/50/100; CLI 1–32768 MiB conforme espaço. Limites por célula binária >4 MiB, texto >1 Mi-caracter e linha >8 MiB param com erro seguro, sem truncar. Sem SLA ou garantia de volume arbitrário. |
| Exportar SQL/JSON verificável e manual | ✅ | ✅ | SQL integral, parâmetros e hashes; cópia de backup e revisão são responsabilidade do operador. |

## 3. Fluxo de utilização, segurança e disponibilidade

Estados nesta secção representam a funcionalidade de utilização/segurança, não capacidade de escrita em todos os objetos. A implantação é a mesma para ambos os motores.

| Capacidade esperada | SQL Server | PostgreSQL | Limite atual / próximo passo |
|---|---|---|---|
| Dois painéis origem/destino, filtros Tudo / Iguais / Diferentes | ✅ | ✅ | Pesquisa e filtros de objetos/linhas; cobertura técnica explícita. |
| UI Web responsiva, detalhe, paginação e tema | ✅ | ✅ | Seleção por coluna/célula/linha; valores completos sob pedido, não inferir informação de um resumo. |
| Pré-visualização SQL antes de qualquer execução | ✅ | ✅ | Separadores seleção/riscos, SQL de exportação, comandos/parâmetros aprováveis e detalhe técnico; não executar SQL arbitrário. |
| Identidade física origem/destino e writer separado | ✅ | ✅ | Recusa de mesma BD por alias/interfaces e destinos não comprovados. PostgreSQL pode exigir identificador de cluster; OIDs coincidentes sem prova ficam bloqueados. |
| TLS normal validado / exceção de laboratório restrita | ✅ | ✅ | SQL auth nomeada em Docker; PostgreSQL VerifyFull. Sem credenciais de arranque; opção de laboratório desativada normalmente. |
| Microsoft Entra/Azure no driver SQL Server do perfil | ❌ Não suporta | ❌ Não aplicável | SqlClient core sem provider adicional; usar apenas autenticação suportada. |
| Plano/hash de uso único, aprovação, backup/restauro e prazo | ✅ | ✅ | Revisão até 10 min; confirmação explícita, conta distinta, revalidação antes da escrita. Backup/restauro confirmado pelo operador; Bluegate não é uma ferramenta autónoma de backup. |
| Transação, locks, rollback e resultado COMMIT desconhecido | ✅ | ✅ | Classes elegíveis e controlos provados; não repetir sem inspecionar se COMMIT desconhecido. |
| Cancelar operação e recomparar | ✅ | ✅ | Cancelamento é pedido, não garantia; verificar confirmação/estado. |
| Sessão efémera, fecho, inatividade e revogação | ✅ | ✅ | Sessão única, predefinição 30 min de inatividade; operações ativas terminam/cancelam antes de fechar. Não se garante zeroização forense. |
| Histórico temporário de operações e revisão | ✅ | ✅ | Histórico de sessão, não auditoria persistente ou armazenamento central. |
| CLI para comparar e gerar planos | ✅ | ✅ | Código-fonte disponível para desenvolvimento; CLI não executa aplicação SQL. |
| Execução Docker/Linux x86-64 local | ✅ | ✅ | RID linux-x64, loopback, non-root/rootfs read-only/tmpfs, versão de base pinada. Construção local; sem imagem pública. |
| Cliente desktop/instalador nativo, releases Windows/macOS | ❌ Não disponível neste perfil | ❌ Não disponível neste perfil | Desenvolvimento .NET e browser local não significam pacote nativo distribuído. |
| Multiutilizador, autenticação de contas, serviço Internet | ❌ Não suporta | ❌ Não suporta | Operador único confiável; túnel SSH autenticado quando necessário, firewall/ACL de saída. |
| Migração entre motores (SQL Server ↔ PostgreSQL) | ❌ Não suporta | ❌ Não suporta | Apenas entre bases do mesmo motor. |

## 4. Evolução esperada — sem percentagens ou compromisso de datas

A matriz revela as áreas parcialmente implementadas: já existe um núcleo seguro de comparação, seleção, revisão/exportação e aplicação restrita. A evolução é incremental, por classe de operação. Para que uma classe manual passe a ✅ escrita automática, exige plano tipado, prova negativa, locks/revalidação adequados, pós-condições e ensaio real descartável.

| Área esperada | Situação | Direção para evolução |
|---|---|---|
| Mais cobertura SQL Server DDL e dependências | 🟡 | Recuperar exportação tipada segura de mais módulos/objetos, alterações/replacements e remoções restritas; só depois considerar aplicação automática adicional. |
| Mais cobertura de tipos e DDL PostgreSQL | 🟡 | Ampliar casos comprovados de tipos/objetos e aplicação, mantendo as restantes criações enum e adição de labels manuais até nova prova; não inferir conversões. |
| DML em estruturas especiais / dependências complexas | 🟡/👁 | Provar classes específicas sem cascatas involuntárias ou efeitos invisíveis; se não verificável, manter bloqueio. |
| Compatibilidade de versões e maiores escalas | 🟡 | Ensaiar novas versões e volumes em ambientes descartáveis, com métricas repetíveis. Limites configuráveis não são prova de desempenho de produção. |
| UX e documentação | ✅ Núcleo; evolução contínua | Melhorar descoberta de cobertura, explicações de bloqueio, experiência de revisão e exemplos, mantendo o fluxo de aprovação. |
| Sincronização cross-engine, multiutilizador, releases binárias | ❌ Fora do âmbito atual | Decisões separadas; a matriz não cria compromisso de implementação. |

**Referências de manutenção:** [matriz técnica DDL](DOCKER-CATALOG-SUPPORT.md), [guia ilustrado](USAGE.md), [segurança](SECURITY.md), [testes e gates reais](TESTING.md), [distribuição](DISTRIBUTION.md). Os adaptadores em [SQL Server](../src/DbCompare.SqlServer/), [PostgreSQL](../src/DbCompare.PostgreSql/), [dados](../src/DbCompare.Data/) e [guardas Web](../src/DbCompare.Web/) implementam as regras. Atualizar este detalhe, a [matriz de leitura rápida](CAPABILITY-MATRIX.md) e a checklist do [roadmap](ROADMAP.md) em cada PR que altere cobertura, distinguindo prova unitária/inventário de aplicação real em fixture.
