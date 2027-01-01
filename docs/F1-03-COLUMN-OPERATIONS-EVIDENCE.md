# F1-03 — Provas de operações sobre colunas

Candidatos em desenvolvimento, não uma release publicada. A qualificação real dos recortes abaixo não implica suporte universal de todos os tipos, combinações, dependências ou concorrência. A matriz só muda quando existe percurso normal de aplicação e provas; as condições gerais de revisão, permissões, backup e manutenção permanecem. A regressão integral e o CI do lote final são passos distintos.

## ADD nullable com ordem exata — recorte Web qualificado

O plano compara a tabela e o prefixo de colunas existentes; seleciona um prefixo contíguo do sufixo em falta, pela ordem ordinal da origem mesmo quando os IDs chegam em ordem inversa. O SQL exato fica vinculado ao plano; as novas colunas ficam NULL nas linhas históricas e nas omissões futuras. Não se copia nenhuma linha da origem. Uma posição intermédia, saltar uma coluna em falta ou um contador ordinal físico com lacunas de colunas removidas não pode ser disfarçado como equivalente; o Apply rejeita e a reconstrução ordinal é operação distinta F1-06.

- SQL Server 2022: recorte ordinário independente `dbo`/`PRIMARY`, compatibilidade 160, tipos inteiros, bit, GUID, texto/binário finito, decimal/numeric, date/time/datetime2/datetimeoffset nativos no âmbito validado; até ao limite estrutural de 1024 colunas, testemunho integral até 10 000 linhas e 8 MiB. Componentes anteriores independentes e equivalentes (IDENTITY/PK/UNIQUE/índices/constraints admitidos), direitos legítimos previamente concedidos, nenhuma concessão automática. A prova real é representativa; não implica todas as combinações/limites ou dependências. Adições simples anteriores mantêm o percurso legado se respeitarem a ordem ordinal.
- PostgreSQL 17: recorte qualificado de prefixo ordinário de 1–32 colunas inteiras, acrescentar 1–8 colunas nativas int2/int4/int8 pela ordem exata, verificações de identidade/atributos/dependências e valores completos, proprietário legítimo e leitor separado; o mesmo writer fornece sessão de observação só de leitura, sem nova credencial. A extensão a famílias texto/binários/numéricos/temporais/boolean/UUID, incluindo TOAST, tem qualificação adicional no recorte descrito abaixo. Os limites do recorte inteiro são condições da prova atual, não requisitos nativos universais.

### Evidência

| Ensaio | Resultado | Recibo SHA-256 |
|---|---:|---|
| SQL Server referência independente de ADD, incluindo ordinal impossível | 56/56 | `19ed9a205cec0a041639f9f91931ba9af09da0a25bdaa2d24b7c1bbddf4564d5` |
| PostgreSQL referência independente de ADD | 35/35 | `768a112f1d0d50eaaccc70d11ad061027383da4e5ef9a7735ee8caf74dbd588e` |
| SQL Server executor tipado fechado | 79/79 | `11ba7e1bbf659ab07691294cf1d38e9bbb335fa0b49e2bf3eaf3dd0a01b69286` |
| PostgreSQL executor tipado fechado | 25/25 | `a619e0d1b27b1ac255819baf83c1a6490376bc34156f7f5d4886ce0f7fec7359` |
| SQL Server aplicação Web normal | **161/161** | `18d2d1b816ba9b1f1b5af3df75efce8158e19a9a7aadb532f745267cb2541e3b` |
| PostgreSQL aplicação Web normal | **92/92** | `f71ee15144ff7cc52ce8dc7c718e914bc56ec4ff986ad96eaaf5a0303859a196` |

As duas últimas provas usaram a mesma árvore produto `2e178d73887fe6f2f2391bfdc953dbbd54135a9b`, SQL Server commit de candidato `83bce1bed4a41f71a24bd76bfdfe19aa45afaa3d`, PostgreSQL `848ed78b65e3961e4e2faf844a01c84e47fb6d22` (alteração apenas à fixture legacy para sintaxe nullable implícita, sem mudar código/build). 253 verificações Web: commits e recomparação exata, alterações múltiplas e caso simples anterior, revisão/consentimento, writer insuficiente, ordinal impossível e colisão tardia rejeitados, reutilização de revisão bloqueada, origem/restore/objetos não selecionados, dados/IDENTITY/ACL e inventário Docker preservados. Os resultados da referência e do executor fechado não são contados como a mesma regressão Web.

## Widening — referências nativas, não ainda prova de Apply

SQL Server: dez variantes representativas (VARCHAR, NVARCHAR, VARBINARY, inteiros, decimal/numeric, time/datetime2/datetimeoffset). As primeiras três passaram na execução inicial; a quarta identificou `error 229` quando o perfil sem UPDATE tentou ampliar `smallint` → `int`. A rejeição é preservada, e só as sete variantes restantes foram ensaiadas num laboratório novo com UPDATE legitimamente atribuído na criação (85/85). Não houve alteração de permissões de utilizadores existentes. Recibos `335d7d5beabf5056ef494b41848854aa0920c7055e443c861051d4574a7a0995` (parcial, inclui rejeição) e `6897f1e50919e214e43cf8d232281d183f9274eb3ec15e17f6bbf82918dcbcb7` (sete restantes). Identidade da tabela e partição/hobt preservadas nos cenários; não certifica ausência de reescrita física.

PostgreSQL: nove variantes nativas, **100/100 verificações**. Inteiros e as três ampliações NUMERIC ensaiadas mudaram o relfilenode; VARCHAR e a precisão de TIME/TIMESTAMP/TIMESTAMPTZ ensaiadas mantiveram-no. Identidades lógicas, valores, NULL, duplicados, rollback, ACL e origem/restore/objetos não selecionados preservados. Recibo `400e6ddc19a05e85468072fe9ba664e663a5157d3a2e39b72876e05ce0976672`. São referências de motor; os executores tipados e a aplicação Web serão qualificados separadamente antes de mudar a matriz.

### Executores tipados fechados (SQL Server e PostgreSQL)

| Candidato congelado | Ensaio | Resultado | Recibo SHA-256 |
|---|---|---:|---|
| `67045d252e8b3130ab9b0ce71aaaffccf7547f3e` | SQL Server finite VARCHAR/NVARCHAR/VARBINARY e inteiros | 85/85 | `fe31ae9b33d28a015108e5740157befc9156b553c8761431b03ccc139e8e4373` |
| `bbec100154260a04f05f68a5a721b1c6160118ae` | SQL Server precisão numérica e temporal | 85/85 | `5be27ff0f3a217ebe691c058752733be6f7eadbfe8a63c44e2667b94eabf7dea` |
| `629a260bad626e5b91290f1d8aebc7c7a526a32f` | PostgreSQL VARCHAR(8)→VARCHAR(32), smallint→integer | 36/36 | `6b27d3566f7a088504b0f0138ddcbfc314c1d356e9fb13b321248f73e2393e5a` |
| `b80f756fc1ed8427d346f3a8a1f5a3c2f5b312b0` | PostgreSQL numeric incluindo escalas assinada e superior à precisão; time/timestamp/timestamptz 3→6 | 88/88 | `5422208cb5972c3a5e8562395c7cd2f2db9dad99da59aa4943753f19b510af95` |

Os executores específicos validaram rollback e commit independentes, recomparação e preservação do conjunto integral de dados no recorte, identidades, ACL e objetos não selecionados; inventário Docker, origem, cópia restaurada e build permaneceram intactos. SQL Server preservou as identidades físicas observadas, o que não comprova ausência de reescrita. PostgreSQL observou mudança efetiva do relfilenode no alargamento de inteiro, mediante confirmação explícita, e manutenção do ficheiro no VARCHAR. A execução normal Web dos novos recortes ainda não está qualificada; o percurso anterior não é alterado por esta evidência.

Total dos executores fechados: 294/294 (SQL Server 170, PostgreSQL 124). No ensaio PostgreSQL alargado, as três variantes numéricas reescreveram o ficheiro da tabela com confirmação prévia; as três temporais preservaram-no. Todos os valores e identidades do catálogo foram reavaliados. A ligação Web está preparada mas as novas admissões continuam fechadas até à prova normal.

## ADD nullable PostgreSQL de famílias nativas adicionais — executor fechado

- Candidato `9887a1c9fbaf1ac2401f8884165617ef6580bc1a`, árvore `56e0c5966d3aa0ea7295f0515dad448cad1885f4`: **28/28** (9 verificações do driver e 19 do laboratório, incluindo limpeza). Recibo SHA-256 `67659fc1559764217359391fa67512282c37e15499a78550a49bd7203595b33f`. Dez colunas novas por ordem ordinal exata, todos os dados históricos novos NULL, valores anteriores e identidade da heap/tipo de linha intactos, nova estrutura TOAST com índice e dependência internos comprovados, extremo de valores e rollback. Referência independente origem/restauro e ACL inalteradas. O primeiro ensaio parou no teste, antes do driver, devido a OIDs JSON representados como texto (recibo `3e646b6cb99321fe5caf6040d957c3a95f15b4d018b0c302a01defa4a0121d0a`); só a fixture foi corrigida. O candidato Web isolado `6b276f2f425f64ff67e26b45a291a405aaa342c9`, árvore `0c441fa2c215b205026683dd85b683d7c0d925a0`, passou **63/63 verificações Web reais** (recibo `42d49e5171fca617454bd71a5a274d4ffdc38e0d160247e02346d11eb3afd5bf`): dez colunas do sufixo, rejeição de salto, consentimento e leitor distinto, aplicação/recomparação, validação independente de valores e TOAST, e percurso simples anterior; dados e inventário preservados. A primeira tentativa Web parou antes de aplicar por erro exclusivo da fixture de registo de tabelas (`9ebe03f7a9e6d658ae0b3414f99a66c03e871e57bf2176a952ba16c7ec702220`); o código e build permaneceram iguais. A qualificação foi integrada no branch candidato, sujeita à regressão integral e CI do lote.

## DEFAULT inteiro assinado e zero — executores fechados

| Ensaio | Resultado | Recibo SHA-256 |
|---|---:|---|
| SQL Server `f33d7e7`: 12 cenários, limites, criação/substituição, histórico/futuro e negativos | 184/184 (66 driver + 118 laboratório) | `ada15b835d04f6f110ac9178cc240cb03acf392c6c15b4ddcd8d19a98194ae33` |
| PostgreSQL `4e1e28fcf047d52b8a748e33c9f119b472ccda36`, árvore `9f2431e63fb6a64776060927d3bcd4e8ba438612`: ADD obrigatório assinado/zero, lock, rollback e commit | 36/36 (11 driver + 24 laboratório + limpeza final) | `7c58a09d9c350346f3e164c52a407b24377d0508b56c54adbfe12ccf1a066527` |

O primeiro candidato PostgreSQL rejeitou antes de executar a alteração (`locked_preflight`, recibo `dca9a16bd1d177308503dac1c0db118357d95b75a9d090d49a178bc60ba3a5a5`). O ensaio corrigido reproduziu o timeout nativo de `pg_get_expr` com `ACCESS EXCLUSIVE` na relação e verificou o mesmo inventário de catálogo por jornal de consultas somente de leitura e observação nativa independente de identidade/ACL/dependências sob o lock; não retirou a verificação do escritor ou a observação normal antes/depois. Preservou o valor histórico anterior 8 e o DEFAULT futuro 9 e validou o novo sufixo. A contraparte Web está preparada mas não concluída até à prova real normal.

### Aplicação Web normal de alargamentos SQL Server

Candidato `f02e18f1f55d5afbd79c06afba253e4b2a1c25b7`, árvore `ba74d6876260b58286c46ab2ec9d25ab6637f9cb`: **319/319** verificações reais. Recibo SHA-256 `b0b0309728357dd595f0156707ca42ac8b48b05dfa464e7b7ae26ef060a44519`. Todos os dez recortes de largura/capacidade e precisão e um controlo legado fizeram commit e nova comparação igual, em uma comparação inicial com múltiplas diferenças. Rejeição de redução e de alteração concorrente de metadados; consentimento de reescrita, backup, leitor distinto, revisão usada uma vez, testemunhos completos e origem/restauro/unselected preservados. Os primeiros dois ensaios pregressos pararam antes de escrever (recibos `8c7f9ac1e3c5817ee0b55b38c14651b847f2d7224846b7bb45dbcf9a0006e479` e `9dd7d74d636609de4f35ed5989bf307465af4b579a6ff160f4f67fa36dcc80a0`): primeiro interpretação de EXEC legado na fixture; segundo verdadeiro limite de captura global de uma tabela, corrigido por mapa de observações independentes e revisão por seleção. Admissão integrada no branch candidato, sujeita à regressão integral e CI.

### Aplicação Web normal de alargamentos PostgreSQL — ensaio parcial

O mesmo candidato de widening `f02e18f1f55d5afbd79c06afba253e4b2a1c25b7`, árvore `ba74d6876260b58286c46ab2ec9d25ab6637f9cb`, executou commit e recomparação igual dos oito novos recortes (VARCHAR multi-coluna, smallint→integer, três NUMERIC incluindo escalas assinada e superior à precisão, TIME/TIMESTAMP/TIMESTAMPTZ). O output observado confirmou as pós-condições de cada caso até à verificação 229, incluindo valores completos, identidades, origem, restauro e não selecionados. A pré-visualização do controlo VARCHAR legado falhou depois, sem executar esse controlo. O laboratório terminou com 233 verificações aprovadas, inventário e build intactos, mas o ensaio geral falhou (recibo `fec4af9b7667a8aa1d4947bea57a8b8ae35ee935b4e02f57d41c7a03e5dd4b17`; a fixture não reteve os resultados parciais no recibo). Os oito commits observados não são apresentados como aprovação integral do lote; falta isolar o percurso legado e revisão obsoleta. A admissão PostgreSQL nova mantém-se fechada no branch integrado até resolver essa compatibilidade e documentar as provas finais.

### Aplicação Web normal de DEFAULT obrigatório PostgreSQL

Candidato `abec0c984c4b86aa09f2d707af6d9ef5aaf04ab2`, árvore `f29e6388f489ca54f0f577ec60f235fef3f05739`: **49/49 verificações reais**, recibo `4a7854979a2f6be07377757dddde60f6f09948289548447625dfb1c57b87362d`. Commit do sufixo ordenado de três colunas obrigatórias int4 (0, -7, -2147483648) com consentimento histórico explícito, recomparação, rejeição de leitor e reutilização, ausência de exposição de credenciais/jornal no percurso Web, identidade, histórico antigo 8 e DEFAULT futuro 9 e restantes dados preservados. A leitura agrupada experimental do laboratório confirmou equivalência byte a byte e do oráculo (3 provas, 4 replays frescos, nenhuma divergência), 91→46 chamadas administrativas; não reduziu a cobertura. Admissão integrada no branch candidato, sujeita à regressão integral e CI.
