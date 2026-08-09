param location string
param registryName string

@allowed([
  'Basic'
  'Standard'
  'Premium'
])
param skuName string

param enableUntaggedRetention bool
@minValue(0)
@maxValue(365)
param untaggedRetentionDays int
param tags object

var secureBaseProperties = {
  adminUserEnabled: false
  anonymousPullEnabled: false
  dataEndpointEnabled: false
  networkRuleBypassOptions: 'None'
  publicNetworkAccess: 'Enabled'
  zoneRedundancy: 'Disabled'
}

resource registry 'Microsoft.ContainerRegistry/registries@2025-04-01' = {
  name: registryName
  location: location
  tags: tags
  sku: {
    name: skuName
  }
  properties: union(secureBaseProperties, enableUntaggedRetention ? {
    policies: {
      retentionPolicy: {
        days: untaggedRetentionDays
        status: 'enabled'
      }
    }
  } : {})
}

output registryId string = registry.id
output registryName string = registry.name
output loginServer string = registry.properties.loginServer
output repositoryNames object = {
  api: 'novelverse-api'
  migration: 'novelverse-migrations'
  frontend: 'novelverse-web'
}
