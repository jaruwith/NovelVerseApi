param deploy bool
param deployMedia bool
param workspaceId string
param registryName string
param postgresqlServerName string
param runtimeKeyVaultName string
param migrationKeyVaultName string
param mediaStorageAccountName string

resource registry 'Microsoft.ContainerRegistry/registries@2025-04-01' existing = {
  name: registryName
}

resource postgresql 'Microsoft.DBforPostgreSQL/flexibleServers@2025-08-01' existing = {
  name: postgresqlServerName
}

resource runtimeVault 'Microsoft.KeyVault/vaults@2025-05-01' existing = {
  name: runtimeKeyVaultName
}

resource migrationVault 'Microsoft.KeyVault/vaults@2025-05-01' existing = {
  name: migrationKeyVaultName
}

resource mediaStorage 'Microsoft.Storage/storageAccounts@2025-06-01' existing = if (deployMedia) {
  name: mediaStorageAccountName
}

resource mediaFileService 'Microsoft.Storage/storageAccounts/fileServices@2025-06-01' existing = if (deployMedia) {
  parent: mediaStorage
  name: 'default'
}

resource registryDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = if (deploy) {
  name: 'novelverse-operational'
  scope: registry
  properties: {
    workspaceId: workspaceId
    logs: [
      { category: 'ContainerRegistryLoginEvents', enabled: true }
      { category: 'ContainerRegistryRepositoryEvents', enabled: true }
    ]
    metrics: [ { category: 'AllMetrics', enabled: true } ]
  }
}

resource postgresqlDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = if (deploy) {
  name: 'novelverse-operational'
  scope: postgresql
  properties: {
    workspaceId: workspaceId
    logs: [
      { category: 'PostgreSQLFlexSessions', enabled: true }
    ]
    metrics: [ { category: 'AllMetrics', enabled: true } ]
  }
}

resource runtimeVaultDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = if (deploy) {
  name: 'novelverse-operational'
  scope: runtimeVault
  properties: {
    workspaceId: workspaceId
    logs: [ { category: 'AuditEvent', enabled: true } ]
    metrics: [ { category: 'AllMetrics', enabled: true } ]
  }
}

resource migrationVaultDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = if (deploy) {
  name: 'novelverse-operational'
  scope: migrationVault
  properties: {
    workspaceId: workspaceId
    logs: [ { category: 'AuditEvent', enabled: true } ]
    metrics: [ { category: 'AllMetrics', enabled: true } ]
  }
}

resource mediaAccountDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = if (deploy && deployMedia) {
  name: 'novelverse-operational'
  scope: mediaStorage
  properties: {
    workspaceId: workspaceId
    metrics: [ { category: 'AllMetrics', enabled: true } ]
  }
}

resource mediaFileDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = if (deploy && deployMedia) {
  name: 'novelverse-operational'
  scope: mediaFileService
  properties: {
    workspaceId: workspaceId
    logs: [
      { category: 'StorageRead', enabled: true }
      { category: 'StorageWrite', enabled: true }
      { category: 'StorageDelete', enabled: true }
    ]
    metrics: [ { category: 'Transaction', enabled: true } ]
  }
}

output settingNames array = deploy ? [
  registryDiagnostics.name
  postgresqlDiagnostics.name
  runtimeVaultDiagnostics.name
  migrationVaultDiagnostics.name
  deployMedia ? mediaAccountDiagnostics.name : ''
  deployMedia ? mediaFileDiagnostics.name : ''
] : []
