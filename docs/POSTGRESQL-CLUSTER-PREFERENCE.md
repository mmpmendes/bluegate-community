# PostgreSQL 17 — preferência CLUSTER e reorganização pontual

O PostgreSQL não implementa uma chave clustered com a organização física continuamente mantida pelo motor do SQL Server. As operações nativas são distintas:

- [`ALTER TABLE … CLUSTER ON …`](https://www.postgresql.org/docs/17/sql-altertable.html): guarda preferência de índice; não reorganiza fisicamente os dados.
- [`CLUSTER … USING …`](https://www.postgresql.org/docs/17/sql-cluster.html): reorganiza heap e índice uma vez; posteriores escritas não mantêm a ordem. Exige janela de manutenção, espaço temporário, privilégio legítimo e bloqueio. Pode alterar CTIDs; não implica ordenação de resultados SQL sem ORDER BY.

O âmbito nativo aprovado não altera a semântica de PRIMARY KEY ou UNIQUE. A criação lógica da chave ausente é uma operação distinta, seguida de nova comparação. Não se recorre a CLUSTER periódico, triggers nem alterações de permissões para simular equivalência física mantida.

## Revisão nativa limitada e aplicação confirmada

A API autenticada `GET /api/ddl/postgresql-cluster/capability` apresenta disponibilidade. `POST /api/ddl/postgresql-cluster/preview` recebe apenas o identificador da restrição no relatório normal de comparação e uma ação explícita: `MarkPreference` ou `RewriteHeapOnce`. `GET` para o mesmo caminho devolve a revisão efémera, com validade limitada; inclui a operação tipada e comando, hash, contagens e avisos, sem valores de linhas ou credenciais. O pedido não aceita nomes arbitrários, SQL, índice autónomo nem operações em conjunto. A revisão não está ligada a exportação ou aplicação genéricas e é invalidada ao alterar seleção, comparar, desligar ou iniciar nova operação.

Recorte inicial: PostgreSQL 17, heap ordinária de uma coluna `int4 NOT NULL` sem default e com restrição PRIMARY KEY ou UNIQUE independente, válida e imediata, índice btree de uma coluna associado exclusivamente à restrição, nome simples, proprietário legítimo, sem outras dependências, triggers/eventos, publicações, políticas, TOAST ou índices associados. A origem tem preferência marcada. A marcação não é sugerida se o destino já tem preferência; a reescrita continua uma opção explícita mesmo num destino marcado. A leitura independente exige `REPEATABLE READ READ ONLY`, contexto de catálogo, visibilidade e identidade nativas, sem mudança de privilégios; observa no máximo 4096 valores de cada lado, sem os copiar ou divulgar. Não se assume equivalência de dados entre bases. O resultado liga a seleção ao catálogo normal, identidade física em cada endpoint e hash dos dois conjuntos de valores separados.

O writer tipado exige proprietário autenticado distinto dos leitores, revisão efémera de uso único, backup restaurado independente, manutenção e `ACCESS EXCLUSIVE` verificado sobre a heap exata. Revalida identidade, catálogo, linhas e contexto de replicação antes e depois do SQL; exige readback independente após commit ou rollback. Reescrita tem confirmações adicionais de espaço e efeito físico. Uma confirmação incerta permanece desconhecida, não é convertida em sucesso nem repetida automaticamente.

## Evidência de desenvolvimento e critérios de aceitação

Base pública PR #51 (`e181fa85`). Provas distintas, todas em PostgreSQL 17.12 sintético e com inventário Docker preservado:

| Prova | Resultado |
|---|---:|
| Comportamento nativo das chaves em falta, marcação e reorganização | 67/67 |
| Leitura normal de chaves existentes / ausentes | 34/34 + 24/24 Web; 6 + 6 C# |
| Escritor tipado físico: PK/UNIQUE, marcação e reescrita com/sem preferência | 66/66 |
| Escritor tipado lógico: rollback inicial e commit/rollback | 34/34 + 40/40 |
| Aplicação Web normal, chaves existentes | 106/106 |
| Aplicação Web normal, chaves ausentes (três operações distintas) | 140/140 |
| Interface Chromium com respostas sintéticas, sem base de dados | 111/111 |

Na [regressão final](TESTING.md#validação-final-f1-clustering-nativo-postgresql), os 79 cenários ordinários (2.245 verificações) e as 246 verificações Web específicas passaram na mesma árvore congelada. As provas Web confirmaram revisão exata, recusa de confirmação incompleta e writer não elegível, rejeição de alteração de dados após revisão, consumo de revisão, commit, inspeção nativa de catálogo/ACL/linhas/identidade, recomparação, backup intacto e posterior inserção não fisicamente ordenada. O rollback real foi comprovado nos ensaios tipados, não confundido com recusa Web antes do envio. As verificações offline auxiliares UNIQUE não substituem a prova real do percurso partilhado. Não certifica DDL concorrente arbitrário nem perda física de ligação durante commit, outros tipos ou grafos.

[Ficheiros e seletores dos ensaios Web](F1-PG-CLUSTER-NORMAL-WEB-FIXTURE.md). As gates dedicadas são independentes da aplicação genérica; as históricas `ClusterPreferenceNativeGatePassed`, `ClusterPreferenceWriterNativeGatePassed` e `ClusterMissingKeyWriterNativeGatePassed` continuam fechadas e não são utilizadas para habilitar o percurso novo.

### Revisão lógica de chave ausente

O endpoint separado `POST /api/ddl/postgresql-cluster/preview-key` recebe apenas o ID da restrição de origem ausente no destino. O resultado efémero é devolvido no mesmo GET de revisão com a ação `CreateLogicalKey`: cria somente a restrição e o índice associado, sem marcar nem reorganizar a heap. O novo contrato de leitura exige uma heap alvo independente sem índices ou constraints, mesma coluna `int4 NOT NULL`, proprietário e catálogos, valores alvo únicos e identidade física observada. Após aplicação da criação lógica, é obrigatório voltar a comparar para revisão independente de marcação ou reescrita. Depois de qualificada a revisão nativa de chave ausente, 6/6 verificações C# e 24/24 do harness passaram no Web normal para ambos os tipos de chave, incluindo isolamento da revisão, ausência de SQL físico, ausência de Apply genérico, invalidação e preservação exata da origem, destino e inventário Docker. A qualificação `ClusterLogicalKeyReaderQualified` é apenas de leitura.

### Contrato de aprovação física

O endpoint separado `review-execution` requer ligação de leitura de backup restaurado independente e a ação física escolhida. A revisão opaca real fica temporariamente no servidor; a resposta apresenta revisão e hash exatos, ID de uso único, confirmação textual e requisitos de manutenção/backup/espaço/reescrita. O `apply` específico consulta a revisão efémera, exige a credencial de escrita distinta e consome a revisão antes de despacho. A admissão `ClusterNativeProductWriterQualified` permanece separada da revisão de leitura e não pode depender de preferências de cliente; é alterada apenas após qualificação real do writer. Não há exportação executável por esta interface.

### Contrato de aprovação lógica

`review-key-execution` requer o ID exato da chave ausente, o relatório e uma conexão independente de leitura do backup restaurado. A revisão opaca específica inclui hash, validade, confirmação textual e contagens; `apply-key` exige a aprovação e credencial legítima do writer distinto. Para PRIMARY KEY exige adicionalmente confirmação da identidade de replicação DEFAULT efetiva passar a referenciar a PK. UNIQUE não modifica essa identidade. A operação nunca marca ou reorganiza a heap: as ações físicas exigem comparação e revisão distintas. O gate `ClusterLogicalKeyNativeWriterQualified` permanece independente do writer físico e dos gates históricos; qualificado apenas no recorte comprovado.
