# Day 5 – Piece 2: .NET 10 Container Image

## Objective

Build and run a container image for the Quotes API using the .NET 10 SDK's built-in container publishing, without a Dockerfile, on the required base image `mcr.microsoft.com/dotnet/aspnet:10.0-alpine`.

## Final configuration

Container properties in `QuotesApi.csproj`:

| Property | Value |
|---|---|
| `ContainerRepository` | `quotes-api` |
| `ContainerImageTag` | `0.1.0` |
| `ContainerBaseImage` | `mcr.microsoft.com/dotnet/aspnet:10.0-alpine` |

The runtime identifier is not stored in the project file, because setting it there would also affect normal local builds on Windows. It is given on the publish command instead.

| Item | Value |
|---|---|
| .NET SDK | 10.0.404 |
| Runtime identifier | `linux-musl-x64` |
| Image OS | Alpine Linux 3.24.4 |
| Image | `quotes-api:0.1.0` |
| Container port | `8080` (the .NET 8+ default for container images) |

## Publish command

Run from the repository root:

```powershell
dotnet publish "Day5\piece2\QuotesApi\QuotesApi.csproj" -r linux-musl-x64 /t:PublishContainer
```

Output (8 NuGet vulnerability warnings for existing packages omitted):

```text
Building image 'quotes-api' with tags '0.1.0' on top of base image 'mcr.microsoft.com/dotnet/aspnet:10.0-alpine'.
Pushed image 'quotes-api:0.1.0' to local registry via 'docker'.
```

`-r linux-musl-x64` is required with the Alpine base image. See the next section.

## SQLite compatibility issue and fix

### What happened

The first attempt on Alpine used the publish command for ordinary Linux:

```powershell
dotnet publish "Day5\piece2\QuotesApi\QuotesApi.csproj" --os linux --arch x64 /t:PublishContainer
```

The container failed while initializing SQLite:

```text
System.DllNotFoundException: Unable to load shared library 'e_sqlite3'
... fcntl64: symbol not found
```

### Why it happened

Linux distributions use one of two C libraries:

- glibc: Ubuntu and Debian.
- musl: Alpine.

SQLite is not .NET code. EF Core SQLite uses a native library, `libe_sqlite3.so`, from the `SQLitePCLRaw.lib.e_sqlite3` package (version 2.1.11). That package contains a separate build for each platform, including `linux-x64` (glibc) and `linux-musl-x64` (musl).

`--os linux --arch x64` means the runtime identifier `linux-x64`, so the SDK packed the glibc build. On Alpine there is no glibc. The library asked for the glibc function `fcntl64`, which musl does not provide, so loading failed.

### Temporary workaround (commit `bf3f140`)

The base image was changed to `mcr.microsoft.com/dotnet/aspnet:10.0`. For .NET 10 this default tag is Ubuntu 24.04, which uses glibc, so the glibc library loaded correctly. This worked but did not meet the Alpine requirement.

### Fix

Publish with the musl runtime identifier `linux-musl-x64`. The SDK then packs the musl build of `libe_sqlite3.so`.

Verified inside the image:

```text
$ ldd /app/libe_sqlite3.so
    /lib/ld-musl-x86_64.so.1
    libc.so => /lib/ld-musl-x86_64.so.1
```

The library now links to musl with no missing symbols. No package versions or application code were changed.

## Container verification

### Run

```powershell
docker run --rm --name quotes-api-test -p 8080:8080 `
  -e "Jwt__SigningKey=$env:Jwt__SigningKey" `
  -e "ConnectionStrings__DefaultConnection=Data Source=/tmp/quotes.db" `
  quotes-api:0.1.0
```

`Jwt__SigningKey` must be at least 32 bytes. It is passed from an environment variable and is never stored in a file.

### OS check

```powershell
docker run --rm --entrypoint cat quotes-api:0.1.0 /etc/os-release
```

```text
ID=alpine
VERSION_ID=3.24.4
```

### Startup and migrations

`appsettings.json` limits EF Core logging to `Warning`, so migration messages are hidden by default. For verification only, the container was run with two extra environment variables:

```text
Serilog__MinimumLevel__Override__Microsoft.EntityFrameworkCore.Migrations=Information
Serilog__MinimumLevel__Override__Microsoft.Hosting.Lifetime=Information
```

Container log:

```text
INF  Microsoft.EntityFrameworkCore.Migrations: Applying migration '20261207072459_InitialCreate'.
INF  Microsoft.EntityFrameworkCore.Migrations: Applying migration '20261208032412_AddCollections'.
INF  Microsoft.EntityFrameworkCore.Migrations: Applying migration '20261208134015_AddUsers'.
INF  Microsoft.EntityFrameworkCore.Migrations: Applying migration '20261208135239_AddRefreshTokens'.
INF  Microsoft.EntityFrameworkCore.Migrations: Applying migration '20261209082945_AddQuoteCreatedByUserId'.
INF  Microsoft.EntityFrameworkCore.Migrations: Applying migration '20261209084353_AddUserScopes'.
INF  Microsoft.Hosting.Lifetime: Now listening on: http://[::]:8080
INF  Microsoft.Hosting.Lifetime: Application started. Press Ctrl+C to shut down.
```

The log contained no errors. The only warnings were the two Data Protection warnings. They appear because a container's key folder is deleted when the container is removed. The API uses JWTs, not Data Protection, so they are harmless here.

### Health check

```powershell
curl.exe -i http://localhost:8080/health
```

```text
HTTP/1.1 200 OK
Content-Type: text/plain

Healthy
```

### Database endpoint

`GET /api/quotes?page=1&size=10` returned `HTTP 200` with `[]`. This is a real SQLite query on the new, empty database, which proves the native library loads and works.

## Integration tests

```powershell
dotnet test "Day5\piece2\Quotes.Tests.Integration\Quotes.Tests.Integration.csproj"
```

| Result | Value |
|---|---|
| Passed | 49 |
| Failed | 0 |
| Skipped | 0 |
| Duration | 51 s |

These tests run the API in-process against SQL Server in Docker (Testcontainers). They confirm the project change broke nothing. They do not run inside the Alpine image. The container checks above cover the image.

## Deviation from the requirements

None in the final version. It uses the required `mcr.microsoft.com/dotnet/aspnet:10.0-alpine` base image.

The only extra requirement is `-r linux-musl-x64` on the publish command. Publishing for `linux-x64` with this base image builds without errors but fails at runtime, as described above.

## Evidence

Screenshots of the final Alpine image `quotes-api:0.1.0` (image ID `a05d9fe65603`) in the `evidences` directory:

1. `Docker run.png`: the `docker run` command and container startup.
2. `curl_exe_proff.png`: `curl.exe -i http://localhost:8080/health` returning `HTTP/1.1 200 OK` and `Healthy`.

The screenshots do not show the OS. `docker exec quotes-api-test cat /etc/os-release` on that same running container returned `ID=alpine` and `VERSION_ID=3.24.4`.

The screenshots of the earlier Ubuntu image are in commit `bf3f140`.

## Conclusion

The Quotes API is built and run as an Alpine-based container with the .NET 10 SDK's built-in container publishing, without a Dockerfile. SQLite works because the image is published for `linux-musl-x64`. The container applies all migrations at startup and `/health` returns `200 Healthy`.
