param deploy bool
param location string
param storageAccountName string
param fileShareName string
param shareQuotaGiB int
param environmentName string
param environmentStorageName string
param virtualNetworkId string
param privateEndpointSubnetId string
param privateEndpointName string
param tags object

resource storage 'Microsoft.Storage/storageAccounts@2025-06-01' = if (deploy) {
  name: storageAccountName
  location: location
  tags: tags
  kind: 'StorageV2'
  sku: { name: 'Standard_LRS' }
  properties: {
    allowBlobPublicAccess: false
    allowCrossTenantReplication: false
    allowSharedKeyAccess: true
    defaultToOAuthAuthentication: true
    encryption: {
      keySource: 'Microsoft.Storage'
      services: {
        blob: {
          enabled: true
          keyType: 'Account'
        }
        file: {
          enabled: true
          keyType: 'Account'
        }
      }
    }
    minimumTlsVersion: 'TLS1_2'
    networkAcls: {
      bypass: 'None'
      defaultAction: 'Deny'
    }
    publicNetworkAccess: 'Disabled'
    supportsHttpsTrafficOnly: true
  }
}

resource fileService 'Microsoft.Storage/storageAccounts/fileServices@2025-06-01' = if (deploy) {
  parent: storage
  name: 'default'
  properties: {
    protocolSettings: {
      smb: {
        channelEncryption: 'AES-256-GCM;AES-128-GCM;AES-128-CCM'
        versions: 'SMB3.0;SMB3.1.1'
      }
    }
  }
}

resource share 'Microsoft.Storage/storageAccounts/fileServices/shares@2025-06-01' = if (deploy) {
  parent: fileService
  name: fileShareName
  properties: {
    accessTier: 'TransactionOptimized'
    enabledProtocols: 'SMB'
    shareQuota: shareQuotaGiB
  }
}

resource filePrivateDnsZone 'Microsoft.Network/privateDnsZones@2024-06-01' = if (deploy) {
  name: 'privatelink.file.${az.environment().suffixes.storage}'
  location: 'global'
  tags: tags
  properties: {}
}

resource filePrivateDnsLink 'Microsoft.Network/privateDnsZones/virtualNetworkLinks@2024-06-01' = if (deploy) {
  parent: filePrivateDnsZone
  name: 'novelverse-media-files-vnet-link'
  location: 'global'
  tags: tags
  properties: {
    registrationEnabled: false
    resolutionPolicy: 'Default'
    virtualNetwork: { id: virtualNetworkId }
  }
}

resource privateEndpoint 'Microsoft.Network/privateEndpoints@2024-05-01' = if (deploy) {
  name: privateEndpointName
  location: location
  tags: tags
  properties: {
    privateLinkServiceConnections: [
      {
        name: '${privateEndpointName}-connection'
        properties: {
          groupIds: [ 'file' ]
          privateLinkServiceId: storage.id
        }
      }
    ]
    subnet: { id: privateEndpointSubnetId }
  }
}

resource privateDnsZoneGroup 'Microsoft.Network/privateEndpoints/privateDnsZoneGroups@2024-05-01' = if (deploy) {
  parent: privateEndpoint
  name: 'default'
  properties: {
    privateDnsZoneConfigs: [
      {
        name: 'azure-files'
        properties: { privateDnsZoneId: filePrivateDnsZone.id }
      }
    ]
  }
}

resource environment 'Microsoft.App/managedEnvironments@2026-01-01' existing = {
  name: environmentName
}

resource environmentStorage 'Microsoft.App/managedEnvironments/storages@2026-01-01' = if (deploy) {
  parent: environment
  name: environmentStorageName
  dependsOn: [
    privateDnsZoneGroup
  ]
  properties: {
    azureFile: {
      accessMode: 'ReadWrite'
      accountKey: storage!.listKeys().keys[0].value
      accountName: storage.name
      shareName: share.name
    }
  }
}

output storageAccountId string = deploy ? storage.id : ''
output storageAccountName string = storageAccountName
output fileShareName string = fileShareName
output environmentStorageName string = environmentStorageName
output privateEndpointId string = deploy ? privateEndpoint.id : ''
output publicNetworkAccess string = 'Disabled'
output accountKeyExposed bool = false
