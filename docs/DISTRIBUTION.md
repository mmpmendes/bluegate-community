# Fonte aberta e fronteiras de distribuição

Esta é uma publicação exclusiva de código-fonte próprio sob [0BSD](../LICENSE), com referências de dependências e os respetivos avisos/metadata. Não é autorização para redistribuir imagens Docker, binários, runtime ou SDK, nem declaração de licença única destes componentes.

## Perfil de execução

- Docker Linux/amd64, app Web framework-dependent com RID `linux-x64` e SDK/runtime .NET 10 fixados por digest. A resolução normal do RID seleciona assets Linux e exclui DLLs nativas Windows SNI.
- O lock de restauro pode incluir `Microsoft.Data.SqlClient.SNI.runtime` como dependência de build/Windows. A licença desse pacote é condicional e distinta da licença 0BSD. O perfil Linux-x64 não distribui esses assets. Não existe release de pacote Windows/ZIP; não criar uma publicação genérica como se tivesse o mesmo inventário de licenças.
- SqlClient core e ScriptDom, sem DacFx, Microsoft.SqlServer.Types, NativeInterop, Broker/MSAL ou provider Entra/Azure. A matriz de [cobertura](DOCKER-CATALOG-SUPPORT.md) explicita o subconjunto DDL suportado.
- As licenças de terceiros permanecem aplicáveis. Ver inventário Linux-x64 de pacotes app e avisos em [distribution/docker-notices](../distribution/docker-notices/README.md). O Dockerfile integra essa pasta de texto na imagem construída localmente. Não são executáveis nem código binário de terceiros versionados.

O perfil `DISTRIBUTION_PROFILE.json` não autoriza distribuição de um artefacto binário. SDK/runtime, imagem ASP.NET base, Ubuntu e bibliotecas nativas têm termos, avisos e eventuais obrigações próprias. Uma eventual distribuição de imagem deve verificar todos os componentes, requisitos de atribuição e disponibilidade de código-fonte aplicáveis, marcas e termos do fornecedor, incluindo [projeto .NET Docker](https://github.com/dotnet/dotnet-docker), [licenciamento .NET](https://github.com/dotnet/core/blob/main/license-information.md) e [Ubuntu](https://ubuntu.com/legal/intellectual-property-policy). O utilizador deverá avaliar os termos antes de utilizar ou redistribuir componentes de terceiros.

## Verificação técnica local

Depois de construir o contentor localmente, identificar a imagem em `docker compose images` e executar, com Python 3.11+ e espaço temporário suficiente:

```sh
python3 packaging/docker_preflight.py --image IMAGEM_LOCAL --output /caminho/privado/novo/inventario
```

O script audita as camadas finais e os assets realmente incluídos, verifica RID, digest, hashes do inventário e nomes proibidos, regista inventários OS/runtime e avisos disponíveis na base. O arquivo temporário usado para inspeção é eliminado. PASS técnico **não** constitui autorização legal para transferir a imagem.

Em caso de alteração de dependências, regenerar os avisos de app a partir da publicação local genuína e respetivas licenças/proveniência. A coleção de textos inclui a referência das fontes; não substituir os avisos por texto inventado:

```sh
dotnet restore src/DbCompare.Web/DbCompare.Web.csproj --locked-mode
dotnet publish src/DbCompare.Web/DbCompare.Web.csproj -c Release -r linux-x64 --self-contained false --no-restore -p:UseAppHost=false -o /caminho/privado/publish
python3 packaging/docker_app_notices.py --publish /caminho/privado/publish --output /caminho/privado/novo/notices --dotnet dotnet
```

Não incluir ficheiros de publicação, resultados de preflight ou dados reais no controlo de versões. Não há artefactos de release publicados nesta edição.
