param location string
param workspaceName string
param workspaceSku string
param retentionInDays int
param tags object

var baseProperties = {
  features: {
    enableLogAccessUsingOnlyResourcePermissions: true
  }
  publicNetworkAccessForIngestion: 'Enabled'
  publicNetworkAccessForQuery: 'Enabled'
  sku: {
    name: workspaceSku
  }
}

resource workspace 'Microsoft.OperationalInsights/workspaces@2022-10-01' = {
  name: workspaceName
  location: location
  tags: tags
  properties: union(baseProperties, retentionInDays > 0 ? {
    retentionInDays: retentionInDays
  } : {})
}

output workspaceId string = workspace.id
output workspaceName string = workspace.name
