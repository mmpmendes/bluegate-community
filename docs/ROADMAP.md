# Roadmap — Bluegate Community

**Objetivo final:** implementar todas as funcionalidades esperadas da [matriz de capacidades](CAPABILITY-MATRIX.md) que pertencem ao âmbito do projeto, incluindo o que hoje está restrito, só gera SQL, só deteta diferenças ou não está implementado. O resultado é uma ferramenta genérica para comparar, gerar planos e sincronizar estrutura (DDL) e dados (DML) entre bases do mesmo motor. Não é uma corrida para transformar amarelos em verdes: importa entregar cada operação funcional, com cobertura completa da classe esperada e segurança comprovada.

A matriz mantém **estado atual por motor** e **fase-alvo**. ✅ Sim significa que a operação indicada funciona; 🟡 Sim, com restrições significa que funciona no [recorte validado](CAPABILITY-RESTRICTIONS.md). Para operações de escrita, Sim significa aplicação revista, aprovada e protegida pelas guardas. Nenhum destes estados, por si só, significa que toda a classe esteja concluída. A checklist abaixo entrega o conjunto completo de operações de cada fase; se uma PR resolve apenas um recorte, regista-se essa entrega e mantém-se o restante trabalho em aberto. Não se infere uma percentagem de conclusão nem se inventam datas.

## Ponto de partida

O núcleo compara estruturas e dados, seleciona diferenças individualmente, pré-visualiza o SQL, exporta scripts e aplica alterações elegíveis com revisão explícita. Nesta revisão, as PRs #29 e #30 estão integradas (FK PostgreSQL com PRIMARY KEY referenciada preexistente e índice UNIQUE autónomo PG17 num recorte restrito). Foram promovidos 12 recortes de DDL à aplicação automática; este é o ponto de partida, não a conclusão das famílias nem o âmbito final.

## Plano por fases

| Fase-alvo | Estado | Entrega esperada |
|---|---|---|
| F1 · DDL essencial | 🟡 Em curso | Schemas, tabelas, colunas, defaults, constraints e índices ordinários funcionais. |
| F2 · DDL completo | Planeado | Sequências, alterações/remoções, módulos, tipos, objetos especiais, segurança e plano de esquema completo. |
| F3 · DML completo | Planeado | Dados, alinhamento, tipos, relações e sincronização coordenada de múltiplas tabelas. |
| F4 · Validação e utilização | Evolução contínua | Versões, escala, UI, segurança transversal, documentação e instalação/packaging. |

As fases são a ordem de trabalho principal. Melhorias independentes ou validação podem prosseguir em paralelo sem interromper a implementação. Uma fase só é concluída quando as linhas da matriz com esse alvo têm entrega funcional e prova de cobertura para as classes aplicáveis a cada motor.

### F1. DDL essencial — em curso

- [x] **Recorte concluído:** FK NO ACTION sobre PRIMARY KEY preexistente no PostgreSQL 17: [PR #29](https://github.com/mmpmendes/bluegate-community/pull/29), 630 testes unitários e 3.613 verificações reais; CI da PR e pós-merge aprovados. Criar nova PK em tabela PostgreSQL existente ainda é manual e continua na checklist abaixo.
- [x] **Recorte concluído:** índice UNIQUE autónomo PostgreSQL 17 para uma coluna integer já NOT NULL em heap independente, btree simples e sem alterar PK, constraints, dados ou replica identity: [PR #30](https://github.com/mmpmendes/bluegate-community/pull/30), 659 testes unitários e 3.978 verificações reais (incluindo 360 do novo recorte UNIQUE); [CI da PR](https://github.com/mmpmendes/bluegate-community/actions/runs/52481538532) aprovado, [CI pós-merge](https://github.com/mmpmendes/bluegate-community/actions/runs/52481726983) aprovado.
- [x] **Recorte concluído:** índice UNIQUE autónomo PostgreSQL 17 numa chave int4 nullable ou NOT NULL, com NULLS DISTINCT ou NULLS NOT DISTINCT. A [PR #33](https://github.com/mmpmendes/bluegate-community/pull/33) preserva a nullability e a política de NULL da origem. Foram executados 674 testes unitários e 393 verificações focadas, incluindo rollback por NULL duplicado e aplicação no Chromium.
- [x] **Recorte concluído:** chaves compostas int4 distintas em btree UNIQUE autónomo PostgreSQL 17. A [PR #34](https://github.com/mmpmendes/bluegate-community/pull/34) preserva ordem e política de NULL e verifica uma dependência nativa por coluna. Foram executados 679 testes unitários e 419 verificações focadas, incluindo rollback por tuplo duplicado e aplicação no Chromium.
- [x] **Recorte concluído:** índices UNIQUE autónomos PostgreSQL 17 com chaves smallint ou bigint, incluindo compostas com integer. A [PR #35](https://github.com/mmpmendes/bluegate-community/pull/35) verifica as opclasses nativas e preserva os valores extremos. Foram executados 681 testes unitários e 464 verificações focadas.
- [x] **Recorte concluído:** ordenação ASC/DESC e posição de NULL por chave em índices UNIQUE autónomos sobre colunas inteiras ordinárias PostgreSQL 17. A [PR #36](https://github.com/mmpmendes/bluegate-community/pull/36) verifica os bits nativos e preserva a ordenação no SQL revisto. Foram executados 685 testes unitários e 489 verificações focadas.
- [ ] Completar as variantes de índices UNIQUE autónomos PostgreSQL para outros tipos e heaps ordinárias aplicáveis.
- [x] **Recorte concluído:** FK NO ACTION sobre btree UNIQUE autónomo PostgreSQL 17 já existente e equivalente nas duas bases, entre duas heaps independentes e sobre colunas int4 já NOT NULL. A [PR #32](https://github.com/mmpmendes/bluegate-community/pull/32) aplica apenas a FK. Os 670 testes unitários e as 411 verificações do gate focado cobrem a escolha do índice pelo motor, as quatro triggers RI, integridade dos dados e rollback.
- [ ] Completar as variantes de FK NO ACTION sobre índices UNIQUE autónomos, incluindo chaves compostas e outros tipos aplicáveis, com a mesma prova de dependências e integridade referencial.
- [ ] Schemas: completar comparação e criação, incluindo owners e dependências admitidos no plano. Alterações de direitos e ownership passam pela política de segurança em F2; não conceder direitos ao writer para desbloquear a operação.
- [ ] Tabelas e colunas ordinárias: criação com IDENTITY/defaults/CHECK/chaves; adicionar colunas NOT NULL/default em tabelas com dados, com estratégia de migração, validação e preservação de valores.
- [x] **Recorte concluído:** DROP NOT NULL numa única coluna int4 de uma heap independente PostgreSQL 17. A [PR #37](https://github.com/mmpmendes/bluegate-community/pull/37) verifica schema, proprietário, colunas, dependências e mantém intactos os dados. Foram executados 694 testes unitários e 166 verificações focadas.
- [x] **Recorte concluído:** SET NOT NULL numa única coluna int4 de heap independente PostgreSQL 17, com validação nativa dos dados existentes sob lock exclusivo, rollback em caso de NULL e preservação dos dados. A [PR #38](https://github.com/mmpmendes/bluegate-community/pull/38) passou 698 testes unitários e 269 verificações focadas (4.780 verificações reais na regressão completa); [CI da PR aprovado](https://github.com/mmpmendes/bluegate-community/actions/runs/52536503197).
- [ ] **Candidato em validação:** aplicação automática SQL Server 2022 para relaxar uma coluna int/bigint existente, com prova de dependência e identidade física, writer legítimo, locks e pós-condições exatas. Não assinalar conclusão sem build, gates reais, regressões e CI do commit exato.
- [ ] Completar as variantes de relaxamento de NOT NULL, aperto de NOT NULL e widening finito. O aperto e as alterações estruturais exigem validação dos dados existentes e dos efeitos. Conversões e reduções complexas pertencem à F2.
- [ ] Completar DEFAULT/CHECK, PK, UNIQUE e FK NO ACTION nas tabelas ordinárias, incluindo chaves compostas, backing index e variantes válidas de cada motor. Tratar efeitos de identidade de replicação, constraints e índices através de revisão explícita e prova, não presumir equivalência só por nome.
- [ ] Completar criação de índices ordinários únicos/não únicos e chaves físicas clustered quando aplicáveis, com definição exata, concorrência, armazenamento e sem alteração involuntária dos registos.

**Critério de saída F1:** todas as linhas F1 da matriz funcionam no âmbito esperado de cada motor, não apenas as versões atuais restritas. Cada operação permite selecionar, rever e aplicar de forma controlada (com decisões explícitas quando necessárias); fixtures reais provam definição/catálogo, identidade física, dados e objetos não selecionados intactos, deteção de alteração após revisão, validação de duplicados/órfãos e rollback em caso de falha. Uma variante ainda restrita, só com SQL manual, só inventariada ou assinalada com ❌ Não é uma lacuna por fechar, não uma entrega equivalente à classe completa.

### F2. Cobertura DDL completa

- [ ] **Sequências/contadores:** comparar, criar e alterar configurações; desenhar sincronização e reinício/reseed controlados quando aplicáveis a sequence/identity/serial, incluindo estado de alocação, colisões, dependências e estratégia de recuperação. Não inferir ausência de uso histórico nem reiniciar contadores sem decisão explícita.
- [ ] **Alterações estruturais com dependências:** tabelas complexas, conversão e redução de tipos, mudança de collation, índices filtrados/INCLUDE/expressão quando aplicáveis, substituição de constraint/índice, FK com cascata/auto-referência e outras variantes. Provar fecho e ordenação, impacto nos dados e operações de migração com validação/backup/rollback ou recuperação demonstrada.
- [ ] **Views, funções, procedures e triggers:** ampliar criação e alteração de definições válidas, dependências estáticas, assinatura, forma de saída, contexto de execução e triggers por motor. Tratar referências complexas mediante prova de resolução, não por cópia de SQL não analisado.
- [ ] **Tipos especiais:** comparação, criação, alteração, dependências e remoção de enums, labels, arrays, domains, UDT, XML/spatial/vector e outros tipos de cada motor. Distinguir adição de mudança destrutiva e desenhar a migração de consumidor/dados nos casos necessários.
- [ ] **Objetos físicos/especiais:** sair do inventário e chegar a comparação, plano tipado e aplicação de partições, estruturas temporais/ledger, foreign tables, materialized views ou equivalentes e RLS, quando aplicáveis. Provar semântica e contexto de execução, inclusive atributos que não se representam apenas por CREATE TABLE.
- [ ] **Segurança de catálogo:** comparar e sincronizar logins, roles/users, ownership, grants/permissões e políticas com autorização explícita, identificação de principais, lei do menor privilégio e impacto comprovado. Nunca elevar o próprio writer, copiar segredos ou desativar políticas/guardas para obter elegibilidade.
- [ ] **Remoções DDL:** suportar DROP de schema, tabela, coluna, constraint, índice, view, sequência, tipo e módulo/trigger conforme dependências e características do motor; plano ordenado, revisão do risco destrutivo, backup e confirmação. Não usar CASCADE indiscriminado nem reconstrução implícita como atalho.
- [ ] **Plano estrutural completo:** comparar e selecionar todos os deltas de esquema pretendidos, fechar dependências e executar um plano explícito por unidade transacional ou estratégia de recuperação comprovada. Uma comparação parcial não certifica igualdade global; uma classe ainda desconhecida deve surgir como lacuna e ter implementação planeada.

**Critério de saída F2:** as linhas F2 deixam de depender apenas de inventário ou exportações parciais. Cada família tem comparação canónica, plano tipado e operações revistas com fecho de dependências, contexto correto, prevenção de colisões e stale plans, testes de transformação e re-comparação. Nas operações que o motor não permite reverter transacionalmente, provar o fluxo de recuperação e aprovação específico antes de disponibilizar aplicação. A impossibilidade de aplicar um caso sem prova é uma proteção, não um motivo para retirar essa família do objetivo: desenhar/testar uma solução de prova e plano ou manter a lacuna explícita até nova decisão de âmbito.

### F3. Cobertura completa de dados (DML)

- [ ] **Comparação/alinhamento:** completar seleção por chave estável simples/composta/manual e comparação sem chave válida (p. ex., multiset e estratégia explícita de identificação antes de escrever), esquemas incompatíveis mediante mapeamento revisto e estruturas especiais. Não inventar correspondência de linhas.
- [ ] **Tipos e valores:** ampliar comparação e sincronização de JSON nativo, tipos custom, arrays/domains, spatial e representações dependentes de collation, além de valores masked/encrypted/hidden quando legitimamente acessíveis. Não expor, decifrar ou inferir conteúdo fora da autorização.
- [ ] **Inserção/alteração/remoção completas:** preservar identity/serial com estratégia de contador; alterações de chave/identity por migração coordenada; generated através de definição e recomputação do motor. Manter seleção de linha/célula, validação de valores e confirmação destrutiva.
- [ ] **Relações complexas:** suportar operações com cascatas, triggers, RLS e dependências conhecidas, demonstrando efeitos e visibilidade legítima, sem desativar restrições. A prova incompleta continua a impedir escrita, mas a família permanece no roadmap.
- [ ] **Planos de várias tabelas:** seleção de diferenças por conjunto, ordem por dependências, atomicidade/recuperação e conflitos revistos. Permitir sincronizar todas as tabelas num plano explícito aprovado e resolver conflitos em massa por estratégia visível, não copiar a base cegamente nem funcionar como replicação automática.
- [ ] **Exportação e revisão:** completar scripts/JSON verificáveis, paginação/seleção e estados de execução/transação; complementar as classes já elegíveis com os restantes recortes.

**Critério de saída F3:** todas as linhas F3 aplicáveis têm caminho funcional comprovado. Alinhamento inequívoco, SQL e parâmetros exatos, identificação/efeitos de dependências e direitos demonstrados, seleção e aprovação explícitas, oráculos de dados independentes em casos positivos e negativos. Origem e diferenças não selecionadas intactas. Violação, concorrência ou alteração tardia reverte o conjunto autorizado, ou segue estratégia de recuperação provada quando a operação do motor não é reversível; COMMIT desconhecido nunca provoca retry cego. Comparação sem chave pode representar diferenças sem autorização de atualização até uma identidade inequívoca ser definida.

### F4. Compatibilidade, escala, segurança e utilização

- [ ] **Versões/autenticação:** retestar SQL Server 2025 (catálogo reconhecido, ainda sem prova real nesta evolução), outras versões SQL Server/PostgreSQL e métodos de ligação previstos, incluindo Microsoft Entra/Azure quando aplicável. Não declarar suporte de uma versão por compatibilidade teórica; validar catálogo e operações por motor/versão.
- [ ] **Desempenho:** medir cargas sintéticas representativas de maior volume, tempo, memória, spool/disco, paginação e limites de célula/linha. Demonstrar comportamento seguro no limite, sem promessa de escala arbitrária ou SLA de produção.
- [ ] **UI e segurança transversal:** completar e testar duas vistas, filtros, seleção/preview, riscos/bloqueios, aprovação, limites de sessão, cancelamento, histórico, guardas de identidade, autenticação, TLS de ligação e operação transacional. Manter o modelo de sessão única efémera e a escolha explícita do operador.
- [ ] **Instalação e documentação:** testar instalação a partir do código (Docker/Linux), CLI, exemplos e instruções; preparar e testar packaging/instalador Windows/macOS como funcionalidade futura aplicável. Release, publicação de imagens/binários e distribuição exigem autorização e verificação de termos/licenças separadas.
- [ ] **Aceitação transversal:** ensaios de utilização representativos do fluxo real, regressão dos dois motores, segurança, compatibilidade por versão e documentação correspondente à implementação completa. Corrigir lacunas observadas e repetir até todos os itens em âmbito da matriz terem entrega funcional.

**Critério de saída F4:** matriz de compatibilidade comprovada por versão/motor, relatórios de desempenho reproduzíveis, testes de regressão browser/API/CLI, instalação e packaging testados nas plataformas previstas e documentação operacional atual. A aceitação não implica publicar binários/imagens ou instalar em produção; essas ações são decisões separadas.

## Gates de aceitação por operação e recorte

Antes de uma funcionalidade ser assinalada como disponível na matriz, a revisão deve cumprir o gate adequado ao seu âmbito; concluir a classe significa entregar todos os recortes esperados aplicáveis, não apenas um exemplo feliz:

1. **Âmbito e prova:** catálogo/metadata, identidade física, definição e dependências provados; distinguir incompatibilidade, indeterminação e diferença. Se o caso não é comprovado, manter bloqueio e trabalhar na prova/plano.
2. **Seleção e revisão:** diferenças selecionáveis, SQL e parâmetros exatos pré-visualizados, riscos/efeitos/ordem visíveis, aprovação explícita, revisão não obsoleta e destino verificado. Exportação manual não significa aplicação automática ou classe concluída.
3. **Escrita controlada:** writer separado e legitimamente autorizado, sem ampliar privilégios; locks e transação/revalidação adequados, backup e janela de manutenção confirmados pelo operador, prevenção de alteração concorrente e de efeitos indiretos não selecionados. Pós-condições do catálogo e dos dados verificadas; rollback ou recuperação demonstrada, COMMIT desconhecido tratado sem retry cego.
4. **Ensaios:** testes unitários e integração em fixtures sintéticas, isoladas e descartáveis; casos positivos, negativos, stale plans, duplicados/órfãos ou falhas tardias relevantes, concorrência/locks e oráculos independentes. Regressão nos dois motores, sessão/guardas de segurança e UI quando aplicável. Os gates reais locais complementam o CI, que executa build e testes unitários.
5. **Integração e documentação:** PR no repositório público Community, checks obrigatórios aprovados antes de merge normal, confirmar CI pós-merge. Atualizar a [matriz rápida](CAPABILITY-MATRIX.md), o [detalhe](CAPABILITY-DETAILS.md), a [cobertura técnica](DOCKER-CATALOG-SUPPORT.md) e a [documentação dos testes](TESTING.md) conforme a mudança. Assinalar o recorte efetivamente comprovado, não a família inteira se o restante ainda estiver em aberto.

## Manutenção do roadmap

Este plano é vivo. Cada PR que altere uma capacidade deve atualizar **no próprio changeset** a matriz rápida, o detalhe técnico relevante e a checklist deste roadmap, com estado, fase-alvo e evidência (link da PR, recorte exato, gate/testes e resultado observado). Confirmar os checks obrigatórios, merge e CI pós-merge antes de considerar a funcionalidade disponível; se houver regressão, corrigir estado e prova.

- `[ ]` — por fazer, em avaliação ou em validação; indicar a lacuna e o próximo recorte.
- `[x]` — apenas entrega comprovada e integrada. Se a classe é parcial, adicionar linha concluída para o recorte entregue e manter a linha pendente mais abrangente. Não fechar uma fase por uma das suas linhas ter sido concluída.
- Registar `PR #N · recorte e teste real · CI`, sem inferir percentagens, datas ou resultados que ainda não existem. Contagens dos gates são evidência de teste, não medida de cobertura funcional.
- Toda a operação da matriz com `Alvo F1–F4` é esperada no resultado final. Quando a prova revelar uma nova variante ou lacuna, acrescentá-la à fase e continuar; não apagar linhas para chamar o projeto completo. Uma eventual alteração do âmbito exige decisão explícita.

## Decisões de âmbito e requisitos de segurança

- O alvo é genérico e cobre SQL Server → SQL Server ou PostgreSQL → PostgreSQL; sem migração entre motores por agora. Não depende do esquema de um cliente concreto.
- Operador único confiável, sessões efémeras e ligações fornecidas na sessão. Multiutilizador, contas persistentes e exposição a utilizadores Internet não confiáveis ficam fora do âmbito atual; não são atalhos para a cobertura funcional.
- Desenvolvimento e ensaios em bases sintéticas/descartáveis: não utilizar dados, credenciais ou serviços de produção. Nenhuma operação real sem decisão/autorização separada do operador.
- Sem DacFx, execução de SQL arbitrário ou bypass de segurança. Criar/alterar/remover estruturas e sincronizar múltiplas tabelas requer desenho, SQL tipado, autorização e prova; não se considera “fora de âmbito” por ser tecnicamente difícil. Um caso sem prova ou sem direitos legítimos permanece bloqueado, não se contorna a guarda.
- Packaging e validação por plataforma pertencem a F4. Releases, publicação de binários/imagens e distribuição/deploy são decisões separadas sujeitas a termos/licenças e autorização; o repositório atual é source-only.

**Documentos próximos:** [matriz de capacidades](CAPABILITY-MATRIX.md) · [detalhe de capacidades](CAPABILITY-DETAILS.md) · [cobertura DDL](DOCKER-CATALOG-SUPPORT.md) · [testes](TESTING.md) · [segurança](SECURITY.md) · [guia ilustrado](USAGE.md) · [distribuição](DISTRIBUTION.md).
