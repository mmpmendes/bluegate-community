# Testes

As suites executáveis `DbCompare.Core.Tests`, `DbCompare.Data.Tests` e `DbCompare.SqlServer.Tests` usam dados sintéticos e não necessitam de BD. Ver os comandos de build/execução no README.

## Laboratório defensivo opcional (Linux x64)

O laboratório cria instâncias descartáveis e aleatórias de PostgreSQL 17 e SQL Server 2022 Developer, em redes próprias, sem publicar portas de BD. Usa relays locais, verifica os rótulos dos contentores e elimina somente os recursos próprios. Nunca ligar o harness a bases reais.

Requisitos: Docker local, Python 3.11+, SDK .NET 10, Node.js 18+, npm, socat e Chromium/Chrome para Playwright. O perfil de laboratório não corresponde à execução normal. O laboratório exige uma escolha explícita do próprio operador de executar estas imagens e respeitar respetivos termos, em particular a licença Microsoft SQL Server Developer **somente para desenvolvimento/teste não-produção**. Consulte [SQL Server Developer](https://www.microsoft.com/en-us/sql-server/sql-server-downloads) e [imagem PostgreSQL](https://hub.docker.com/_/postgres). O teste usa os digests indicados em `tests/security/run.py`, que devem estar disponíveis localmente; a pull das imagens é responsabilidade do operador após verificar os termos.

```sh
dotnet restore DbCompare.slnx --locked-mode
dotnet build DbCompare.slnx -c Release --no-restore
npm ci --prefix tests/browser-harness --ignore-scripts --no-audit --no-fund
# Instalar o Chromium do Playwright, ou configurar BLUEGATE_CHROME_EXECUTABLE
npm exec --prefix tests/browser-harness -- playwright install chromium
export BLUEGATE_LAB_TERMS_ACCEPTED=1
export DB_SECURITY_DOTNET="$(command -v dotnet)"
export NODE_PATH="$PWD/tests/browser-harness/node_modules"
python3 -u tests/security/run.py
```

O teste real valida identidade física, interfaces alternativas, visibilidade de clusters, dependências com cascata/RLS, triggers de DDL, prazo de revisão, planos não elegíveis e positivos, controlos Web e oráculos de dados sintéticos. Logs e evidências devem permanecer locais; não publicar segredos ou ligações reais. A integração contínua deste repositório executa apenas build e testes unitários em runner hospedado Linux, sem segredos, DBs, artefactos ou deployment.


### Catálogo SQL Server — schema/sequence e constraints manuais

O mesmo laboratório dispõe de um gate adicional, isolado, sem ligar a bases reais. Executa browser (seleção, dependência, SQL e download exatos, botão Aplicar indisponível e fim de sessão), API e fixtures SQL Server Developer para schemas dbo-owned, sequências independentes, DEFAULT literal, CHECK confiável (inclusive predicado de múltiplas colunas), PK/UNIQUE não clustered nomeado, FK NO ACTION, índice UNIQUE ordinário, widening finito, bloqueios dependentes e regressão de criação simples de heap. O teste executa o SQL descarregado manualmente apenas na sua BD destino descartável e etiquetada. Verifica igualdade da definição observada, fonte/linhas existentes e diferenças não escolhidas intactas, comportamento DEFAULT e rollback de dois comandos após CHECK inválido. Não habilita aplicação automática destas novas classes no produto; a criação de heap simples continua a usar a política automática existente, verificada no mesmo laboratório.

```sh
# Após preparação do laboratório e build Release conforme acima:
BLUEGATE_CATALOG_P1_ONLY=1 python3 -u tests/security/run.py
```

Sem a variável, a suite defensiva habitual dos dois motores mantém-se inalterada. O laboratório aceita opcionalmente DB_SECURITY_APP apontado para o DLL da publicação Docker Linux-x64 extraída localmente para testar os mesmos binários do contentor. Não publicar os binários, logs, credenciais ou cópias de imagens. O âmbito e os pré-requisitos de licença dos motores descartáveis acima mantêm-se.
