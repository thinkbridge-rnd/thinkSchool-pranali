# Day 5 – Piece 4: Deploy via Azure Developer CLI (azd)

## Objective

Deploy the Quotes API to Azure Container Apps with the Azure Developer CLI (`azd`), using `azure.yaml`, `infra/main.bicep` and `infra/main.parameters.json`, and verify the live URL with `/health`.

`azd` combines three steps into one command, `azd up`:

1. **package**: build the container image.
2. **provision**: deploy the Bicep infrastructure.
3. **deploy**: push the image to the registry and update the container app.

The settings for one deployment (subscription, region, resource group, secrets) are kept in a local azd environment (`.azure/<name>/`), not in the repository.

## Architecture

```
Day5/piece2/QuotesApi  (the single Quotes API, unchanged)
        │  docker build (Day5/piece4/Dockerfile, context = QuotesApi folder)
        ▼
acrquotesdm2k3v5dqmfv4.azurecr.io  (ACR Basic, new)
        │  pulled with the managed identity id-quotes-api (AcrPull)
        ▼
ca-quotes-api  (Container App, new)
        │  runs inside
        ▼
thinkschool-env  (existing Piece 3 environment, reused, not modified)
```

Everything is in `thinkschool-rg` (Central India). No application code was copied or changed. azd builds `Day5/piece2/QuotesApi` directly.

| File | Purpose |
|---|---|
| `azure.yaml` | azd project definition |
| `Dockerfile`, `Dockerfile.dockerignore` | Image build for Alpine (`linux-musl-x64`) |
| `infra/main.bicep` | Registry, identity, AcrPull role, container app |
| `infra/main.parameters.json` | Maps azd environment values to Bicep parameters |
| `.gitignore` | Keeps `.azure/` (local azd environment, including the JWT key) out of Git |

## azure.yaml

```yaml
name: thinkschool-quotes-api
infra:
  provider: bicep
  path: infra
services:
  quotes-api:
    project: ../piece2/QuotesApi
    language: dotnet
    host: containerapp
    docker:
      path: ../../piece4/Dockerfile # relative to the service project
      context: .                    # Day5/piece2/QuotesApi
```

- **`project`**: the service's source folder, here the existing Quotes API.
- **`host: containerapp`**: azd deploys to the Azure Container App tagged `azd-service-name: quotes-api`.
- **`docker.path` and `docker.context`**: both are relative to the project folder. `../../piece4/Dockerfile` resolves to `Day5/piece4/Dockerfile`. The build context is the API folder.

## Dockerfile and Alpine compatibility

```dockerfile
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
```

**Why a Dockerfile.** Without one, azd builds .NET images with the SDK's container publishing during `azd deploy`. The azd 1.40.2 program file contains `linux-x64` and no `linux-musl-x64`, so azd very probably builds for glibc. That would bring back the Piece 2 Alpine failure (`e_sqlite3` / `fcntl64: symbol not found`). This was inferred, not tested in Azure. The Dockerfile controls the target directly with `-r linux-musl-x64`, which packs the musl build of SQLite's native library.

**Other details:**

- The final image uses the same Alpine base as Piece 2.
- The app runs as the non-root `app` user (`$APP_UID`).
- `Dockerfile.dockerignore` sits next to the Dockerfile and excludes `bin/`, `obj/` and local `*.db` files. BuildKit reads a Dockerfile-specific ignore file, so nothing had to be added to the Piece 2 folder.

## Bicep infrastructure

`infra/main.bicep` (resource group scope) creates only what was missing:

| Resource | Name | Notes |
|---|---|---|
| Existing environment | `thinkschool-env` | Referenced with `existing`; never created, changed or deleted |
| Container registry | `acrquotesdm2k3v5dqmfv4` | Basic SKU, admin user disabled. The name is `acrquotes` + `uniqueString(resourceGroup().id)`. |
| User-assigned managed identity | `id-quotes-api` | The app's identity for pulling images |
| Role assignment | AcrPull | Gives `id-quotes-api` AcrPull on the registry only (`principalType: ServicePrincipal`) |
| Container App | `ca-quotes-api` | Uses the identity for the registry; `dependsOn` the role assignment |

Image pulls use the managed identity. No registry password exists anywhere.

On the first provision, the app runs a placeholder image (`containerapps-helloworld`). `azd deploy` then replaces it with the real image. `main.parameters.json` passes `${SERVICE_QUOTES_API_IMAGE_NAME=}`, so later provisions keep the deployed image.

Outputs read by azd: `AZURE_CONTAINER_REGISTRY_ENDPOINT`, `AZURE_CONTAINER_REGISTRY_NAME`, `SERVICE_QUOTES_API_NAME`, `SERVICE_QUOTES_API_URI`.

## JWT signing key and secrets

- The key was generated locally as 48 random bytes, encoded as base64. It was stored with `azd env set JWT_SIGNING_KEY …` and never printed.
- `main.parameters.json` contains only the reference `${JWT_SIGNING_KEY}`. The Bicep parameter is `@secure()`, so its value is hidden in deployment logs.
- In the app, the key is a Container Apps **secret** (`jwt-signing-key`). It reaches the app as `Jwt__SigningKey` through `secretRef`, not as a plain environment variable.
- The local azd environment (`.azure/quotes-day5/.env`) holds the key in plain text. `.azure/` is excluded by `Day5/piece4/.gitignore`, and `git check-ignore` confirmed this.

## Ingress, port and scaling

| Setting | Value |
|---|---|
| Ingress | External (public HTTPS), `transport: auto` |
| Target port | `8080` (the .NET container default) |
| CPU / memory | `0.25` vCPU / `0.5Gi` |
| Replicas | min `0`, max `1` |
| Revision mode | Single |

Min `0` lets the app scale to zero when idle, so it costs nothing while unused. The first request after idling takes longer while a replica starts. Max `1` is deliberate: each replica would have its own SQLite file.

## SQLite configuration and its limitation

`appsettings.json` uses `Data Source=quotes.db`, a path relative to `/app`. `/app` is owned by root, and the app runs as `app`, so the database could not be created there. Both the Dockerfile (`ENV`) and the Bicep (`ConnectionStrings__DefaultConnection`) set `Data Source=/tmp/quotes.db` instead. Windows development is unchanged.

**Limitation:** the container's storage is temporary. The database, with all its quotes and users, is reset whenever the replica restarts, scales to zero or a new revision starts. Migrations recreate the empty tables at startup. This is acceptable for this exercise. Data that must survive restarts would need a managed database, for example Azure SQL, which the API already supports with `Database:Provider=SqlServer`.

## Commands

Run from `Day5\piece4`:

```powershell
# One-time azd environment setup (local files only)
azd config set auth.useAzCliAuth true
azd env new quotes-day5 --location centralindia --subscription <subscription-id>
azd env set AZURE_RESOURCE_GROUP thinkschool-rg
$b = New-Object byte[] 48; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
azd env set JWT_SIGNING_KEY ([Convert]::ToBase64String($b)); Remove-Variable b

# Validate the Bicep
az bicep build --file infra\main.bicep --stdout

# Build only (local Docker image)
azd package quotes-api

# Build, provision and deploy
azd up
```

## Local Docker verification

Before deploying, the image built by `azd package` was run locally on port 8082, with only `Jwt__SigningKey` passed in:

| Check | Result |
|---|---|
| OS | Alpine Linux |
| Process user | `app` (non-root) |
| SQLite native library | `ldd` shows it linked to musl (`ld-musl-x86_64`) |
| Migrations | Applied at startup |
| `GET /health` | `HTTP 200`, `Healthy` |
| `GET /api/quotes?page=1&size=10` | `HTTP 200`, `[]` |

These results were checked in the terminal; no screenshots were saved for the local run.

## Azure deployment results

`azd up` output, from screenshot `02-azd-deployment.png`:

```text
(✓) Done: Container Registry: acrquotesdm2k3v5dqmfv4 (1m23.64s)
quotes-api  Done  36s
- Endpoint: https://ca-quotes-api.politedesert-378fa018.centralindia.azurecontainerapps.io/
SUCCESS: Your application was provisioned and deployed to Azure in 2 minutes 39 seconds.
  Provisioning: 2 minutes 1 second
  Deploying:    36 seconds
```

Live URL: **https://ca-quotes-api.politedesert-378fa018.centralindia.azurecontainerapps.io**

`az containerapp show` (`01-container-app.json`):

| Property | Value |
|---|---|
| Name | `ca-quotes-api` |
| Image | `acrquotesdm2k3v5dqmfv4.azurecr.io/thinkschool-quotes-api/quotes-api-quotes-day5:azd-deploy-1796985957` |
| Revision | `ca-quotes-api--azd-1796986093` |
| Target port | `8080` |
| Replicas | min `0`, max `1` |

The Azure portal (`05-azure-container-app.png`) shows `ca-quotes-api` with:

- status **Running**, in Central India;
- environment `thinkschool-env` (Workload profiles), logging to `workspace-thinkschoolrg8aHs`;
- tags `azd-env-name: quotes-day5` and `azd-service-name: quotes-api`.

## Azure endpoint verification

```powershell
curl.exe -i "https://ca-quotes-api.politedesert-378fa018.centralindia.azurecontainerapps.io/health"
```

```text
HTTP/1.1 200 OK
content-type: text/plain

Healthy
```

```powershell
curl.exe -i "https://ca-quotes-api.politedesert-378fa018.centralindia.azurecontainerapps.io/api/quotes?page=1&size=10"
```

```text
HTTP/1.1 200 OK
content-type: application/json; charset=utf-8

[]
```

The second response is a real EF Core query against SQLite in the container. It proves that the native library loaded, the migrations created the tables, and the database at `/tmp` works.

## Problems and solutions

| Problem | Cause | Solution |
|---|---|---|
| `az bicep build`: BCP120 on `location` | `environment.location` (from an `existing` resource) is not known when the deployment starts | `location` parameter, defaulting to `resourceGroup().location` (`centralindia`, the same region as the environment) |
| `azd package` reported "No artifacts were found" | Without a Dockerfile, azd builds .NET images only during deploy, so there was nothing to check locally | A Dockerfile in Piece 4, so `azd package` builds a local image that could be tested |
| azd's .NET build probably targets `linux-x64` (glibc) | Would break SQLite on Alpine (Piece 2 issue) | Dockerfile publishes with `-r linux-musl-x64` |
| Local container: `SQLite Error 14: unable to open database file` | The relative `quotes.db` resolved to the root-owned `/app`, and the app runs as non-root `app` | `ENV ConnectionStrings__DefaultConnection="Data Source=/tmp/quotes.db"` in the Dockerfile; same value in the Bicep |
| `GET /api/quotes` returned `400` | `page` and `size` are required query parameters (non-nullable `int` without defaults) | Use `/api/quotes?page=1&size=10` |
| `azd` not recognized in an existing terminal | It was installed after the terminal started, so the terminal's PATH didn't include it yet | Open a new terminal, or call `azd.exe` from `%LOCALAPPDATA%\Programs\Azure Dev CLI\` |

## Evidence

Files in `evidences/`:

1. `01-container-app.json`: deployed app properties (FQDN, image, revision, port, replicas).
2. `02-azd-deployment.png`: `azd up` output and the first `/health` call.
3. `03-health-check.png`: `/health` returning `HTTP/1.1 200 OK` and `Healthy`.
4. `04-quotes-api.png`: `/api/quotes?page=1&size=10` returning `HTTP/1.1 200 OK` and `[]`.
5. `05-azure-container-app.png`: Azure portal overview of `ca-quotes-api`.

Sensitive values were covered with `[redacted]` boxes before committing:

- the Azure portal deployment link in `02-azd-deployment.png`, which contains the subscription ID;
- the browser address bar, the signed-in account and the Subscription ID field in `05-azure-container-app.png`.

## Cost and cleanup

Prices are approximate and depend on region and current Azure pricing.

| Resource | How it is billed |
|---|---|
| ACR Basic `acrquotesdm2k3v5dqmfv4` | **Fixed daily charge**, about $0.17 per day (about $5 per month), whether or not it is used. Includes 10 GB of storage. |
| Container App `ca-quotes-api` (Consumption) | **Pay per use**: vCPU-seconds and GiB-seconds while a replica is running, plus requests. With min replicas `0` it costs nothing while scaled to zero. Each subscription gets a monthly free allowance, which this exercise's traffic stays well within. |
| Log Analytics `workspace-thinkschoolrg8aHs` | **Pay per GB ingested**, plus retention beyond the included period. The environment sends container console and system logs there. Low traffic produces little data, but it is not guaranteed to be free. |
| Managed identity `id-quotes-api` and the AcrPull role assignment | **No separate charge** |

No new environment, workspace or resource group was created. The Piece 3 environment is reused, so the only new fixed-cost resource is the registry.

**Cleanup:** `azd down` deletes the **entire** resource group `thinkschool-rg`, including the Piece 3 environment and both workspaces. Run it only after all Day 5 pieces are finished and reviewed. If the deployment must stay up for later pieces, the registry is the resource that keeps charging every day, and the container app costs almost nothing while scaled to zero.
