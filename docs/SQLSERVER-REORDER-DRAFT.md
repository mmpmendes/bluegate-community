# SQL Server 2022 — revisão interna de reconstrução

Pré-visualização não executável através da comparação Web. A troca explícita da ordem ordinal de duas colunas
int NOT NULL numa heap dbo não é expressável por ALTER COLUMN. Sem pedido específico
de reordenação, a diferença de ordem não justifica uma reconstrução. A recusa de outra
operação nunca seleciona este plano. Uma seleção explícita da tabela produz uma revisão de leitura com comentários apenas; não há exportação de comandos de reconstrução ou Apply.

O modelo exige dois catálogos, observações físicas distintas e até 10 000 pares completos
do destino. Só aceita a inversão exata por nome, sem conversão nem mudança de definição.
O inventário combina verificações de heap, dependências, contexto de índices, ACL e
propriedade herdada de dbo. A reserva observada é opcional. Os oito bytes por par
excluem cabeçalhos, páginas, espaço temporário e log. A confirmação modelada não
autoriza execução. O preview lê no máximo 10 001 pares (a linha excedente invalida a revisão) do destino, por nomes e na ordem original, na transação de leitura que observa os catálogos. O identificador do plano vincula as observações e o resumo dos valores, sem exportar valores individuais. Ainda exige validação nativa no percurso Web. A revisão não certifica autorização de escrita nem backup.

## Objetivos de qualificação futura em bases descartáveis

- Confirmar a origem intacta e a nova ordem no destino com os valores originais
  associados ao mesmo nome, incluindo duplicados, extremos e tabela vazia.
- Medir espaço e log, confirmar backup recuperável e manutenção exclusiva, rever
  consumidores externos posicionais e a mudança de object_id.
- Exigir preservação de owner, permissões, dependências, valores e objetos não
  selecionados, com revalidação independente e rollback integral na transação
  comum. Confirmar a nova identidade física e a recomparação após commit.
- Manter indisponível enquanto faltarem prova de visibilidade e autorizações reais
  do motor, aquisição íntegra das linhas e garantias transacionais.

## Porque permanece indisponível a aplicação

A revisão selecionada não é uma operação executável. O percurso comum de Apply
exige autorização independente do leitor, identidade do principal de escrita,
revalidação nativa da definição e identidade física, bloqueio exclusivo, e
pós-condições da seleção e do catálogo não selecionado. A reordenação substitui
a identidade física da tabela; não é equivalente às alterações de coluna que
a preservam. O recorte nativo demonstrado numa base descartável não qualifica
automaticamente o percurso comum.

Antes de admitir a operação será necessário comprovar no mesmo percurso de
escrita: a autoridade efetiva já existente para a tabela e a criação no schema,
a independência completa incluindo permissões e referências do objeto antigo,
a vinculação explícita à mudança de identidade, a existência de backup
recuperável, a observação integral das linhas de destino sob os bloqueios da
transação aprovada, o espaço e log necessário, a correspondência multiconjunto
de pares por nome após a alteração, a observação de que o objeto novo é o
esperado e o catálogo restante permanece intacto, e a confirmação de rollback
ou commit. A pré-visualização não fornece por si só nenhuma destas garantias de
escrita.

## Observação da cópia de recuperação

A seleção de uma reordenação simples permite indicar uma ligação de leitura para uma cópia
independente que o operador restaurou previamente. São usadas as regras normais de ligação
e a identidade física da base deve ser distinta da origem e do destino. O Bluegate compara
a definição da tabela original do destino, incluindo esquema, colunas e ordem, e o
multiconjunto completo observado por nome (até 10 000 pares) usando transações de leitura.
O resumo vincula a observação à revisão sem publicar ou guardar credenciais, endereço ou
valores individuais da cópia. Uma divergência bloqueia a observação; não é ignorada.
A correspondência da tabela não certifica a origem do backup, a recuperação integral da
base ou a cobertura absoluta de permissões. Não habilita Apply. O contrato esperado de
pós-condição também permanece vinculado à revisão apenas não executável.

## Preparação transacional com reversão obrigatória (candidato fechado)

O contrato separado de preparação exige a mesma revisão exata da recuperação,
consentimento específico `PREPARAR E REVERTER`, e um utilizador de escrita distinto
já autorizado. No percurso de execução, a preparação está limitada a uma tabela
auxiliar de nome reservado e comprovadamente ausente, com duas colunas `int NOT
NULL` na ordem revista e cópia por nome. O original não é renomeado, apagado ou
alterado. O multiconjunto e o catálogo observado são verificados antes da reversão.
A preparação nunca dispõe de um caminho para `COMMIT`: tanto no sucesso como na
falha, exige reversão confirmada e uma observação independente da ausência da
auxiliar, da definição, identidade e valores revistos do original e do catálogo.
Se a reversão ou confirmação independente falhar, o resultado fica indeterminado.

Ainda não existe admissão Web nem execução autorizada: a qualificação nativa e
integrada desta operação distinta, incluindo visibilidade, autoridade, espaço e
log, permanece por demonstrar. Não equivale à reconstrução ou garante preservação
integral de todas as permissões durante uma substituição de identidade.
