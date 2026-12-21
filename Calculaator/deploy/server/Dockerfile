# Calculaator ühine server NAS-ile (ühised tööd, pakkumised, kasutajad, ühised seaded).
# Mitmeastmeline ehitus: kontekst on repo juur (compose.yaml: context ../..), seega NAS-i pole .NET SDK-d vaja.
# Ehitab x86_64 (Synology DS920+, QNAP, TrueNAS, Unraid) ja arm64 NAS-idele sama failiga.
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
# Ainult serveri ehitamiseks vajalikud projektid (vt ka repo juure .dockerignore).
COPY src/DrawingPrep.Core/ src/DrawingPrep.Core/
COPY src/Calculaator.Core/ src/Calculaator.Core/
COPY src/Calculaator.Infrastructure/ src/Calculaator.Infrastructure/
COPY src/Calculaator.App/Services/NestingDxfExportService.cs src/Calculaator.App/Services/
COPY engines/packingsolver/ engines/packingsolver/
COPY src/Calculaator.Server/ src/Calculaator.Server/
RUN dotnet restore src/Calculaator.Server/Calculaator.Server.csproj \
 && dotnet publish src/Calculaator.Server/Calculaator.Server.csproj -c Release --no-restore -o /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0
# curl ainult tervisekontrolliks (konteineri sees http://127.0.0.1:5091/health).
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
# /data = privaatne serveri kaust (SQLite, sertifikaat); /projects = jagatud .fsp-failide kaust.
# XDG_DATA_HOME hoiab seadme-ID püsivana /data all; HOME=/tmp, sest juurfailisüsteem on kirjutuskaitstud.
ENV FS_SERVER_DATA=/data \
    FS_PROJECTS_DIR=/projects \
    XDG_DATA_HOME=/data/xdg \
    HOME=/tmp \
    FS_TIMEZONE=Europe/Tallinn \
    ASPNETCORE_URLS="https://+:5090;http://127.0.0.1:5091" \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
EXPOSE 5090
VOLUME ["/data", "/projects"]
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --retries=3 \
  CMD curl -fsS http://127.0.0.1:5091/health || curl -fsS http://127.0.0.1:5090/health || exit 1
ENTRYPOINT ["dotnet", "Calculaator.Server.dll"]
