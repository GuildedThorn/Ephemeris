# syntax=docker/dockerfile:1.7

FROM oven/bun:1 AS frontend
WORKDIR /source/frontend
COPY frontend/package.json frontend/bun.lock ./
RUN bun install --frozen-lockfile
COPY frontend/ ./
RUN bun run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY Ephemeris.csproj ./
RUN dotnet restore Ephemeris.csproj
COPY . ./
COPY --from=frontend /source/wwwroot ./wwwroot
RUN dotnet publish Ephemeris.csproj \
    --configuration Release \
    --output /publish \
    --no-restore \
    -p:UseAppHost=false \
    -p:SkipFrontendBuild=true

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://0.0.0.0:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    Ephemeris__DataDirectory=/data \
    LocalApi__BaseUrl=http://127.0.0.1:8080
EXPOSE 8080
VOLUME ["/data"]
COPY --from=build --chown=$APP_UID:$APP_UID /publish ./
USER $APP_UID
ENTRYPOINT ["dotnet", "Ephemeris.dll"]
