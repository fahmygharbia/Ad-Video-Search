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
# The API carries both migration sets, so both are restored before the source is copied.
COPY src/AdSearch.Infrastructure.Migrations.Postgres/AdSearch.Infrastructure.Migrations.Postgres.csproj src/AdSearch.Infrastructure.Migrations.Postgres/
COPY src/AdSearch.Infrastructure.Migrations.SqlServer/AdSearch.Infrastructure.Migrations.SqlServer.csproj src/AdSearch.Infrastructure.Migrations.SqlServer/
RUN dotnet restore src/AdSearch.Api/AdSearch.Api.csproj

COPY src/ src/
RUN dotnet publish src/AdSearch.Api/AdSearch.Api.csproj --configuration Release --no-restore --output /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# Two reasons to touch apt here, both of them findings rather than habits:
#   libgssapi-krb5-2  Npgsql loads it at startup and the runtime image does not carry it, so without
#                     this the API exits before it binds a port and the proxy answers 502.
#   upgrade           the base image ships glibc one patch behind, which the image scan reports as
#                     two fixable HIGH findings. The image is patched at build time so the scan stays
#                     a gate instead of being softened into advice.
# Versions are not pinned: the base image's package set moves and a pinned build would rot.
# hadolint ignore=DL3005,DL3008
RUN apt-get update \
    && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && apt-get upgrade -y \
    && rm -rf /var/lib/apt/lists/*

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
