# Identidade de tabela em planos DML: validação pendente

O manifesto inclui observações separadas de origem e destino; fazem parte do
seu hash e, consequentemente, do hash do plano. Não são comparadas entre
bases como definições lógicas. A pré-visualização e a execução recusam uma
observação ausente ou diferente. Após os locks, a execução consulta a própria
transação writer e também uma sessão nova para evitar depender apenas de um
snapshot PostgreSQL anterior à espera pelo lock. A origem é novamente
observada antes da mutação. Esta última leitura não protege a origem até ao
commit; continuam a existir snapshots independentes.

SQL Server usa object_id e create_date. PostgreSQL usa OID e a versão física
da tupla de pg_class (xmin e ctid), rejeitando xmin inválido ou frozen. Não
usa relfilenode: uma reescrita legítima de armazenamento não é por si só
prova de substituição. Alterações à tupla de catálogo, incluindo manutenção,
podem invalidar a revisão mesmo que a tabela lógica seja a mesma. Voltar a
comparar é necessário; xmin frozen ou metadata invisível impedem o plano.

Estas observações **não são identificadores globais nem prova absoluta de
continuidade**. SQL Server pode reutilizar object_id e create_date tem
resolução limitada; PostgreSQL pode reutilizar OID, XID e posição da tupla,
incluindo casos extremos ou recriação na mesma transação. Não há marcador
durável criado na base. Este controlo reduz o risco de substituição comum,
mas não certifica ausência de colisões. Para garantias mais fortes exige-se
coordenação operacional ou um mecanismo de identidade durável autorizado.
Ainda não se declara este recorte validado em motores reais.

## Plano de integração real — apenas em bancada descartável e isolada

Executar separadamente para SQL Server 2022 e PostgreSQL 17, com leitores e
writer distintos e as permissões normais. Não usar dados ou bases reais.

1. Criar tabelas compatíveis com PK e linhas diferentes; comparar, selecionar
   uma célula e aplicar. Confirmar só a célula escolhida e o commit.
2. Após comparação, mas antes da revisão, substituir a tabela de destino por
   uma com o mesmo nome, esquema e dados. Exigir rejeição antes de DML; repetir
   para a origem e com substituição após revisão. Confirmar que todas as
   restantes linhas e objetos permanecem inalterados.
3. Instrumentar o teste com barreiras: iniciar apply depois de estabelecido o
   snapshot da writer, bloquear a aquisição do lock, substituir a tabela na
   transação concorrente e só então deixar o writer prosseguir. Confirmar
   rejeição por identidade ou erro seguro do motor, sem mutação nem commit.
   Verificar especialmente a segunda observação PostgreSQL com snapshot novo.
4. Repetir com reescrita legítima e com alteração de metadados; documentar
   aceitação ou invalidação conservadora. Exercitar OID/object_id igual com
   evidência de encarnação diferente, xmin frozen e visibilidade insuficiente.
5. Testar timeout, cancelamento e falha da observação após lock: confirmar
   rollback, libertação dos locks e inexistência de efeitos parciais. Verificar
   também que o plano aprovado não pode ser reutilizado depois da falha.

Os testes unitários usam observações sintéticas e não demonstram semântica de
locks, snapshots, permissões nem garantias de unicidade dos motores.
