# Quotes API image for Day 17 (Azure Container Apps, Azure SQL with Managed Identity).
#
# Build context: Day17/backend (the folder that contains this file), so the command is:
#   docker build -f Day17/backend/Dockerfile Day17/backend
# The context is filtered by Day17/backend/.dockerignore.
#
# Publishes for linux-musl-x64 so the musl build of SQLite's native library matches Alpine.
# No connection string is set here. The database comes from the Container Apps environment
# (ConnectionStrings__DefaultConnection and Database__Provider).

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY QuotesApi/QuotesApi.csproj ./QuotesApi/
RUN dotnet restore ./QuotesApi/QuotesApi.csproj -r linux-musl-x64
COPY QuotesApi/ ./QuotesApi/
RUN dotnet publish ./QuotesApi/QuotesApi.csproj -c Release -r linux-musl-x64 --self-contained false --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine
WORKDIR /app
COPY --from=build /app .
# Microsoft.Data.SqlClient (Azure SQL) needs ICU, which the Alpine image leaves out.
RUN apk add --no-cache icu-libs icu-data-full
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false
# Runs as the image's built-in non-root user (APP_UID). /app is owned by root and is read-only for it.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "QuotesApi.dll"]
