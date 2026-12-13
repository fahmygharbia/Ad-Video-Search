# The API image. Two stages: the SDK builds and publishes, the runtime image carries the result and
# nothing else. The tests are not published into it, because an image is a deployment artefact.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# The build inputs that change least go first, so a source edit does not re-restore the world.
COPY global.json Directory.Build.props Directory.Packages.props AdSearch.slnx ./
COPY src/AdSearch.Domain/AdSearch.Domain.csproj src/AdSearch.Domain/
COPY src/AdSearch.Application/AdSearch.Application.csproj src/AdSearch.Application/
COPY src/AdSearch.Infrastructure/AdSearch.Infrastructure.csproj src/AdSearch.Infrastructure/
COPY src/AdSearch.Relay/AdSearch.Relay.csproj src/AdSearch.Relay/
COPY src/AdSearch.Browser/AdSearch.Browser.csproj src/AdSearch.Browser/
COPY src/AdSearch.Sources.Abstractions/AdSearch.Sources.Abstractions.csproj src/AdSearch.Sources.Abstractions/
COPY src/AdSearch.Sources.Google/AdSearch.Sources.Google.csproj src/AdSearch.Sources.Google/
COPY src/AdSearch.Sources.Meta/AdSearch.Sources.Meta.csproj src/AdSearch.Sources.Meta/
COPY src/AdSearch.Sources.TikTok/AdSearch.Sources.TikTok.csproj src/AdSearch.Sources.TikTok/
COPY src/AdSearch.Api/AdSearch.Api.csproj src/AdSearch.Api/
RUN dotnet restore src/AdSearch.Api/AdSearch.Api.csproj

COPY src/ src/
RUN dotnet publish src/AdSearch.Api/AdSearch.Api.csproj --configuration Release --no-restore --output /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# The relay writes downloads here and deletes them; the directory is a volume in compose so a
# container restart does not leave a file behind in a layer.
RUN mkdir -p /var/lib/adsearch/tmp && chown -R app:app /var/lib/adsearch

COPY --from=build /app ./

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    Relay__TempRoot=/var/lib/adsearch/tmp

USER app
EXPOSE 8080

ENTRYPOINT ["dotnet", "AdSearch.Api.dll"]
