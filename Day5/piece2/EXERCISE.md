# Day 5 – Piece 2: .NET 10 Container Image

## Objective

Build and run a container image for the Quotes API using .NET 10 built-in container publishing support, without creating a Dockerfile.

## Implementation

Configured container properties in `QuotesApi.csproj`:

- Container repository: `quotes-api`
- Image tag: `0.1.0`
- Target platform: Linux x64
- Base image: `mcr.microsoft.com/dotnet/aspnet:10.0`

Published the container using:

```powershell
dotnet publish "Day5\piece2\QuotesApi\QuotesApi.csproj" --os linux --arch x64 /t:PublishContainer
```

The build and container publishing completed successfully.

## SQLite Compatibility Issue

Initially, the assignment specified the Alpine ASP.NET runtime image:

`mcr.microsoft.com/dotnet/aspnet:10.0-alpine`

When running the container, SQLite failed to load its native `e_sqlite3` library. The error included:

`fcntl64: symbol not found`

This was caused by native-library compatibility between the SQLite dependency and the Alpine runtime environment.

To resolve the issue, I switched to the Debian-based .NET 10 ASP.NET runtime image:

`mcr.microsoft.com/dotnet/aspnet:10.0`

After rebuilding, the application started successfully and SQLite database migrations completed.

**Note:** The final working image uses Debian rather than the originally specified Alpine image.

## Container Verification

Image name: `quotes-api:0.1.0`

Container port: `8080`

The container was started using:

```powershell
docker run --rm --name quotes-api-test -p 8080:8080 `
  -e "Jwt__SigningKey=$env:Jwt__SigningKey" `
  -e "ConnectionStrings__DefaultConnection=Data Source=/tmp/quotes.db" `
  quotes-api:0.1.0
```

Health endpoint tested:

`http://localhost:8080/health`

Response:

```text
HTTP/1.1 200 OK

Healthy
```

## Evidence

Screenshots are available in the `evidences` directory:

1. `Docker run proof.png` – Container startup.
2. `curl_exe_response.png` – Successful health endpoint response.

## Conclusion

Successfully built and ran the Quotes API as a Docker container using .NET 10 built-in container publishing, without a Dockerfile. Verified the running application through its health endpoint.
