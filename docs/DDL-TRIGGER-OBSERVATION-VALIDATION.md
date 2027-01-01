# Validação proposta — observações atuais de triggers DDL

## Fixtures de regressão preparadas

Na bancada descartável, depois dos pré-requisitos e configuração em
[TESTING.md](TESTING.md), executar separadamente:

```sh
BLUEGATE_SCHEMA_AUTO_ONLY=1 python3 -u tests/security/run.py
BLUEGATE_PG_SCHEMA_AUTO_ONLY=1 python3 -u tests/security/run.py
BLUEGATE_INDEX_AUTO_ONLY=1 python3 -u tests/security/run.py
BLUEGATE_PG_INDEX_AUTO_ONLY=1 python3 -u tests/security/run.py
# Visibilidade de metadados SQL Server e trigger ativo na revisão:
python3 -u tests/security/run.py
```

Os schemas verificam explicitamente a lista vazia de tabelas bloqueadas,
commit, rejeição de trigger e rollback por permissão, com replay recusado
da mesma revisão consumida. Os índices exercitam o caminho com locks e
rollback real, incluindo replay recusado; o caso SQL de base cobre a falta de
visibilidade do writer. As fixtures inspecionam também a origem e objetos
não selecionados. Cada comando cria e destrói apenas recursos próprios do
laboratório; não o apontar a bases existentes.

**Limite de cobertura:** estes cenários não sincronizam a alteração de um
trigger ou perda de metadados especificamente nas novas observações
`ddl_trigger_pre` e `ddl_trigger_post`. Uma rejeição de trigger anterior
comprova a guarda observada, não qual das guardas o detetou. O rollback por
erro de DDL não prova rollback após a observação final. Também não se induz
perda de confirmação de rollback ou commit, pelo que a classificação
`unknown` e a rejeição de replay após esse resultado permanecem por validar
em bancada com falha de ligação controlada e barreiras externas observáveis.
Não tratar a ausência destes ensaios como sucesso, nem adicionar hooks ao
produto para os simular. Estas fixtures foram preparadas sem executar os
motores; os resultados devem ser registados após execução.

Estado: candidato de código e documentação; **ainda não executado contra os
motores nem validado de ponta a ponta**. Os ensaios devem usar exclusivamente
as instâncias descartáveis explícitas do laboratório e dados sintéticos.
Nunca executar estas verificações numa base partilhada ou de produção.
Não criar hooks de teste no produto, alterar o isolamento do writer, conceder
permissões adicionais para desbloquear a aplicação ou desativar triggers
existentes. Não alterar o contrato de confirmação/manutenção.

## Critérios

- As verificações anteriores à aquisição de locks e após a sua aquisição
  continuam obrigatórias onde já existiam. Todas as classes de DDL automática,
  incluindo DDL sem tabelas no conjunto de locks, passam por duas observações
  adicionais: após as revalidações dos catálogos, imediatamente antes do
  envio do SQL, e após todas as pós-condições, imediatamente antes do COMMIT.
- As duas observações PostgreSQL são obtidas em sessões novas independentes,
  de leitura apenas, usando a ligação writer, com o destino físico, o
  login e o utilizador efetivo verificados em cada uma. A segunda não reutiliza
  o snapshot de nenhuma sessão anterior. No SQL Server as duas verificações
  usam a sessão existente: não abrir um segundo leitor que possa esperar
  pelos locks do próprio writer. Não há locks de catálogo explícitos.
- Sem evidência atual, nenhum COMMIT pode ser iniciado. Cada observação tem
  um prazo de cancelamento de 10 segundos; erros de consulta, de ligação,
  alteração de identidade ou perda de visibilidade não são contados como
  ausência de triggers. O valor escalar do contador deve ser bigint não
  negativo; apenas zero é aceitável.
- Uma falha anterior ao envio do SQL deve devolver rejeição, sem alterações
  feitas pela aplicação. Uma falha posterior ao envio exige tentativa de
  rollback e só pode ser considerada revertida se este estiver confirmado.
  Se o rollback ou o COMMIT iniciado não puder ser confirmado, preservar
  resultado desconhecido e proibir reenvio automático. Não inferir que efeitos
  externos de um possível trigger foram revertidos.

## Plano de testes defensivos

Usar o harness real do projeto com a imagem/versão definitiva, uma revisão
explícita para uma adição DDL elegível e um writer distinto com privilégios
normais da política. Em cada caso comparar independentemente o catálogo,
dados sintéticos e tabela testemunha nos dois lados e confirmar que a revisão
consumida não é reutilizável. Não tratar uma barreira não observada, timeout
do ensaio ou falta de confirmação como reprodução demonstrada.

| Caso | Motor | Resultado exigido |
|---|---|---|
| Controlo positivo, sem triggers ativos | Ambos | Commit da diferença selecionada, origem e testemunha intactas; inclui uma classe sem locks de tabelas. |
| Trigger ativo já na revisão ou observado por uma guarda inicial | Ambos | Recusa sem DDL. As verificações antigas permanecem eficazes. |
| Estado do catálogo alterado legitimamente por outro administrador de laboratório e observado antes do SQL | Ambos | Recusa antes do DDL, sem alteração da aplicação. PostgreSQL deve usar evidência atual, não o snapshot antigo do writer. |
| Estado do catálogo alterado após a primeira observação e ainda ativo na segunda | Ambos | Nenhum COMMIT; rollback confirmado se disponível, ou resultado desconhecido. Os dados transacionais testemunha não persistem se o rollback for confirmado. |
| Identidade/login/utilizador efetivo da observação não coincide | Ambos | Falha fechada, nunca usar observações de outra BD ou conta. |
| Falta de acesso ao catálogo, ligação indisponível, cancelamento e espera pela observação | Ambos | Recusa ou rollback/unknown conforme fase; nenhuma continuação por timeout. |
| Janela de manutenção não confirmada | Ambos | Aplicação não autorizada pelo endpoint. |
| Perda de confirmação do rollback/commit | Ambos | Resultado desconhecido quando aplicável; revisão não reutilizável. |

Dar prioridade aos controlos positivos com permissões mínimas, em especial
no PostgreSQL: verificar em laboratório se as novas sessões de leitura
concluem enquanto o writer mantém locks e DDL não confirmado; se houver
contenção, o comportamento obrigatório continua a ser falha fechada.
Executar os testes de regressão DDL do harness nos dois motores e os fluxos
de UI para rejeição/rollback/unknown e manutenção. Guardar logs com os
estados/códigos e testemunhas, sem credenciais, e distinguir os resultados
desta validação de experiências isoladas do motor.

## Limites

As observações não constituem prova de exclusão de um administrador
privilegiado. Um estado temporário entre observações ou após a última
observação pode não ser detetado, e efeitos externos podem não ser
transacionais. A janela de manutenção exclusiva até ao termo da operação é
uma condição operacional obrigatória; o produto não deve afirmar uma
garantia absoluta, nem ampliar o âmbito de automatização por causa desta
mitigação.

## Reforço defensivo da execução e reconstrução PostgreSQL

O executor DDL comum exige sempre revisão, backup e confirmação da janela
exclusiva, além da validação na API. A reconstrução ordinal dedicada PostgreSQL
continua a exigir a confirmação específica. Em cada uma das suas três
observações de triggers (antes da preparação, antes da substituição e antes do
commit), a leitura independente usa uma ligação física nova, transação read-only
READ COMMITTED e prazo de observação de 10 segundos. A prova tem de corresponder
à base/cluster revistos e ao login e utilizador efetivo do leitor independente
qualificado; visibilidade do catálogo e uma contagem inteira de zero são
obrigatórias. Ausência de evidência, divergência ou falha bloqueia o progresso.
Não há leitura da tabela bloqueada nem concessão adicional de permissões nesta
observação. As observações não são locks de catálogo nem substituem manutenção
exclusiva real.

Qualificação offline: 29 verificações Core e 420 PostgreSQL passaram em testes
unitários, incluindo as oito combinações de consentimento e 16 verificações
tipadas do observador. Build Release Web/Core/PostgreSQL sem avisos ou erros.
Não foram ensaiados motores ou concorrência nesta alteração, nem interrompidas
ligações. A semântica do motor para as observações e a qualificação real integral
permanecem pendentes; não interpretar estes resultados como garantia de
exclusividade perante administradores concorrentes.
