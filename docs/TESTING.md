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
