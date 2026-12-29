# Segurança e instalação local

O modelo de ameaça é um operador único e confiável, com máquina, navegador e administradores das BDs confiáveis. A aplicação não é um serviço multiutilizador público, não tem autenticação de contas nem gestão de utilizadores.

## Instalação e rede

Usar Docker Compose Linux amd64 e abrir o endereço exato `http://127.0.0.1:5097`. O contentor usa utilizador não-root, raiz read-only, tmpfs privado para os trabalhos, sem capabilities e sem novas elevações de privilégios. A porta é publicada apenas em loopback. Nunca publicar com `0.0.0.0` nem juntar redes de utilizadores não confiáveis.

Um operador remoto confiável pode optar por túnel SSH autenticado, por exemplo `ssh -N -L 5097:127.0.0.1:5097 operador@servidor-autorizado`, e abrir o mesmo URL local. O SSH é a fronteira de autenticação; não expor a aplicação por proxy público. Host, Origin, cookie HttpOnly/SameSite e token da sessão continuam validados. DNS/hostname não é uma fronteira completa de SSRF; limitar por firewall/ACL a saída às BDs autorizadas. Não permitir que terceiros não confiáveis escolham endpoints.

Fornecer as duas ligações de leitura em formato de connection string, nomes explícitos de utilizadores com permissões mínimas e bases explicitamente identificadas. Usar SQL Server com autenticação SQL nomeada no Docker, sem provider Microsoft Entra/Azure; usar TLS validado (SQL Server `Encrypt=True` com `TrustServerCertificate=False`, PostgreSQL `SSL Mode=VerifyFull`). Não desativar a validação para ligar a uma BD real. A exceção de laboratório loopback/dbcmp está desativada na configuração normal. Certificados, servidores, contas e ACLs são geridos pelo utilizador/DBA; não alterar exposição de BD sem autorização.

## Operação

- Só comparar bases fisicamente distintas do mesmo motor. A ligação de escrita tem de ser separada e identificar o destino confirmado (não a origem).
- Verificar backups consistentes e procedimento de restauro, permissões, janela de manutenção e SQL exato antes de confirmar; não confiar numa comparação como prova de igualdade global.
- DDL automática limitada às classes [comprovadas](DOCKER-CATALOG-SUPPORT.md). Se não for possível estabelecer visibilidade de metadata e ausência de triggers DDL/eventos nas observações da aplicação, fica bloqueada. Não conceder sysadmin/superuser para desbloquear. Obter autorização do DBA para metadata em caso de necessidade.
- A janela exclusiva de manutenção DDL é uma condição obrigatória, não um lock global imposto pelo Bluegate: o DBA deve impedir alterações concorrentes de catálogo, triggers e permissões durante toda a aplicação. A política revalida triggers imediatamente antes do SQL e antes do COMMIT. No PostgreSQL usa duas novas sessões de leitura independentes, autenticadas com o writer e vinculadas ao destino e aos utilizadores efetivos observados; no SQL Server revalida na própria transação. Não há elevação nem locks em catálogos de sistema. Se uma observação bloquear, falhar, expirar ou revelar triggers ativos, a aplicação recusa/solicita rollback; se o estado do commit/rollback for incerto, devolve resultado desconhecido e nunca repete automaticamente.
- As observações são instantâneas e reduzem, mas não eliminam, o intervalo de concorrência. Um administrador privilegiado pode alterar o estado entre observações; uma operação DDL pode chamar código de trigger com efeitos externos que um rollback não desfaz. Não afirmar uma garantia absoluta de ausência de efeitos. Sem confirmação verdadeira de exclusividade, usar apenas exportação para revisão manual e definir com o DBA um procedimento seguro.
- Efetuar revisão manual de dependências e operações potencialmente destrutivas ou export-only. Chaves estrangeiras com efeitos indiretos não comprovados ou tabelas RLS ocultando dependências bloqueiam aplicação automática. O bloqueio não pode ser contornado por uma confirmação.
- DEFAULT literal, CHECK confiável, PK/UNIQUE nonclustered e FK NO ACTION restritas podem ser aplicados apenas como adições independentes em SQL Server. O motor reconstrói os comandos a partir do catálogo tipado e dos metadados revistos (não executa SQL arbitrário), bloqueia tabelas, recusa triggers ativos/metadata insuficiente e exige pós-condições exatas dos objetos alterados e de todos os objetos de catálogo não selecionados. CHECK, keys e FK validam as linhas existentes, DEFAULT não as preenche. Key exige a pós-condição do índice de suporte e FK exige a key referenciada equivalente e bloqueio exclusivo das duas tabelas. Dados duplicados/órfãos causam rollback. Os restantes casos manuais não herdam elegibilidade desta política.
- Revalidação rejeita estado obsoleto; revisão é de uso único e expira até dez minutos (pode encurtar com `DBCOMPARE_REVIEW_SECONDS`, 1–600). Se COMMIT ficar desconhecido, inspecionar e recomparar o destino, nunca reenviar automaticamente.
- Sessão expira por inatividade (predefinição 30 min, `DBCOMPARE_IDLE_SECONDS` ajustável); polling de estado não prolonga sessão. Fechar explicitamente. Um trabalho ativo deve terminar/cancelar antes de fechar. Fechar aba isoladamente não garante encerramento imediato.

## Dados e limitações

Credenciais e dados estão em memória e ficheiros efémeros privados. Não há garantia de zeroização forense da RAM/swap/disco, pelo que o SO, navegador e armazenamento devem ser confiáveis e protegidos, incluindo cifragem quando apropriado. Um plano ou SQL deliberadamente exportado fica fora da sessão e pode incluir dados confidenciais; proteger esses ficheiros, não os publicar e eliminá-los conscientemente.

Os testes efetuados são sintéticos. Não há certificação de produção, rede externa, acesso simultâneo de pessoas não confiáveis, zeroização forense, ou de todas as classes de objetos. SQL Server 2022 e PostgreSQL 17 foram ensaiados neste âmbito; não extrapolar para outras versões sem provas.

Reportar vulnerabilidades por via privada. Não incluir dados reais, segredos ou ficheiros de comparação em issues públicas.
