param virtualNetworkId string
param postgresqlPrivateDnsZoneName string
param tags object

resource postgresqlZone 'Microsoft.Network/privateDnsZones@2024-06-01' = {
  name: postgresqlPrivateDnsZoneName
  location: 'global'
  tags: tags
  properties: {}
}

resource postgresqlVnetLink 'Microsoft.Network/privateDnsZones/virtualNetworkLinks@2024-06-01' = {
  parent: postgresqlZone
  name: 'novelverse-postgresql-vnet-link'
  location: 'global'
  tags: tags
  properties: {
    registrationEnabled: false
    resolutionPolicy: 'Default'
    virtualNetwork: {
      id: virtualNetworkId
    }
  }
}

resource keyVaultZone 'Microsoft.Network/privateDnsZones@2024-06-01' = {
  name: 'privatelink.vaultcore.azure.net'
  location: 'global'
  tags: tags
  properties: {}
}

resource keyVaultVnetLink 'Microsoft.Network/privateDnsZones/virtualNetworkLinks@2024-06-01' = {
  parent: keyVaultZone
  name: 'novelverse-key-vault-vnet-link'
  location: 'global'
  tags: tags
  properties: {
    registrationEnabled: false
    resolutionPolicy: 'Default'
    virtualNetwork: {
      id: virtualNetworkId
    }
  }
}

output postgresqlPrivateDnsZoneId string = postgresqlZone.id
output postgresqlPrivateDnsZoneName string = postgresqlZone.name
output keyVaultPrivateDnsZoneId string = keyVaultZone.id
output keyVaultPrivateDnsZoneName string = keyVaultZone.name
