# Quotes API image for azd. Build context: Day5/piece2/QuotesApi (see azure.yaml).
# Publishes for linux-musl-x64 so the musl build of SQLite's native library matches Alpine.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY QuotesApi.csproj .
RUN dotnet restore -r linux-musl-x64
COPY . .
RUN dotnet publish QuotesApi.csproj -c Release -r linux-musl-x64 --self-contained false --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine
WORKDIR /app
COPY --from=build /app .
# SQLite needs a folder the non-root app user can write to; /app is owned by root.
ENV ConnectionStrings__DefaultConnection="Data Source=/tmp/quotes.db"
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "QuotesApi.dll"]
