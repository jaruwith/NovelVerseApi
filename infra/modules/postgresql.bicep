param location string
param serverName string
param databaseName string
param administratorLogin string

@secure()
param administratorLoginPassword string

param delegatedSubnetId string
param privateDnsZoneId string

@allowed([
  'Burstable'
  'GeneralPurpose'
  'MemoryOptimized'
])
param skuTier string

param skuName string

@minValue(32)
param storageSizeGB int

@minValue(7)
@maxValue(35)
param backupRetentionDays int

param geoRedundantBackup bool

@allowed([
  'Disabled'
  'SameZone'
  'ZoneRedundant'
])
param highAvailabilityMode string

param availabilityZone string
param standbyAvailabilityZone string
param useCustomMaintenanceWindow bool

@minValue(0)
@maxValue(6)
param maintenanceDayOfWeek int

@minValue(0)
@maxValue(23)
param maintenanceStartHour int

@minValue(0)
@maxValue(59)
param maintenanceStartMinute int

param tags object

var availabilityProperties = empty(availabilityZone) ? {} : {
  availabilityZone: availabilityZone
}
var highAvailabilityProperties = highAvailabilityMode == 'Disabled' ? {
  mode: 'Disabled'
} : union({
  mode: highAvailabilityMode
}, empty(standbyAvailabilityZone) ? {} : {
  standbyAvailabilityZone: standbyAvailabilityZone
})
var maintenanceProperties = useCustomMaintenanceWindow ? {
  customWindow: 'Enabled'
  dayOfWeek: maintenanceDayOfWeek
  startHour: maintenanceStartHour
  startMinute: maintenanceStartMinute
} : {
  customWindow: 'Disabled'
}

resource server 'Microsoft.DBforPostgreSQL/flexibleServers@2025-08-01' = {
  name: serverName
  location: location
  tags: tags
  sku: {
    name: skuName
    tier: skuTier
  }
  properties: union({
    administratorLogin: administratorLogin
    administratorLoginPassword: administratorLoginPassword
    authConfig: {
      activeDirectoryAuth: 'Disabled'
      passwordAuth: 'Enabled'
    }
    backup: {
      backupRetentionDays: backupRetentionDays
      geoRedundantBackup: geoRedundantBackup ? 'Enabled' : 'Disabled'
    }
    createMode: 'Default'
    highAvailability: highAvailabilityProperties
    maintenanceWindow: maintenanceProperties
    network: {
      delegatedSubnetResourceId: delegatedSubnetId
      privateDnsZoneArmResourceId: privateDnsZoneId
      publicNetworkAccess: 'Disabled'
    }
    storage: {
      autoGrow: 'Enabled'
      storageSizeGB: storageSizeGB
      type: 'Premium_LRS'
    }
    version: '16'
  }, availabilityProperties)
}

resource requireSecureTransport 'Microsoft.DBforPostgreSQL/flexibleServers/configurations@2025-08-01' = {
  parent: server
  name: 'require_secure_transport'
  properties: {
    source: 'user-override'
    value: 'on'
  }
}

resource database 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2025-08-01' = {
  parent: server
  name: databaseName
  properties: {
    charset: 'UTF8'
    collation: 'en_US.utf8'
  }
}

output serverId string = server.id
output serverName string = server.name
output fullyQualifiedDomainName string = server.properties.fullyQualifiedDomainName
output databaseId string = database.id
output databaseName string = database.name
output publicNetworkAccess string = server.properties.network.publicNetworkAccess
