# Day 5 – Piece 3: Azure Container Apps Environment

## Objective

Create a resource group and an Azure Container Apps environment with the Azure CLI, and capture the JSON output of `az containerapp env show`.

This piece needs no container registry, container app, ingress or scaling configuration.

## Commands

Run once per subscription. They add the Container Apps CLI extension and register the resource provider:

```powershell
az extension add --name containerapp --upgrade
az provider register --namespace Microsoft.App
```

Create the resource group and the environment:

```powershell
az group create -n thinkschool-rg -l centralindia
az containerapp env create -n thinkschool-env -g thinkschool-rg -l centralindia
```

No Log Analytics workspace was given, so `az containerapp env create` created one automatically (`workspace-thinkschoolrg…`) and connected the environment's logs to it.

Show the environment:

```powershell
$ev = "Day5\piece3\evidences"

# Key fields only
az containerapp env show -g thinkschool-rg -n thinkschool-env --query "{name:name, location:location, state:properties.provisioningState, defaultDomain:properties.defaultDomain, staticIp:properties.staticIp, workloadProfiles:properties.workloadProfiles, logsDestination:properties.appLogsConfiguration.destination, workspaceCustomerId:properties.appLogsConfiguration.logAnalyticsConfiguration.customerId}" -o json | Out-File "$ev\01-environment.json" -Encoding utf8

# Complete output
az containerapp env show -g thinkschool-rg -n thinkschool-env -o json | Out-File "$ev\02-environment-full.json" -Encoding utf8
```

## Result

| Property | Value |
|---|---|
| Resource group | `thinkschool-rg` (Central India) |
| Environment | `thinkschool-env` |
| Provisioning state | `Succeeded` |
| Environment mode | `WorkloadProfiles`, with the `Consumption` profile |
| Default domain | `politedesert-378fa018.centralindia.azurecontainerapps.io` |
| Static IP | `4.224.152.74` |
| Logs destination | `log-analytics` (workspace customer ID `1992c4a8-…`) |
| Public network access | `Enabled` |
| Zone redundant | `false` |
| VNet | none (managed network) |

The full JSON output is in the evidence files.

## Key concepts

- **Resource group**: a folder for Azure resources that share a lifecycle. Deleting `thinkschool-rg` deletes everything inside it, which makes cleanup a single command.
- **Container Apps environment**: the shared boundary that container apps run in. Apps in one environment share the same virtual network, log destination (here Log Analytics) and domain (`*.politedesert-378fa018…azurecontainerapps.io`). The environment itself runs no code. On the Consumption profile, compute is billed only for running app replicas (vCPU-seconds, GiB-seconds and requests), so an environment with no apps has no compute charges. Associated services are billed separately, for example Log Analytics data ingestion and retention, and a container registry if one is added.
- **Container app**: one deployable service inside an environment, built from a container image. It has settings such as ingress (public or internal HTTPS endpoint), scaling rules (including scale to zero), secrets and environment variables.
- **Revision**: an unchangeable snapshot of a container app's configuration and image. Changing the image or settings creates a new revision. Traffic can be split between revisions, which allows blue-green or canary releases, and a bad change can be undone by sending traffic back to an earlier revision.
- **Workload profile**: the type of machine that apps run on. `Consumption` is serverless and billed per use. Dedicated profiles reserve machines and cost money even when idle.

## Note: extra Log Analytics workspace

`thinkschool-rg` contains two automatically created workspaces:

- `workspace-thinkschoolrg4uz5`, created 09:02:16 UTC;
- `workspace-thinkschoolrg8aHs`, created 09:06:31 UTC.

The environment uses only `8aHs` (customer ID `1992c4a8-…`). The environment's `lastModifiedAt` is 09:07:06, which suggests `az containerapp env create` was run a second time. That second run created a new workspace and left `4uz5` unused. `4uz5` will be deleted after its dependency checks pass. Passing `--logs-workspace-id` to `env create` would have prevented this.

## Evidence

Files in `evidences/`:

1. `01-environment.json`: key fields from `az containerapp env show`.
2. `02-environment-full.json`: complete `az containerapp env show` output.

The JSON contains no secrets: `sharedKey` is `null`, and there are no connection strings or keys. In `02-environment-full.json`, the subscription ID, the creator's email address and `customDomainVerificationId` are replaced with `<subscription-id>` and `<redacted>`. All other values are unchanged.
