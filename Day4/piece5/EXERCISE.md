# Day 4 – Piece 5: Azure Application Insights

## Goal

Send the API's traces, metrics and logs to Azure Application Insights through the Azure
Monitor OpenTelemetry distro, without losing anything from Piece 4. The connection
string comes from Azure Key Vault (read with the App Service managed identity) or from
the `APPLICATIONINSIGHTS_CONNECTION_STRING` setting, and is never stored in the code.

This piece is a copy of `Day4/piece4`. Pieces 1–4 and Day 3 are unchanged.

The code was first verified with automated tests that use a fake, offline connection
string. It was then checked against a real Application Insights resource, with the API
running locally (nothing was deployed). See [Live verification results](#live-verification-results).

## Packages

Added to `QuotesApi/QuotesApi.csproj`:

| Package | Version | Why |
|---|---|---|
| `Azure.Monitor.OpenTelemetry.AspNetCore` | 1.6.0 | The Azure Monitor OpenTelemetry distro: exports traces, metrics and logs to Application Insights. |
| `Azure.Extensions.AspNetCore.Configuration.Secrets` | 1.5.2 | Reads Key Vault secrets as configuration values (`AddAzureKeyVault`). |
| `Azure.Identity` | 1.21.0 | `DefaultAzureCredential`: managed identity in Azure, your own sign-in locally. |
| `OpenTelemetry.Instrumentation.SqlClient` | 1.20.2 | Referenced but **not called**, to stop duplicate database spans (see below). |

Checks done before choosing:

- The distro 1.6.0 needs OpenTelemetry 1.15.x or newer. The project already uses 1.20.x,
  so the existing packages stay as they are.
- `dotnet list package --include-transitive` shows no .NET 11 packages.
- The API is **`UseAzureMonitor()`**, called on the OpenTelemetry builder. The package
  has no `AddAzureMonitor()` method (checked in the 1.6.0 assembly).

## Configuration (`Program.cs`)

### 1. Optional Key Vault

```csharp
var keyVaultUri = builder.Configuration["KeyVault:Uri"];
if (!string.IsNullOrWhiteSpace(keyVaultUri))
{
    builder.Configuration.AddAzureKeyVault(new Uri(keyVaultUri), new DefaultAzureCredential());
}
```

- When `KeyVault:Uri` is empty (the default), Key Vault is not used at all.
- Key Vault secret names cannot contain `:`. The provider turns `--` into `:`, so the
  secret **`ApplicationInsights--ConnectionString`** becomes the setting
  `ApplicationInsights:ConnectionString`.
- `DefaultAzureCredential` uses the App Service managed identity in Azure, and your
  `az login` (or Visual Studio) sign-in when running locally. No passwords or keys.

### 2. Connection string and switch

```csharp
var appInsightsConnectionString = FirstNonEmpty(
    builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"],
    builder.Configuration["ApplicationInsights:ConnectionString"]);
var azureMonitorEnabled = appInsightsConnectionString is not null;
```

The standard environment variable wins; otherwise the Key Vault value is used. With no
connection string, Application Insights stays off and the app behaves exactly like Piece 4.
`appsettings.json` only contains empty placeholders:

```json
"KeyVault": { "Uri": "" },
"ApplicationInsights": { "ConnectionString": "" }
```

### 3. Azure Monitor next to the existing tracing

```csharp
var openTelemetry = builder.Services.AddOpenTelemetry();

if (azureMonitorEnabled)
{
    openTelemetry.UseAzureMonitor(options => options.ConnectionString = appInsightsConnectionString);
}

openTelemetry
    .ConfigureResource(resource => resource.AddService(QuotesApiTelemetry.SourceName))
    .WithTracing(tracing => { /* unchanged from Piece 4 */ });
```

`UseAzureMonitor` exports:

- **Traces:** requests, EF Core database calls, HTTP calls and our `auth.refresh_token` spans.
- **Metrics:** ASP.NET Core and HttpClient metrics (for example request duration).
- **Logs:** every log line, through the OpenTelemetry logger (see the next section).

Everything from Piece 4 is kept: the `QuotesApi` ActivitySource, the
`auth.refresh_token` span and its tags and event, ASP.NET Core, EF Core and HttpClient
instrumentation, the OTLP and console exporters, and both log correlation ids.

### 4. Logs from Serilog to Application Insights

```csharp
if (azureMonitorEnabled)
{
    builder.Logging.ClearProviders();
}

builder.Services.AddSerilog((services, logger) => logger
    .ReadFrom.Configuration(builder.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext(),
    writeToProviders: azureMonitorEnabled);
```

- Serilog replaces the .NET logger, so by default nothing reaches other logging
  providers. `writeToProviders: true` makes Serilog also pass every event to the
  registered providers, including the OpenTelemetry logger that `UseAzureMonitor` adds.
- `ClearProviders()` first removes the default Console, Debug and EventSource providers.
  Without it, the console would show every line twice (Serilog's line and the default
  console provider's line).
- The log record is written while the request's span is active, so in Application
  Insights it carries the same `operation_Id` as the request. That is the W3C trace id
  that the console log shows as `trace=...`.

## Avoiding duplicates

| Possible duplicate | What was done |
|---|---|
| ASP.NET Core and HttpClient instrumentation added by both the distro and `Program.cs` | The distro uses the same `OpenTelemetry.Instrumentation.AspNetCore` and `.Http` packages. The request span is created once by ASP.NET Core itself, and the tests confirm one server span per request. |
| **Database spans**: the distro has its own built-in SqlClient instrumentation | Found by test: with Azure Monitor on, each query produced **2** client spans (EF Core plus SqlClient). The distro only adds its built-in copy when `OpenTelemetry.Instrumentation.SqlClient` is *not* referenced, so the project references that package without calling it. The same test then shows exactly **1** database span (EF Core). |
| Log lines | The test checks that each `AuthService` log line reaches the OpenTelemetry logger exactly as many times as Serilog wrote it. |
| Exporters | Azure Monitor is the only exporter in Azure. OTLP is only active when `OpenTelemetry:Otlp:Endpoint` is set (Development: local Jaeger), and the console exporter stays off by default. They send to different places, so nothing is sent twice to the same place. |

**Sampling.** The distro's default sampler limits how many traces per second are kept.
This default is kept for real use. The tests switch it to 100%, because it dropped a test
request when several ran quickly one after another.

## Automated tests

`Quotes.Tests.Integration/AzureMonitorTests.cs` starts the API with Application Insights
switched on, using a fake connection string (zero instrumentation key, endpoints on a closed
local port), with live metrics and offline storage switched off. Nothing leaves the machine.

| Test | What it proves |
|---|---|
| `WithAzureMonitor_GetQuote_HasOneServerSpanAndOneDatabaseSpan` | With the distro on, `GET /api/quotes/{id}` still has exactly one server span (parent = caller's span) and exactly **one** database span, from EF Core, under it. |
| `WithAzureMonitor_Refresh_KeepsCustomSpanAndSendsLogsWithTheTraceId` | The `auth.refresh_token` span still comes from the `QuotesApi` source with `outcome = rotated`. The login's `AuthService` log line reaches the OpenTelemetry logger with that request's W3C trace id, and is not duplicated. |

Every other test factory sets the Key Vault URI and both connection-string settings to
empty, so tests never contact Azure, even on a machine that has
`APPLICATIONINSIGHTS_CONNECTION_STRING` set.

### Results

Full suite, one run with coverage (`Day4/piece5/coverlet.runsettings`, Migrations excluded):

| | Result |
|---|---|
| Tests | **47 / 47 passing** (45 from Piece 4 + 2 new) |
| Line coverage | **85.33%** (867 / 1016) |
| Branch coverage | **69.02%** (127 / 184) |

The Key Vault line in `Program.cs` is not covered by tests on purpose: running it would
need a real vault and Azure sign-in.

## Azure setup

Example names are used below; Key Vault and App Service names must be globally unique.
All commands use the Azure CLI (`az login` first). They create billable resources, so
delete the resource group when finished.

Regions used in this exercise: the resource group `rg-quotes` is in **West Europe**; the
Log Analytics workspace and Application Insights are in **Central India**. A resource
group's region is only where Azure keeps the group's own metadata; the resources inside it
can be in other regions. Step 1 was carried out. Steps 2–4 (Key Vault and App Service)
were not deployed; the application code supports this configuration, but the Azure Key
Vault and App Service managed-identity path was not configured or verified.

### 1. Application Insights

```powershell
az group create --name rg-quotes --location westeurope
az monitor log-analytics workspace create --resource-group rg-quotes --workspace-name law-quotes `
  --location centralindia
az monitor app-insights component create --app appi-quotes --resource-group rg-quotes `
  --location centralindia --workspace law-quotes
az monitor app-insights component show --app appi-quotes --resource-group rg-quotes `
  --query connectionString --output tsv
```

The last command prints the connection string. It can also be copied from the
Application Insights resource's **Overview** page in the Azure portal.

### 2. Key Vault and the secret

```powershell
az keyvault create --name kv-quotes-<unique> --resource-group rg-quotes --location centralindia `
  --enable-rbac-authorization true
```

To add a secret you need the **Key Vault Secrets Officer** role on the vault (assign it to
your own account in the portal under the vault's **Access control (IAM)** if needed). Then:

```powershell
az keyvault secret set --vault-name kv-quotes-<unique> `
  --name "ApplicationInsights--ConnectionString" --value "<connection string from step 1>"
```

### 3. App Service with managed identity and Key Vault access

```powershell
# Turn on the system-assigned managed identity and note the printed principalId.
az webapp identity assign --resource-group rg-quotes --name app-quotes-<unique>

# Allow that identity to read secrets (read only).
$vaultId = az keyvault show --name kv-quotes-<unique> --query id --output tsv
az role assignment create --assignee <principalId> --role "Key Vault Secrets User" --scope $vaultId
```

### 4. App Service settings

```powershell
az webapp config appsettings set --resource-group rg-quotes --name app-quotes-<unique> `
  --settings KeyVault__Uri=https://kv-quotes-<unique>.vault.azure.net/
```

`__` in an app setting name means `:` in .NET configuration, so this sets `KeyVault:Uri`.
The app then reads `ApplicationInsights--ConnectionString` from Key Vault with its managed
identity. The other required settings (database connection string, `Jwt__Key`, seed user)
are set the same way, ideally also as Key Vault secrets.

Alternative without code: set `APPLICATIONINSIGHTS_CONNECTION_STRING` as an app setting
whose value is a Key Vault reference,
`@Microsoft.KeyVault(VaultName=kv-quotes-<unique>;SecretName=ApplicationInsights--ConnectionString)`.
App Service resolves it with the same managed identity.

## Running locally

**Option A – environment variable** (simplest, nothing stored in files):

```powershell
$env:APPLICATIONINSIGHTS_CONNECTION_STRING = "<connection string>"
$env:ConnectionStrings__DefaultConnection = "Data Source=$env:TEMP\quotes-appinsights.db"
$env:Jwt__Key = "local-appinsights-check-key-at-least-32-bytes!!"
$env:Seed__Email = "seed@example.com"
$env:Seed__Password = "local-check-password"
dotnet run --project Day4/piece5/QuotesApi --launch-profile http
```

**Option B – Key Vault with your own sign-in:** run `az login`, make sure your account has
**Key Vault Secrets User** on the vault, then set
`$env:KeyVault__Uri = "https://kv-quotes-<unique>.vault.azure.net/"` instead of the
connection string. `DefaultAzureCredential` uses your Azure CLI sign-in.

Never put the connection string in `appsettings*.json`, in the repository, or in a
screenshot. `dotnet user-secrets` is also fine for local use.

## Verifying in Application Insights

Send a few requests (login, refresh, refresh again, `POST /api/quotes`), then wait
2–5 minutes for the data to arrive.

| Where | What to check |
|---|---|
| **Live metrics** | Incoming requests appear within seconds while the app runs. |
| **Transaction search** / **Performance** | `POST /api/auth/refresh` requests. Opening one shows the end-to-end transaction: request → `auth.refresh_token` → database calls. |
| **Logs** – `requests` | One row per HTTP request (name, duration, result code). |
| **Logs** – `dependencies` | EF Core database calls and our `auth.refresh_token` span (`InProc`), with `customDimensions` such as `user.id` and `outcome`. |
| **Logs** – `traces` | The Serilog log lines, for example the `SECURITY: replaced refresh token reused…` warning. |
| **Logs** – `customMetrics` / **Metrics** | ASP.NET Core metrics such as `http.server.request.duration`. |
| **Application map** | The `QuotesApi` node and its database dependency. |

Logs and traces are linked: `operation_Id` is the W3C trace id that the console log prints
as `trace=...`. One request's full picture:

```kusto
union requests, dependencies, traces
| where operation_Id == "<trace id from the console log>"
| order by timestamp asc
```

## KQL queries

**The 10 slowest requests in the last hour:**

```kusto
requests
| where timestamp > ago(1h)
| order by duration desc
| take 10
```

**Requests to `POST /api/quotes`**, average response time in 5-minute windows:

```kusto
requests
| where timestamp > ago(1h)
| where name in ("POST /api/quotes", "POST /api/quotes/")
| summarize avg_duration_ms = avg(duration), request_count = count() by bin(timestamp, 5m)
| order by timestamp desc
```

`duration` is in milliseconds. The endpoint is mapped as `/` inside the `/api/quotes` group,
so both spellings of the request name are included; check the exact name in the `requests`
table once data arrives.

## Alert: average response time above 500 ms

Two alert rules are enabled on `appi-quotes`:

- Option A is the endpoint-specific **custom log search alert** for `POST /api/quotes/`.
- Option B is the broader **Azure Monitor metric alert** for all API requests.

Both rules use a 500 ms average-response-time threshold. Their scopes and evaluation
settings differ, as described below.

### Option A – endpoint-specific log search alert (created)

The custom log search alert `QuotesApi-POST-High-Response-Time` was created and enabled on
`appi-quotes`. It filters the exact request name observed in Application Insights,
`POST /api/quotes/`, and uses this query:

```kusto
requests
| where timestamp > ago(5m)
| where name == "POST /api/quotes/"
| summarize avg_duration_ms = avg(duration)
| where avg_duration_ms > 500
```

| Setting | Value |
|---|---|
| Signal type | Log search – Custom log search |
| Query type | Aggregated logs |
| Measure | `avg_duration_ms` |
| Aggregation | Average |
| Aggregation granularity | 5 minutes |
| Alert logic | Greater than 500 |
| Frequency of evaluation | 5 minutes |
| Evaluation period | 5 minutes (1 aggregated point) |
| Number of violations | 1 |
| Severity | 2 – Warning |
| Status | Enabled |
| Action group | `QuotesApi-Email-Alerts` (1 email notification) |

The query returns a row only when the average duration for matching requests in the
five-minute query window exceeds 500 ms. The alert is therefore endpoint-specific.

The email recipient in the action group is verified. The Azure portal's manual
**Test action group** operation did not complete: the Activity Log recorded
`CreateNotifications`, error code `Conflict`, message `Free subscription not supported`.
No test email arrived. Email delivery from an actual fired alert has not been verified.

### Option B – metric alert on server response time (also created)

An Azure Monitor **metric** alert rule, `QuotesApi-High-Response-Time`, was also created on
`appi-quotes`. It uses the Application Insights metric `requests/duration` (shown in the
portal as server response time), not a KQL query:

| Setting | Value |
|---|---|
| Signal type | Metrics |
| Signal | `requests/duration` (server response time) |
| Aggregation | Average |
| Condition | Greater than 500 ms |
| Evaluation frequency | 1 minute |
| Lookback period | 5 minutes |
| Severity | 2 – Warning |

The differences from Option A:

- **Scope:** the metric covers every request to the API; Option A only looks at
  `POST /api/quotes/`.
- **Speed:** the metric rule is evaluated every minute; Option A every 5 minutes.
- **Cost:** Azure estimated $0.10 per month for this metric rule.

## Live verification results

### Azure resources created

| Resource | Name | Region |
|---|---|---|
| Resource group | `rg-quotes` | West Europe |
| Log Analytics workspace | `law-quotes` | Central India |
| Application Insights | `appi-quotes` | Central India |
| Metric alert rule | `QuotesApi-High-Response-Time` (on `appi-quotes`) | – |
| Log search alert rule | `QuotesApi-POST-High-Response-Time` (on `appi-quotes`) | Central India |
| Action group | `QuotesApi-Email-Alerts` (one verified email recipient) | Central India |

The resources above were created. Key Vault and App Service (steps 2–4 of
[Azure setup](#azure-setup)) were not deployed: the API ran locally, with the connection
string in the `APPLICATIONINSIGHTS_CONNECTION_STRING` environment variable of the terminal
that started it (Running locally, Option A). The code path for Key Vault and managed
identity is implemented but was not verified against deployed Azure resources.

### What was verified

| Check | Result |
|---|---|
| Local run | The API starts locally on .NET 10 with a SQLite database. |
| Live Metrics | Shows incoming requests and dependencies while the API runs. |
| `requests` table | Contains both successful and failed API requests. |
| `traces` table | Contains the application's log lines and EF Core database log lines. |
| Security warning | The refresh-token reuse warning was found with a KQL query on `traces`, with `severityLevel` 2 (Warning). |
| `dependencies` table | Contains SQLite database calls and the `auth.refresh_token` span. |
| Application map | Shows the `QuotesApi` node and its SQLite database dependency, `Users \| main`. |

### Alert rules and notification verification

The two alert rules were visible in the Azure portal with status **Enabled**.

**Metric alert – `QuotesApi-High-Response-Time`**

| Setting | Value |
|---|---|
| Type | Azure Monitor metric alert |
| Target | `appi-quotes` |
| Condition | Average `requests/duration` greater than 500 ms |
| Evaluation frequency | 1 minute |
| Lookback period | 5 minutes |
| Severity | 2 – Warning |
| Estimated cost shown by Azure | $0.10 per month |

**Log search alert – `QuotesApi-POST-High-Response-Time`**

The endpoint-specific configuration is recorded in
[Option A](#option-a--endpoint-specific-log-search-alert-created). Azure showed an
estimated monthly cost of **$1.50** for this log search alert.

**Email action group**

`QuotesApi-Email-Alerts` is attached to the log search alert and contains one email
notification. The recipient's email verification status is **Verified**. However, the
manual action-group test did not send an email. The Activity Log showed operation
`CreateNotifications`, error code `Conflict`, and message `Free subscription not supported`.
Therefore, the action group configuration and recipient verification are confirmed, but
actual email delivery (including delivery from a fired alert) remains unverified.

The alert rules were created and enabled; neither alert was deliberately forced to fire
during this exercise.

### Evidence

Screenshots from the Azure portal, stored in [`evidences/`](evidences/):

**Live Metrics** – incoming requests, outgoing dependency calls and sample telemetry (log
lines) while the API was running locally against the temporary SQLite database:

![Live Metrics for appi-quotes](evidences/Live_matrics.png)

**Dependencies** – KQL on the `dependencies` table: SQLite calls (`Users | main`) and the
`auth.refresh_token` span (`InProc`), all successful:

![Dependencies table query results](evidences/Dependancies%20are%20tracked.png)

**Application map** – the `QuotesApi` node calling its SQLite database, `Users | main`:

![Application map for appi-quotes](evidences/Application%20map.png)

**Alert rule** – `QuotesApi-High-Response-Time`: condition `requests/duration > 500`,
severity 2 – Warning, signal type Metrics, status Enabled:

![Alert rules list showing QuotesApi-High-Response-Time](evidences/Action%20rule.png)

The `requests` table, the `traces` table and the refresh-token reuse warning were checked
in the portal as listed above, but have no screenshot here.

No connection strings, instrumentation keys, passwords or tokens are recorded in this file
or shown in these screenshots.

## Cleanup

```powershell
az group delete --name rg-quotes --yes
```
