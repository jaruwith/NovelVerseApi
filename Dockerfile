# syntax=docker/dockerfile:1@sha256:87999aa3d42bdc6bea60565083ee17e86d1f3339802f543c0d03998580f9cb89

FROM mcr.microsoft.com/dotnet/sdk:10.0.302-noble@sha256:72dd743782f2ae7e5476fd64f6a460045e3998dc862218b80e6944cba79a01b0 AS build
WORKDIR /src

COPY NovelVerse.Domain/NovelVerse.Domain.csproj NovelVerse.Domain/
COPY NovelVerse.Application/NovelVerse.Application.csproj NovelVerse.Application/
COPY NovelVerse.Infrastructure/NovelVerse.Infrastructure.csproj NovelVerse.Infrastructure/
COPY NovelVerse.Api/NovelVerse.Api.csproj NovelVerse.Api/
COPY NovelVerse.Migrations/NovelVerse.Migrations.csproj NovelVerse.Migrations/
RUN dotnet restore NovelVerse.Api/NovelVerse.Api.csproj \
    && dotnet restore NovelVerse.Migrations/NovelVerse.Migrations.csproj

COPY NovelVerse.Domain/ NovelVerse.Domain/
COPY NovelVerse.Application/ NovelVerse.Application/
COPY NovelVerse.Infrastructure/ NovelVerse.Infrastructure/
COPY NovelVerse.Api/ NovelVerse.Api/
COPY NovelVerse.Migrations/ NovelVerse.Migrations/
RUN dotnet publish NovelVerse.Api/NovelVerse.Api.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish \
    /p:UseAppHost=false \
    && dotnet publish NovelVerse.Migrations/NovelVerse.Migrations.csproj \
    --configuration Release \
    --no-restore \
    --output /app/migrations \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0.10-noble@sha256:f1126d438ccc359f51cc6d4701a8deae513856cf10f5fe645d29ea6403dcac6b AS migration
ARG APP_UID=1654
WORKDIR /app

ENV DOTNET_EnableDiagnostics=0

COPY --from=build --chown=${APP_UID}:${APP_UID} /app/migrations/ ./

USER ${APP_UID}:${APP_UID}
ENTRYPOINT ["dotnet", "NovelVerse.Migrations.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0.10-noble@sha256:f1126d438ccc359f51cc6d4701a8deae513856cf10f5fe645d29ea6403dcac6b AS runtime
ARG APP_UID=1654
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0 \
    MediaStorage__LocalRoot=/var/lib/novelverse/media

RUN mkdir -p /var/lib/novelverse/media \
    && chown -R ${APP_UID}:${APP_UID} /var/lib/novelverse /app

COPY --from=build --chown=${APP_UID}:${APP_UID} /app/publish/ ./

USER ${APP_UID}:${APP_UID}
EXPOSE 8080
ENTRYPOINT ["dotnet", "NovelVerse.Api.dll"]
