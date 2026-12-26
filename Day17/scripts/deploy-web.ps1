# One-time setup: build the proxy image, then create the proxy and the Static Web App.
param([string]$CustomDomain = '')  # pass it once you have added the domain
# Needs: az login, Docker Desktop running.
$ErrorActionPreference = 'Stop'
$group = 'thinkschool-rg'
$registry = 'acrquotesdm2k3v5dqmfv4'
$image = "$registry.azurecr.io/quotes-proxy17:initial"
$day17 = Split-Path $PSScriptRoot -Parent
function Assert-Ok { if ($LASTEXITCODE -ne 0) { throw 'The last command failed.' } }

az acr login --name $registry; Assert-Ok
docker build -t $image "$day17\proxy\QuotesApiProxy"; Assert-Ok
docker push $image; Assert-Ok
az deployment group create -g $group -n day17-web -f "$day17\infra\web.bicep" -p proxyImage=$image customDomain=$CustomDomain --query properties.outputs; Assert-Ok
