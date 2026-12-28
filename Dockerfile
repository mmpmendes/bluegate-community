# syntax=docker/dockerfile:1
FROM --platform=linux/amd64 mcr.microsoft.com/dotnet/sdk:10.0@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
WORKDIR /src
ARG BLUEGATE_SOURCE_REVISION=""
COPY global.json Directory.Build.props ./
COPY src/ src/
RUN dotnet restore src/DbCompare.Web/DbCompare.Web.csproj --locked-mode \
    && dotnet publish src/DbCompare.Web/DbCompare.Web.csproj -c Release -r linux-x64 --self-contained false --no-restore -p:UseAppHost=false -p:SourceRevisionId="$BLUEGATE_SOURCE_REVISION" -o /publish

FROM --platform=linux/amd64 mcr.microsoft.com/dotnet/aspnet:10.0@sha256:482bca7e7729e4a3231f67968b91a9ae167943e8d9f1c9b3e8f4ec0216c3afeb AS runtime
WORKDIR /app
COPY --from=build /publish/ ./
# Text-only notices derived from the actual Linux-x64 published dependency set.
COPY distribution/docker-notices/ /app/THIRD-PARTY/
COPY LICENSE /app/LICENSE
COPY DISTRIBUTION_PROFILE.json /app/THIRD-PARTY/PROFILE.json
ENV DBCOMPARE_WEB_CONTAINER=1 \
    DBCOMPARE_WEB_WORK=/work \
    DBCOMPARE_WEB_PORT=5097 \
    DBCOMPARE_IDLE_SECONDS=1800 \
    DBCOMPARE_WEB_LOCAL_LAB=0 \
    DOTNET_EnableDiagnostics=0 \
    HOME=/tmp
USER 1654:1654
EXPOSE 5097
ENTRYPOINT ["dotnet","DbCompare.Web.dll"]
