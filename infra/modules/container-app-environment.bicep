param location string
param environmentName string
param infrastructureSubnetId string
param logAnalyticsWorkspaceName string

@allowed([
  'Consumption'
  'D4'
])
param workloadProfileType string

param dedicatedProfileMinimumCount int
param dedicatedProfileMaximumCount int
param zoneRedundant bool
param tags object

resource workspace 'Microsoft.OperationalInsights/workspaces@2022-10-01' existing = {
  name: logAnalyticsWorkspaceName
}

var workloadProfiles = workloadProfileType == 'Consumption' ? [
  {
    name: 'Consumption'
    workloadProfileType: 'Consumption'
  }
] : [
  {
    name: 'dedicated'
    workloadProfileType: workloadProfileType
    minimumCount: dedicatedProfileMinimumCount
    maximumCount: dedicatedProfileMaximumCount
  }
]

resource environment 'Microsoft.App/managedEnvironments@2025-07-01' = {
  name: environmentName
  location: location
  tags: tags
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: workspace.properties.customerId
        sharedKey: workspace.listKeys().primarySharedKey
      }
    }
    publicNetworkAccess: 'Enabled'
    vnetConfiguration: {
      infrastructureSubnetId: infrastructureSubnetId
      internal: false
    }
    workloadProfiles: workloadProfiles
    zoneRedundant: zoneRedundant
  }
}

output environmentId string = environment.id
output environmentName string = environment.name
output defaultDomain string = environment.properties.defaultDomain
output staticIp string = environment.properties.staticIp
