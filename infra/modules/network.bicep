param location string
param virtualNetworkName string
param virtualNetworkAddressPrefix string
param acaSubnetName string
param acaInfrastructureSubnetPrefix string
param dataSubnetName string
param dataSubnetPrefix string
param privateEndpointSubnetName string
param privateEndpointSubnetPrefix string
param tags object

resource virtualNetwork 'Microsoft.Network/virtualNetworks@2024-05-01' = {
  name: virtualNetworkName
  location: location
  tags: tags
  properties: {
    addressSpace: {
      addressPrefixes: [
        virtualNetworkAddressPrefix
      ]
    }
  }
}

resource acaInfrastructureSubnet 'Microsoft.Network/virtualNetworks/subnets@2024-05-01' = {
  parent: virtualNetwork
  name: acaSubnetName
  properties: {
    addressPrefix: acaInfrastructureSubnetPrefix
    delegations: [
      {
        name: 'aca-environment-delegation'
        properties: {
          serviceName: 'Microsoft.App/environments'
        }
      }
    ]
  }
}

resource dataSubnet 'Microsoft.Network/virtualNetworks/subnets@2024-05-01' = {
  parent: virtualNetwork
  name: dataSubnetName
  properties: {
    addressPrefix: dataSubnetPrefix
    delegations: [
      {
        name: 'postgresql-flexible-server-delegation'
        properties: {
          serviceName: 'Microsoft.DBforPostgreSQL/flexibleServers'
        }
      }
    ]
  }
}

resource privateEndpointSubnet 'Microsoft.Network/virtualNetworks/subnets@2024-05-01' = {
  parent: virtualNetwork
  name: privateEndpointSubnetName
  properties: {
    addressPrefix: privateEndpointSubnetPrefix
    privateEndpointNetworkPolicies: 'Disabled'
  }
}

output virtualNetworkId string = virtualNetwork.id
output acaInfrastructureSubnetId string = acaInfrastructureSubnet.id
output dataSubnetId string = dataSubnet.id
output privateEndpointSubnetId string = privateEndpointSubnet.id
