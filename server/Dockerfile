# The API. Build from server/: docker build server
FROM mcr.microsoft.com/dotnet/sdk:10.0.405-noble@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
WORKDIR /source
COPY global.json Directory.Build.props ./
COPY src/StorageManager.Api/StorageManager.Api.csproj src/StorageManager.Api/packages.lock.json src/StorageManager.Api/
RUN dotnet restore src/StorageManager.Api --locked-mode -r linux-x64
COPY src src
RUN dotnet publish src/StorageManager.Api --no-restore -c Release -r linux-x64 --no-self-contained -o /app

# Has no shell and no package manager
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-noble-chiseled@sha256:b0d2fb5222beaf8dd6501192a8cafbef42a04fcfcc72602ecd4c4e756aacc2fb
# Only nginx in the same pod talks to the API. With fewer memory pools, converting photos needs less memory.
ENV ASPNETCORE_HTTP_PORTS=5080 \
    DOTNET_EnableDiagnostics=0 \
    MALLOC_ARENA_MAX=2
WORKDIR /app
COPY --from=build /app .
USER 1654
EXPOSE 5080
ENTRYPOINT ["dotnet", "StorageManager.Api.dll"]
