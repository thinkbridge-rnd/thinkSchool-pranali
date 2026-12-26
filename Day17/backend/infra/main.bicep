// Day 17: separate Container App for the Week-1 Quotes API on Azure SQL.
// Creates its own identity and AcrPull assignment. Reuses the environment and registry.
targetScope = 'resourceGroup'

@description('azd environment name, used for tags.')
param environmentName string

@description('Existing Container Apps environment (Day 5 Piece 3).')
param containerAppsEnvironmentName string = 'thinkschool-env'

@description('Existing Azure Container Registry (Day 5 Piece 4). Confirm the name in the portal.')
param registryName string

@description('Azure SQL logical server name, without the domain suffix.')
param sqlServerName string = 'sql-quotes-day17'

@description('Azure SQL database name.')
param sqlDatabaseName string = 'QuotesDb'

@description('Image set by azd after the first deploy. Empty on the first provision.')
param quotesApiImage string = ''

@secure()
@description('JWT signing key, at least 32 bytes. From the azd environment; never committed.')
param jwtSigningKey string

@description('Optional seed user email. Seeding runs only when both seed values are set.')
param seedEmail string = ''

@secure()
@description('Optional seed user password. Stored as a Container Apps secret.')
param seedPassword string = ''

var tags = { 'azd-env-name': environmentName }
// The domain suffix comes from the cloud environment, so the template works in other clouds.
var sqlServerHost = '${sqlServerName}${environment().suffixes.sqlServerHostname}'
// Built-in role: AcrPull
var acrPullRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')
var seedEnabled = !empty(seedEmail) && !empty(seedPassword)

resource containerAppsEnv 'Microsoft.App/managedEnvironments@2024-03-01' existing = {
  name: containerAppsEnvironmentName
}

resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' existing = {
  name: registryName
}

// Day 17's own identity. Day 5's id-quotes-api is not used here.
resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-quotes-api17'
  location: resourceGroup().location
  tags: tags
}

resource acrPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, identity.id, acrPullRoleId)
  scope: registry
  properties: {
    roleDefinitionId: acrPullRoleId
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

// No password. Managed Identity authentication, using this identity's client ID.
var sqlConnectionString = 'Server=tcp:${sqlServerHost},1433;Initial Catalog=${sqlDatabaseName};Authentication=Active Directory Managed Identity;User Id=${identity.properties.clientId};Encrypt=True;TrustServerCertificate=False;Connect Timeout=30;'

resource app 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'ca-quotes-api17'
  location: resourceGroup().location
  // azd finds the app to update by this tag.
  tags: union(tags, { 'azd-service-name': 'quotes-api17' })
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${identity.id}': {} }
  }
  dependsOn: [ acrPull ]
  properties: {
    managedEnvironmentId: containerAppsEnv.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
      }
      registries: [
        {
          server: registry.properties.loginServer
          identity: identity.id
        }
      ]
      secrets: concat(
        [
          { name: 'jwt-signing-key', value: jwtSigningKey }
        ],
        seedEnabled ? [ { name: 'seed-password', value: seedPassword } ] : []
      )
    }
    template: {
      containers: [
        {
          name: 'quotes-api17'
          image: empty(quotesApiImage) ? 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest' : quotesApiImage
          resources: {
            cpu: json('0.25')
            memory: '0.5Gi'
          }
          env: concat(
            [
              { name: 'Database__Provider', value: 'SqlServer' }
              { name: 'ConnectionStrings__DefaultConnection', value: sqlConnectionString }
              { name: 'Jwt__SigningKey', secretRef: 'jwt-signing-key' }
            ],
            seedEnabled ? [
              { name: 'Seed__Email', value: seedEmail }
              { name: 'Seed__Password', secretRef: 'seed-password' }
            ] : []
          )
        }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: 1 // one replica runs the startup migrations
      }
    }
  }
}

// Names and IDs only, not secrets. Used to create the database user and to verify.
output SQL_DATABASE_USER_NAME string = identity.name
output SQL_IDENTITY_CLIENT_ID string = identity.properties.clientId
output SERVICE_QUOTES_API17_NAME string = app.name
output SERVICE_QUOTES_API17_URI string = 'https://${app.properties.configuration.ingress.fqdn}'
