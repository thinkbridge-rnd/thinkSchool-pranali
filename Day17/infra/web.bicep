// Day 17 web tier: proxy Container App (managed identity) and a Free Static Web App.
targetScope = 'resourceGroup'

param registryName string = 'acrquotesdm2k3v5dqmfv4'
param containerAppsEnvironmentName string = 'thinkschool-env'
param apiAppName string = 'ca-quotes-api17'
@description('Application ID URI of the API app registration, plus /.default. Not a secret.')
param apiScope string = 'api://d7eee0b4-7d0e-4dea-8b76-6b314b5a52a2/.default'
param proxyImage string
@description('Static Web Apps is offered in a few regions only.')
param staticWebAppLocation string = 'eastasia'
@description('Optional custom domain of the site, without https://. Allowed to call the proxy.')
param customDomain string = ''

var location = resourceGroup().location
var acrPullRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')

resource containerAppsEnv 'Microsoft.App/managedEnvironments@2024-03-01' existing = {
  name: containerAppsEnvironmentName
}
resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' existing = {
  name: registryName
}
resource api 'Microsoft.App/containerApps@2024-03-01' existing = {
  name: apiAppName
}

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-quotes-proxy17'
  location: location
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

resource site 'Microsoft.Web/staticSites@2023-12-01' = {
  name: 'swa-quotes-day17'
  location: staticWebAppLocation
  sku: { name: 'Free', tier: 'Free' }
  properties: {}
}

resource proxy 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'ca-quotes-proxy17'
  location: location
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
      ingress: { external: true, targetPort: 8080 }
      registries: [ { server: registry.properties.loginServer, identity: identity.id } ]
    }
    template: {
      containers: [
        {
          name: 'quotes-proxy17'
          image: proxyImage
          resources: { cpu: json('0.25'), memory: '0.5Gi' }
          env: concat([
            { name: 'QuotesApi__BaseUrl', value: 'https://${api.properties.configuration.ingress.fqdn}' }
            { name: 'QuotesApi__Scope', value: apiScope }
            { name: 'ManagedIdentity__ClientId', value: identity.properties.clientId }
            { name: 'Cors__AllowedOrigins__0', value: 'https://${site.properties.defaultHostname}' }
          ], empty(customDomain) ? [] : [ { name: 'Cors__AllowedOrigins__1', value: 'https://${customDomain}' } ])
        }
      ]
      scale: { minReplicas: 0, maxReplicas: 1 }
    }
  }
}

output siteUrl string = 'https://${site.properties.defaultHostname}'
output proxyUrl string = 'https://${proxy.properties.configuration.ingress.fqdn}'
output proxyPrincipalId string = identity.properties.principalId
