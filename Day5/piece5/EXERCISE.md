# Day 5 – Piece 5: Application Insights Monitoring and KQL

## Objective

Send request telemetry from the deployed Quotes API (`ca-quotes-api`) to Application Insights, generate traffic, and analyse request latency with KQL.

## What was already in place

No application code or NuGet changes were needed. The telemetry pipeline already exists in `Day5/piece2/QuotesApi/Program.cs`:

| Part | Implementation |
|---|---|
| Connection string | Lines 27–30 read `APPLICATIONINSIGHTS_CONNECTION_STRING` (or `ApplicationInsights:ConnectionString`). Azure Monitor is enabled only when it has a value. |
| Exporter | Lines 52–58: `UseAzureMonitor(...)` from `Azure.Monitor.OpenTelemetry.AspNetCore` 1.6.0 |
| Request telemetry | `AddAspNetCoreInstrumentation()`: one span per HTTP request, stored in the `requests` table |
| Dependency telemetry | `AddEntityFrameworkCoreInstrumentation()`: database spans, stored in the `dependencies` table |
| Custom spans | `quotes.list` (`QuoteRepository`) and `auth.refresh_token` (`AuthService`) from the `QuotesApi` ActivitySource |
| Structured logs | Serilog. With Azure Monitor enabled, logs also go to the OpenTelemetry logger and are stored in the `traces` table, linked to their request by operation ID. |

The deployed image (built in Piece 4) already contains `Azure.Monitor.OpenTelemetry.AspNetCore.dll`, `Azure.Monitor.OpenTelemetry.Exporter.dll` and the OpenTelemetry instrumentation libraries.

## Resources

| Resource | Resource group | Notes |
|---|---|---|
| `appi-quotes` (Application Insights) | `rg-quotes` | Existing (Day 4). Workspace-based (`law-quotes`), Central India, 90-day retention. Reused; nothing new was created. |
| `ca-quotes-api` (Container App) | `thinkschool-rg` | Existing (Piece 4) |

## Configuration

The connection string is stored as a Container Apps **secret** and exposed to the app through a secret reference, never as a plain value.

Configuration verified with `az containerapp show` (names only, no values):

| Environment variable | Source |
|---|---|
| `Jwt__SigningKey` | secret `jwt-signing-key` |
| `ConnectionStrings__DefaultConnection` | plain value (`Data Source=/tmp/quotes.db`) |
| `APPLICATIONINSIGHTS_CONNECTION_STRING` | secret `appinsights-connection-string` |

The secret was set with the Azure CLI, which created a new revision. The pattern is shown below; the connection string itself is never written to a file or a screenshot.

```powershell
$cs = az monitor app-insights component show -g rg-quotes -a appi-quotes --query connectionString -o tsv
az containerapp secret set -g thinkschool-rg -n ca-quotes-api --secrets "appinsights-connection-string=$cs"
az containerapp update -g thinkschool-rg -n ca-quotes-api --set-env-vars "APPLICATIONINSIGHTS_CONNECTION_STRING=secretref:appinsights-connection-string"
Remove-Variable cs
```

Resulting revision:

| Revision | Created (UTC) | Active | Health | Traffic |
|---|---|---|---|---|
| `ca-quotes-api--0000001` | 2026-12-11 12:03:13 | True | Healthy | 100% |

**Limitation:** this setting was applied directly to the Container App. It is not in `Day5/piece4/infra/main.bicep`. The Bicep defines the app's full list of environment variables, so a later `azd provision` or `azd up` would remove the secret reference. To keep it, add an optional `@secure()` parameter for the connection string to the Bicep.

## Traffic

Requests were sent to the live app:

```powershell
$base = "https://ca-quotes-api.politedesert-378fa018.centralindia.azurecontainerapps.io"
curl.exe -i "$base/health"
curl.exe -i "$base/api/quotes?page=1&size=10"
```

## KQL: request latency by operation

Run in **appi-quotes → Logs**:

```kusto
requests
| where timestamp > ago(30m)
| summarize count(), p50=percentile(duration, 50), p99=percentile(duration, 99) by name
| order by p99 desc
```

Result (`duration` is in milliseconds):

| name | count_ | p50 (ms) | p99 (ms) |
|---|---|---|---|
| `GET /api/quotes/` | 2 | 402.88 | 1980.73 |
| `GET /health` | 5 | 0.70 | 82.09 |

### Saved as a function

The query was saved in `appi-quotes` Logs as the function **`QuotesApiRequestLatency`** and verified in the Functions list. A saved function is a reusable, named query. Anyone with access can run it by its name instead of retyping the query:

```kusto
QuotesApiRequestLatency
```

### Analysis

**Measured facts** (from the query result):

- Telemetry arrives. Both endpoints appear in the `requests` table, which confirms that the connection string, the Azure Monitor exporter and the ASP.NET Core instrumentation work in Azure.
- `GET /health`: 5 requests, p50 0.70 ms, p99 82.09 ms.
- `GET /api/quotes/`: 2 requests, p50 402.88 ms, p99 1980.73 ms.
- `/api/quotes` is much slower than `/health` and varies widely between its two calls.

**Interpretation and hypotheses** (not measured separately):

- `/health` does no database or business work, which explains its sub-millisecond median. Its p99 most likely reflects one slower call among only 5 samples.
- `/api/quotes` runs an EF Core query against SQLite. *Inference:* the roughly 2 s call is most likely a first-request cost, either a cold start after scale-to-zero or EF Core building its model and query plan on first use. This was not proven. Confirming it would require comparing the slow request's start time with replica start events, or looking at its database time in the `dependencies` table.
- **Sample size:** with 2–7 requests, percentiles are not statistically meaningful. With 2 samples, p50 and p99 are roughly the two individual durations. The result shows that monitoring works and where to look, but it is not a performance benchmark.

## Evidence

Files in `evidences/`:

1. `01-kql-request-latency.png`: the KQL query and its results in `appi-quotes` Logs. The signed-in account (top right) and the browser link preview (bottom) are covered with `[REDACTED]` boxes. The original was a `.webp` file; the redacted copy is saved as PNG.

The saved function `QuotesApiRequestLatency` was verified in the portal's Functions list. No separate screenshot of it is included.

## Cost

| Item | Billing |
|---|---|
| `appi-quotes` / `law-quotes` | Pay per GB ingested. This exercise's traffic produced only a few records. |
| Container App | Unchanged from Piece 4: pay per use, nothing while scaled to zero |

No new Azure resources were created in this piece.

## Interview preparation

**Q: How does the Quotes API send telemetry to Application Insights?**
A: Through OpenTelemetry. `UseAzureMonitor()` from the Azure Monitor OpenTelemetry distro exports traces, logs and metrics. ASP.NET Core spans become `requests`, EF Core and HttpClient spans become `dependencies`, and logs become `traces`. The exporter is switched on only when `APPLICATIONINSIGHTS_CONNECTION_STRING` has a value.

**Q: Why store the connection string as a Container Apps secret?**
A: Secrets are not shown in the app's plain configuration, and environment variables reference them with `secretRef`. A plain environment variable would be visible to anyone who can read the app's settings. A connection string lets anyone send data into your Application Insights resource, so it should be protected even though it is not a password.

**Q: Why did changing the configuration create a new revision?**
A: In Container Apps, a revision is an unchangeable snapshot of the app's template: image, environment variables, scaling and so on. Changing environment variables changes the template, so a new revision is created. In single revision mode it receives all traffic.

**Q: Why might the setting disappear after `azd provision`?**
A: The Bicep defines the container's full list of environment variables. A setting added only with the CLI is not in that template, so the next deployment replaces the list without it. The fix is to add it to the Bicep as a secure parameter.

**Q: What do p50 and p99 tell you?**
A: p50 is the median: half of the requests were faster. p99 means 99% of requests were faster, so it shows the slow tail that a few users experience. Averages hide that tail. With very few samples, percentiles are unreliable.

**Q: Why was `/api/quotes` slower than `/health`?**
A: Measured: its p50 was about 403 ms against 0.7 ms. `/health` does no I/O, while `/api/quotes` runs a database query. Inferred but not proven: the 2-second outlier was likely a first-request cost (cold start after scale-to-zero, or EF Core initialisation).

**Q: Why save the query as a function?**
A: It becomes reusable by name (`QuotesApiRequestLatency`), keeps the logic in one place for the whole team, and can be called from other queries, dashboards or alerts.

**Q: Why does telemetry sometimes not appear immediately?**
A: Ingestion into Application Insights usually takes a few minutes, and some SDKs sample data. Check `itemCount` before comparing counts with the number of requests sent.
