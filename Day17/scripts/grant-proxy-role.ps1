# Gives the proxy's managed identity the Quotes.Write app role on the API. No secret is created.
#
# Run BEFORE deploy-web.ps1. First:
#   1. az login
#   2. az identity create -g thinkschool-rg -n id-quotes-proxy17 -l centralindia
#   3. Back up the app registration (az ad app show --id <API app ID>).
# You must be allowed to edit the API app registration and to assign app roles.
#
# Changes, only when needed: adds Quotes.Write to appRoles, creates the API's service principal,
# and assigns the role to the proxy identity. It never changes the token version or OAuth scopes.
# Safe to run again.
$ErrorActionPreference = 'Stop'
$apiAppId = 'd7eee0b4-7d0e-4dea-8b76-6b314b5a52a2'
$roleValue = 'Quotes.Write'
$graph = 'https://graph.microsoft.com/v1.0'

function Assert-Ok { if ($LASTEXITCODE -ne 0) { throw 'The last Azure CLI command failed.' } }

# The response goes through a file, so PowerShell's console encoding cannot damage non-English text.
function Read-Graph($url) {
    $file = [IO.Path]::GetTempFileName()
    try {
        # az is a batch file (az.cmd). The quotes stop cmd.exe from reading the parentheses in a URL.
        az rest --method get --url "`"$url`"" --output-file $file; Assert-Ok
        Get-Content $file -Raw -Encoding UTF8 | ConvertFrom-Json
    }
    finally { Remove-Item $file }
}

function Send-Graph($method, $url, $body) {
    $file = [IO.Path]::GetTempFileName()
    try {
        $json = $body | ConvertTo-Json -Depth 10
        [IO.File]::WriteAllText($file, $json, (New-Object Text.UTF8Encoding $false))
        az rest --method $method --url $url --headers 'Content-Type=application/json' --body "@$file" -o none
        Assert-Ok
    }
    finally { Remove-Item $file }
}

# ---------- Checks first: nothing is changed until all of them pass ----------
$principalId = az identity show -g thinkschool-rg -n id-quotes-proxy17 --query principalId -o tsv; Assert-Ok
$app = Read-Graph "$graph/applications(appId='$apiAppId')"

# An empty value also means version 1.
$version = $app.api.requestedAccessTokenVersion
if ($version -ne 2) {
    $shown = if ($null -eq $version) { 'empty (version 1)' } else { $version }
    throw "Stopped: requestedAccessTokenVersion is $shown, not 2. Nothing was changed. Review which clients use this API before changing it."
}

if (@($app.api.oauth2PermissionScopes) | Where-Object value -eq $roleValue) {
    throw "Stopped: an OAuth scope named $roleValue already exists. Nothing was changed."
}

$roles = @($app.appRoles)
$matching = @($roles | Where-Object value -eq $roleValue)
if ($matching.Count -gt 1) { throw "Stopped: more than one app role is named $roleValue. Nothing was changed." }
$role = $matching | Select-Object -First 1
if ($role -and (-not $role.isEnabled -or $role.allowedMemberTypes -notcontains 'Application')) {
    throw "Stopped: $roleValue exists but is disabled or not allowed for applications. Nothing was changed."
}

# ---------- Changes ----------
if (-not $role) {
    $role = [pscustomobject]@{
        id = [guid]::NewGuid().ToString(); value = $roleValue; displayName = $roleValue
        description = 'Create quotes'; isEnabled = $true; allowedMemberTypes = @('Application')
    }
    # Only appRoles is sent. The existing roles are included, because the list is replaced as a whole.
    Send-Graph patch "$graph/applications/$($app.id)" @{ appRoles = @($roles + $role) }
    Write-Host "Added app role $roleValue."
}
else { Write-Host "App role $roleValue already exists." }

$resourceId = az ad sp list --filter "appId eq '$apiAppId'" --query '[0].id' -o tsv; Assert-Ok
if (-not $resourceId) {
    $resourceId = az ad sp create --id $apiAppId --query id -o tsv; Assert-Ok
    Write-Host 'Created the service principal for the API.'
}

$assignmentsUrl = "$graph/servicePrincipals/$principalId/appRoleAssignments"
function Get-Assignment {
    @((Read-Graph $assignmentsUrl).value) |
        Where-Object { $_.appRoleId -eq $role.id -and $_.resourceId -eq $resourceId }
}

if (Get-Assignment) { Write-Host 'The role is already assigned.' }
else {
    # A new role takes a moment to appear. Each attempt checks first, so it is never assigned twice.
    for ($attempt = 1; -not (Get-Assignment); $attempt++) {
        Start-Sleep -Seconds 15
        try {
            Send-Graph post $assignmentsUrl @{
                principalId = $principalId; resourceId = $resourceId; appRoleId = $role.id
            }
            break
        }
        catch { if ($attempt -ge 6) { throw } }
    }
    Write-Host 'Assigned the role.'
}

# ---------- Result ----------
$assigned = @(Get-Assignment)
Write-Host "Quotes.Write appRoleId: $($role.id)"
Write-Host "Matching assignments on the proxy identity: $($assigned.Count) (expected 1)"
Write-Host "requestedAccessTokenVersion: $version (unchanged)"
