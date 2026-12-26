# Lets GitHub Actions sign in to Azure without any stored secret (OpenID Connect).
param([Parameter(Mandatory)][string]$Repository, [string]$Branch = 'main')  # Repository = owner/name
$ErrorActionPreference = 'Stop'
$group = 'thinkschool-rg'
function Assert-Ok { if ($LASTEXITCODE -ne 0) { throw 'The last command failed.' } }

$identity = az identity create -g $group -n id-github-day17 | ConvertFrom-Json; Assert-Ok
$repo = gh api "repos/$Repository" | ConvertFrom-Json; Assert-Ok
az identity federated-credential create -g $group --identity-name id-github-day17 -n github `
    --issuer https://token.actions.githubusercontent.com --audiences api://AzureADTokenExchange `
    --subject "repo:$($repo.owner.login)@$($repo.owner.id)/$($repo.name)@$($repo.id):ref:refs/heads/$Branch" -o none; Assert-Ok
$scope = az group show -n $group --query id -o tsv; Assert-Ok
az role assignment create --assignee-object-id $identity.principalId --assignee-principal-type ServicePrincipal `
    --role Contributor --scope $scope -o none; Assert-Ok

Write-Host "Add these as GitHub repository VARIABLES (they are IDs, not secrets):"
Write-Host "AZURE_CLIENT_ID       $($identity.clientId)"
Write-Host "AZURE_TENANT_ID       $(az account show --query tenantId -o tsv)"
Write-Host "AZURE_SUBSCRIPTION_ID $(az account show --query id -o tsv)"
