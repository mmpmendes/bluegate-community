# F1-03 — Provas de operações sobre colunas

Candidatos em desenvolvimento, não uma release publicada. A qualificação real dos recortes abaixo não implica suporte universal de todos os tipos, combinações, dependências ou concorrência. A matriz só muda quando existe percurso normal de aplicação e provas; as condições gerais de revisão, permissões, backup e manutenção permanecem. A regressão integral e o CI do lote final são passos distintos.

## ADD nullable com ordem exata — recorte Web qualificado

O plano compara a tabela e o prefixo de colunas existentes; seleciona um prefixo contíguo do sufixo em falta, pela ordem ordinal da origem mesmo quando os IDs chegam em ordem inversa. O SQL exato fica vinculado ao plano; as novas colunas ficam NULL nas linhas históricas e nas omissões futuras. Não se copia nenhuma linha da origem. Uma posição intermédia, saltar uma coluna em falta ou um contador ordinal físico com lacunas de colunas removidas não pode ser disfarçado como equivalente; o Apply rejeita e a reconstrução ordinal é operação distinta F1-06.

- SQL Server 2022: recorte ordinário independente `dbo`/`PRIMARY`, compatibilidade 160, tipos inteiros, bit, GUID, texto/binário finito, decimal/numeric, date/time/datetime2/datetimeoffset nativos no âmbito validado; até ao limite estrutural de 1024 colunas, testemunho integral até 10 000 linhas e 8 MiB. Componentes anteriores independentes e equivalentes (IDENTITY/PK/UNIQUE/índices/constraints admitidos), direitos legítimos previamente concedidos, nenhuma concessão automática. A prova real é representativa; não implica todas as combinações/limites ou dependências. Adições simples anteriores mantêm o percurso legado se respeitarem a ordem ordinal.
- PostgreSQL 17: recorte qualificado de prefixo ordinário de 1–32 colunas inteiras, acrescentar 1–8 colunas nativas int2/int4/int8 pela ordem exata, verificações de identidade/atributos/dependências e valores completos, proprietário legítimo e leitor separado; o mesmo writer fornece sessão de observação só de leitura, sem nova credencial. A extensão a famílias texto/binários/numéricos/temporais/boolean/UUID, incluindo TOAST, já tem candidato fechado próprio, ainda não qualificado pelo percurso normal. Os limites do recorte inteiro são condições da prova atual, não requisitos nativos universais.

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
