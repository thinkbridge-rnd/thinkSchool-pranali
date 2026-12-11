// Day 5 Piece 4: Quotes API on Azure Container Apps, deployed with azd.
// Reuses the Piece 3 environment; creates only a registry, an identity, its AcrPull role and the app.
targetScope = 'resourceGroup'

@description('azd environment name, used for tags.')
param environmentName string

@description('Region for new resources. Same region as the resource group and the existing environment (centralindia).')
param location string = resourceGroup().location

@description('Existing Container Apps environment from Piece 3.')
param containerAppsEnvironmentName string = 'thinkschool-env'

@description('Image set by azd after the first deploy. Empty on the first provision.')
param quotesApiImage string = ''

@secure()
@description('JWT signing key, at least 32 bytes. Supplied from the azd environment, never committed.')
param jwtSigningKey string

var tags = { 'azd-env-name': environmentName }
var suffix = uniqueString(resourceGroup().id)
// Built-in role: AcrPull
var acrPullRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')

resource environment 'Microsoft.App/managedEnvironments@2024-03-01' existing = {
  name: containerAppsEnvironmentName
}

resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: 'acrquotes${suffix}'
  location: location
  tags: tags
  sku: { name: 'Basic' }
  properties: { adminUserEnabled: false }
}

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-quotes-api'
  location: location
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

resource app 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'ca-quotes-api'
  location: location
  // azd finds the app to update by this tag.
  tags: union(tags, { 'azd-service-name': 'quotes-api' })
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${identity.id}': {} }
  }
  dependsOn: [ acrPull ]
  properties: {
    managedEnvironmentId: environment.id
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
      secrets: [
        {
          name: 'jwt-signing-key'
          value: jwtSigningKey
        }
      ]
    }
    template: {
      containers: [
        {
          name: 'quotes-api'
          // Placeholder until azd deploys the real image.
          image: empty(quotesApiImage) ? 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest' : quotesApiImage
          resources: {
            cpu: json('0.25')
            memory: '0.5Gi'
          }
          env: [
            { name: 'Jwt__SigningKey', secretRef: 'jwt-signing-key' }
            // Container storage is temporary: data is reset on restart or scale to zero.
            { name: 'ConnectionStrings__DefaultConnection', value: 'Data Source=/tmp/quotes.db' }
          ]
        }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: 1 // one SQLite file per replica, so keep a single replica
      }
    }
  }
}

output AZURE_CONTAINER_REGISTRY_ENDPOINT string = registry.properties.loginServer
output AZURE_CONTAINER_REGISTRY_NAME string = registry.name
output SERVICE_QUOTES_API_NAME string = app.name
output SERVICE_QUOTES_API_URI string = 'https://${app.properties.configuration.ingress.fqdn}'
