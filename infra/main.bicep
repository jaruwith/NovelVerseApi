targetScope = 'resourceGroup'

@description('Lowercase application identifier used in resource names and tags.')
@minLength(2)
@maxLength(20)
param applicationName string = 'novelverse'

@description('Deployment environment code. Production is deliberately outside Deployment C1.')
@allowed([
  'dev'
  'beta'
])
param environmentCode string

@description('Short lowercase alphanumeric suffix that makes globally scoped names unique without embedding a commit SHA.')
@minLength(3)
@maxLength(10)
param resourceSuffix string

@description('Approved Azure region. C1 examples intentionally use a non-deployable placeholder.')
@minLength(2)
param location string

@description('Optional coordinated release label for resource tags. This never selects an image.')
param coordinatedRelease string = ''

@description('Optional non-secret tags supplied by the deployment owner.')
param additionalTags object = {}

@description('Address space for the environment virtual network.')
param virtualNetworkAddressPrefix string

@description('Dedicated ACA infrastructure subnet CIDR. Workload-profile environments require at least /27.')
param acaInfrastructureSubnetPrefix string

@description('Reserved PostgreSQL Flexible Server delegated subnet CIDR for Deployment C2.')
param dataSubnetPrefix string

@description('Reserved private-endpoint subnet CIDR for later approved private endpoints.')
param privateEndpointSubnetPrefix string

@description('ACR SKU. Standard is the C1 Beta default; Premium is required before using ACR Private Link or geo-replication.')
@allowed([
  'Basic'
  'Standard'
  'Premium'
])
param acrSku string = 'Standard'

@description('Enable Premium-only automatic deletion of untagged manifests. Disabled by default because digest promotion requires an approved retention policy.')
param enableAcrUntaggedRetention bool = false

@description('Approved untagged-manifest retention period. Zero means policy not approved/configured.')
@minValue(0)
@maxValue(365)
param acrUntaggedRetentionDays int = 0

@description('ACA workload profile used by future apps. Consumption is the minimum Beta foundation.')
@allowed([
  'Consumption'
  'D4'
])
param acaWorkloadProfileType string = 'Consumption'

@description('Minimum nodes for a dedicated workload profile. Ignored for Consumption.')
@minValue(0)
@maxValue(20)
param dedicatedProfileMinimumCount int = 0

@description('Maximum nodes for a dedicated workload profile. Ignored for Consumption.')
@minValue(0)
@maxValue(20)
param dedicatedProfileMaximumCount int = 0

@description('Enable ACA environment zone redundancy only after regional support and cost/availability approval.')
param zoneRedundant bool = false

@description('Log Analytics workspace SKU used for ACA platform logs.')
@allowed([
  'PerGB2018'
])
param logAnalyticsSku string = 'PerGB2018'

@description('Approved Log Analytics retention period. Zero leaves the service default and records that policy is pending.')
@minValue(0)
@maxValue(730)
param logAnalyticsRetentionInDays int = 0

@description('Optional future public hostname. Empty until DNS ownership is approved.')
param customDomainName string = ''

@description('Future ACA automatic-certificate intent. C1 never provisions a domain or certificate.')
param useAutomaticCertificate bool = false

@description('PostgreSQL Flexible Server administrator login used only by the bootstrap authority.')
@minLength(1)
@maxLength(63)
param postgresqlAdministratorLogin string

@secure()
@description('PostgreSQL bootstrap administrator password supplied only at deployment time. Never store it in parameter files.')
param postgresqlAdministratorPassword string

@description('NovelVerse database name.')
@minLength(1)
@maxLength(63)
param postgresqlDatabaseName string = 'novelverse'

@description('Logical PostgreSQL runtime role created by the separately controlled bootstrap SQL.')
@minLength(1)
@maxLength(63)
param postgresqlRuntimeRoleName string = 'novelverse_runtime'

@description('Logical PostgreSQL schema-owner role created by the separately controlled bootstrap SQL.')
@minLength(1)
@maxLength(63)
param postgresqlMigrationRoleName string = 'novelverse_migration'

@allowed([
  'Burstable'
  'GeneralPurpose'
  'MemoryOptimized'
])
param postgresqlSkuTier string = 'Burstable'

@description('Azure PostgreSQL SKU name. Development and Beta examples use conservative, overrideable values.')
param postgresqlSkuName string = 'Standard_B1ms'

@minValue(32)
param postgresqlStorageSizeGB int = 32

@minValue(7)
@maxValue(35)
param postgresqlBackupRetentionDays int = 7

param postgresqlGeoRedundantBackup bool = false

@allowed([
  'Disabled'
  'SameZone'
  'ZoneRedundant'
])
param postgresqlHighAvailabilityMode string = 'Disabled'

@description('Optional availability zone. Empty delegates placement to Azure.')
param postgresqlAvailabilityZone string = ''

@description('Optional standby zone when high availability is enabled.')
param postgresqlStandbyAvailabilityZone string = ''

param postgresqlUseCustomMaintenanceWindow bool = false

@minValue(0)
@maxValue(6)
param postgresqlMaintenanceDayOfWeek int = 0

@minValue(0)
@maxValue(23)
param postgresqlMaintenanceStartHour int = 0

@minValue(0)
@maxValue(59)
param postgresqlMaintenanceStartMinute int = 0

@description('Enable Key Vault purge protection only after the environment lifecycle policy is approved. Soft delete remains enabled by Azure.')
param enableKeyVaultPurgeProtection bool = false

@description('Stable Key Vault secret name for the runtime database connection string.')
@minLength(3)
@maxLength(127)
param runtimeDatabaseConnectionSecretName string = 'database-runtime-connection'

@description('Stable Key Vault secret name for the migration database connection string.')
@minLength(3)
@maxLength(127)
param migrationDatabaseConnectionSecretName string = 'database-migration-connection'

@description('Stable Key Vault secret name for the active symmetric JWT signing key.')
@minLength(3)
@maxLength(127)
param jwtSigningKeySecretName string = 'jwt-signing-key'

@description('Stable Key Vault secret name for the active Notifications cursor HMAC value.')
@minLength(3)
@maxLength(127)
param cursorCurrentKeySecretName string = 'notifications-cursor-current'

@description('Stable Key Vault secret name for the previous Notifications cursor HMAC value.')
@minLength(3)
@maxLength(127)
param cursorPreviousKeySecretName string = 'notifications-cursor-previous'

@description('Non-secret identifier paired with the current cursor key value.')
@minLength(1)
@maxLength(32)
param cursorCurrentKeyId string

@description('Non-secret previous cursor key identifier. Empty outside an active rotation overlap.')
@maxLength(32)
param cursorPreviousKeyId string = ''

@description('Maximum Npgsql pool size encoded into the future runtime connection secret by its provisioning authority.')
@minValue(1)
@maxValue(100)
param runtimeDatabaseMaxPoolSize int = 20

@description('Maximum Npgsql pool size encoded into the future migration connection secret by its provisioning authority.')
@minValue(1)
@maxValue(20)
param migrationDatabaseMaxPoolSize int = 5

@description('Provision the manual migration job only after its image and referenced Key Vault secrets exist.')
param deployMigrationJob bool = false

@description('Exact migration image digest. Deployment is rejected unless this is sha256 plus 64 hexadecimal characters.')
@minLength(71)
@maxLength(71)
param migrationImageDigest string

@minValue(1)
@maxValue(600)
param migrationLockTimeoutSeconds int = 60

@minValue(60)
@maxValue(7200)
param migrationReplicaTimeoutSeconds int = 1800

@description('Create C3 application/storage/routing resources only after cloud binding, images, secrets, and migration evidence are approved.')
param deployApplicationPlatform bool = false

@description('Explicit orchestration gate proving the version-aligned migration job completed successfully. Bicep does not execute migrations.')
param migrationGateApproved bool = false

@description('Explicit orchestration gate proving the new API revision is healthy before the Frontend revision and same-origin route advance.')
param apiReadinessGateApproved bool = false

@description('Exact API image digest. The deployed reference is composed with the environment ACR login and canonical API repository.')
@minLength(71)
@maxLength(71)
param apiImageDigest string

@description('Exact Frontend image digest. The deployed reference is composed with the environment ACR login and canonical web repository.')
@minLength(71)
@maxLength(71)
param frontendImageDigest string

@description('Enable the Frontend app public HTTPS endpoint. The API app remains internal and is exposed only through the environment route.')
param enableExternalIngress bool = true

@allowed([
  'Development'
  'Production'
])
param apiRuntimeEnvironment string

@allowed([
  '0.25'
  '0.5'
  '0.75'
  '1.0'
  '1.25'
  '1.5'
  '1.75'
  '2.0'
])
param apiCpu string = '0.5'

param apiMemory string = '1Gi'

@allowed([ 1 ])
param apiMinReplicas int = 1

@allowed([ 1 ])
param apiMaxReplicas int = 1

@allowed([
  '0.25'
  '0.5'
  '0.75'
  '1.0'
])
param frontendCpu string = '0.5'

param frontendMemory string = '1Gi'

@minValue(1)
@maxValue(3)
param frontendMinReplicas int = 1

@minValue(1)
@maxValue(3)
param frontendMaxReplicas int = 2

@description('Exact cross-origin local-development origin. Empty when only same-origin browser traffic is supported.')
param allowedLocalDevelopmentOrigin string = ''

param jwtIssuer string = 'NovelVerse.Api'
param jwtAudience string = 'NovelVerse.Client'
@minValue(1)
param jwtAccessTokenMinutes int = 15
@minValue(1)
param jwtRefreshTokenDays int = 30

@description('Existing ACA environment certificate resource ID for the optional custom route domain. Empty does not provision or bind a certificate.')
param customDomainCertificateResourceId string = ''

@description('Durable media storage account name. Example names are non-binding and globally unique only after an approved suffix is supplied.')
@minLength(3)
@maxLength(24)
param mediaStorageAccountName string

@minLength(3)
@maxLength(63)
param mediaFileShareName string = 'media'

@minValue(1)
@maxValue(102400)
param mediaFileShareQuotaGiB int = 100

@description('Absolute path backed by the Azure Files mount in the API container.')
param mediaMountPath string = '/var/lib/novelverse/media'

@description('Create the workspace-based Application Insights, workbook, and bounded diagnostic settings. False remains non-deploying.')
param deployObservability bool = false

@description('Create Beta operational alert rules. Requires an explicitly approved existing action group resource ID.')
param deployAlerts bool = false

@description('Existing owned action group resource ID. Empty is valid only while deployAlerts is false.')
param alertActionGroupResourceId string = ''

@description('Stable runtime Key Vault secret name containing the Application Insights connection string. The value is provisioned out of band and never output by this template.')
@minLength(3)
@maxLength(127)
param applicationInsightsConnectionSecretName string = 'application-insights-connection'

@description('Beta trace sampling ratio supplied to the API. Metrics are not sampled.')
@allowed([
  '0.05'
  '0.1'
  '0.25'
])
param observabilitySamplingRatio string = '0.1'

@description('Beta default minimum request volume before the percentage-based 5xx alert can fire.')
@minValue(10)
@maxValue(1000)
param betaAlertMinimumRequestCount int = 20

@description('Beta default 5xx percentage. This is an operational starting point, not a Production SLO.')
@minValue(1)
@maxValue(100)
param betaAlert5xxPercentage int = 10

@description('Beta default Notifications oldest-pending threshold in seconds. This is not a Production SLO.')
@minValue(60)
@maxValue(86400)
param betaAlertWorkerBacklogAgeSeconds int = 900

var baseName = '${applicationName}-${environmentCode}-${resourceSuffix}'
var commonTags = union(additionalTags, {
  application: applicationName
  environment: environmentCode
  'managed-by': 'bicep'
  project: 'NovelVerse'
}, empty(coordinatedRelease) ? {} : {
  'coordinated-release': coordinatedRelease
})

var virtualNetworkName = take('${baseName}-vnet', 64)
var acaSubnetName = 'snet-aca-infrastructure'
var dataSubnetName = 'snet-postgresql'
var privateEndpointSubnetName = 'snet-private-endpoints'
var registryName = take(replace('${applicationName}${environmentCode}${resourceSuffix}acr', '-', ''), 50)
var logAnalyticsWorkspaceName = take('${baseName}-logs', 63)
var containerAppsEnvironmentName = take('${baseName}-aca', 60)
var postgresqlServerName = take('${applicationName}-${environmentCode}-${resourceSuffix}-pg', 63)
var postgresqlPrivateDnsZoneName = '${baseName}.postgres.database.azure.com'
var runtimeKeyVaultName = '${take(replace(applicationName, '-', ''), 7)}${environmentCode}${resourceSuffix}rkv'
var migrationKeyVaultName = '${take(replace(applicationName, '-', ''), 7)}${environmentCode}${resourceSuffix}mkv'
var runtimeKeyVaultPrivateEndpointName = take('${baseName}-runtime-kv-pe', 80)
var migrationKeyVaultPrivateEndpointName = take('${baseName}-migration-kv-pe', 80)
var apiIdentityName = take('${baseName}-api-id', 128)
var migrationIdentityName = take('${baseName}-migration-id', 128)
var frontendIdentityName = take('${baseName}-web-pull-id', 128)
var migrationJobName = '${take(applicationName, 5)}-${environmentCode}-${resourceSuffix}-mig'
var apiAppName = take('${baseName}-api', 32)
var frontendAppName = take('${baseName}-web', 32)
var routeConfigName = take('r${replace('${applicationName}${environmentCode}${resourceSuffix}route', '-', '')}', 63)
var routeConfigDefaultHost = '${routeConfigName}.${containerAppsEnvironment.outputs.defaultDomain}'
var mediaEnvironmentStorageName = 'durable-media'
var mediaPrivateEndpointName = take('${baseName}-media-file-pe', 80)
var applicationInsightsName = take('${baseName}-appi', 260)
var workbookName = guid(resourceGroup().id, baseName, 'operations-workbook')
var deployApiC3 = deployApplicationPlatform && migrationGateApproved
var deployFrontendC3 = deployApiC3 && apiReadinessGateApproved
var validatedAlertActionGroupResourceId = (!deployAlerts || !empty(alertActionGroupResourceId)) ? alertActionGroupResourceId : fail('deployAlerts requires an explicitly approved alertActionGroupResourceId.')
var validatedDeployAlerts = (!deployAlerts || deployObservability) ? deployAlerts : fail('deployAlerts requires deployObservability.')
var validatedUseAutomaticCertificate = !useAutomaticCertificate ? false : fail('Deployment C does not provision automatic certificates; supply an approved existing certificate resource ID.')
var validatedCustomDomainCertificateResourceId = empty(customDomainName) == empty(customDomainCertificateResourceId) ? customDomainCertificateResourceId : fail('customDomainName and customDomainCertificateResourceId must be supplied together.')

var migrationDigestWithoutPrefix = replace(migrationImageDigest, 'sha256:', '')
var migrationDigestWithoutDigits = replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(migrationDigestWithoutPrefix, '0', ''), '1', ''), '2', ''), '3', ''), '4', ''), '5', ''), '6', ''), '7', ''), '8', ''), '9', '')
var migrationDigestNonHex = replace(replace(replace(replace(replace(replace(migrationDigestWithoutDigits, 'a', ''), 'b', ''), 'c', ''), 'd', ''), 'e', ''), 'f', '')
var migrationDigestValid = substring(migrationImageDigest, 0, 7) == 'sha256:' && empty(migrationDigestNonHex)
var validatedMigrationImageDigest = (!deployMigrationJob || migrationDigestValid) ? migrationImageDigest : fail('migrationImageDigest must be sha256: followed by exactly 64 lowercase hexadecimal characters.')

var apiDigestWithoutPrefix = replace(apiImageDigest, 'sha256:', '')
var apiDigestWithoutDigits = replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(apiDigestWithoutPrefix, '0', ''), '1', ''), '2', ''), '3', ''), '4', ''), '5', ''), '6', ''), '7', ''), '8', ''), '9', '')
var apiDigestNonHex = replace(replace(replace(replace(replace(replace(apiDigestWithoutDigits, 'a', ''), 'b', ''), 'c', ''), 'd', ''), 'e', ''), 'f', '')
var apiDigestValid = substring(apiImageDigest, 0, 7) == 'sha256:' && empty(apiDigestNonHex)
var validatedApiImageDigest = (!deployApiC3 || apiDigestValid) ? apiImageDigest : fail('apiImageDigest must be sha256: followed by exactly 64 lowercase hexadecimal characters.')

var frontendDigestWithoutPrefix = replace(frontendImageDigest, 'sha256:', '')
var frontendDigestWithoutDigits = replace(replace(replace(replace(replace(replace(replace(replace(replace(replace(frontendDigestWithoutPrefix, '0', ''), '1', ''), '2', ''), '3', ''), '4', ''), '5', ''), '6', ''), '7', ''), '8', ''), '9', '')
var frontendDigestNonHex = replace(replace(replace(replace(replace(replace(frontendDigestWithoutDigits, 'a', ''), 'b', ''), 'c', ''), 'd', ''), 'e', ''), 'f', '')
var frontendDigestValid = substring(frontendImageDigest, 0, 7) == 'sha256:' && empty(frontendDigestNonHex)
var validatedFrontendImageDigest = (!deployFrontendC3 || frontendDigestValid) ? frontendImageDigest : fail('frontendImageDigest must be sha256: followed by exactly 64 lowercase hexadecimal characters.')

module network 'modules/network.bicep' = {
  name: 'network-foundation'
  params: {
    location: location
    virtualNetworkName: virtualNetworkName
    virtualNetworkAddressPrefix: virtualNetworkAddressPrefix
    acaSubnetName: acaSubnetName
    acaInfrastructureSubnetPrefix: acaInfrastructureSubnetPrefix
    dataSubnetName: dataSubnetName
    dataSubnetPrefix: dataSubnetPrefix
    privateEndpointSubnetName: privateEndpointSubnetName
    privateEndpointSubnetPrefix: privateEndpointSubnetPrefix
    tags: union(commonTags, { component: 'network' })
  }
}

module logging 'modules/logging.bicep' = {
  name: 'logging-foundation'
  params: {
    location: location
    workspaceName: logAnalyticsWorkspaceName
    workspaceSku: logAnalyticsSku
    retentionInDays: logAnalyticsRetentionInDays
    tags: union(commonTags, { component: 'platform-logging' })
  }
}

module registry 'modules/acr.bicep' = {
  name: 'registry-foundation'
  params: {
    location: location
    registryName: registryName
    skuName: acrSku
    enableUntaggedRetention: enableAcrUntaggedRetention
    untaggedRetentionDays: acrUntaggedRetentionDays
    tags: union(commonTags, { component: 'container-registry' })
  }
}

module containerAppsEnvironment 'modules/container-app-environment.bicep' = {
  name: 'container-apps-environment-foundation'
  params: {
    location: location
    environmentName: containerAppsEnvironmentName
    infrastructureSubnetId: network.outputs.acaInfrastructureSubnetId
    logAnalyticsWorkspaceName: logging.outputs.workspaceName
    workloadProfileType: acaWorkloadProfileType
    dedicatedProfileMinimumCount: dedicatedProfileMinimumCount
    dedicatedProfileMaximumCount: dedicatedProfileMaximumCount
    zoneRedundant: zoneRedundant
    tags: union(commonTags, { component: 'container-apps-environment' })
  }
}

module observability 'modules/observability.bicep' = {
  name: 'observability-foundation'
  params: {
    deploy: deployObservability
    deployAlerts: validatedDeployAlerts
    location: location
    applicationInsightsName: applicationInsightsName
    workbookName: workbookName
    workspaceId: logging.outputs.workspaceId
    actionGroupResourceId: validatedAlertActionGroupResourceId
    minimumRequestCount: betaAlertMinimumRequestCount
    fiveXxPercentage: betaAlert5xxPercentage
    workerBacklogAgeSeconds: betaAlertWorkerBacklogAgeSeconds
    apiAppName: apiAppName
    frontendAppName: frontendAppName
    mediaStorageAccountName: mediaStorageAccountName
    tags: union(commonTags, { component: 'observability' })
  }
}

module privateDns 'modules/private-dns.bicep' = {
  name: 'private-dns-foundation'
  params: {
    virtualNetworkId: network.outputs.virtualNetworkId
    postgresqlPrivateDnsZoneName: postgresqlPrivateDnsZoneName
    tags: union(commonTags, { component: 'private-dns' })
  }
}

module postgresql 'modules/postgresql.bicep' = {
  name: 'postgresql-foundation'
  params: {
    location: location
    serverName: postgresqlServerName
    databaseName: postgresqlDatabaseName
    administratorLogin: postgresqlAdministratorLogin
    administratorLoginPassword: postgresqlAdministratorPassword
    delegatedSubnetId: network.outputs.dataSubnetId
    privateDnsZoneId: privateDns.outputs.postgresqlPrivateDnsZoneId
    skuTier: postgresqlSkuTier
    skuName: postgresqlSkuName
    storageSizeGB: postgresqlStorageSizeGB
    backupRetentionDays: postgresqlBackupRetentionDays
    geoRedundantBackup: postgresqlGeoRedundantBackup
    highAvailabilityMode: postgresqlHighAvailabilityMode
    availabilityZone: postgresqlAvailabilityZone
    standbyAvailabilityZone: postgresqlStandbyAvailabilityZone
    useCustomMaintenanceWindow: postgresqlUseCustomMaintenanceWindow
    maintenanceDayOfWeek: postgresqlMaintenanceDayOfWeek
    maintenanceStartHour: postgresqlMaintenanceStartHour
    maintenanceStartMinute: postgresqlMaintenanceStartMinute
    tags: union(commonTags, { component: 'postgresql' })
  }
}

module runtimeKeyVault 'modules/key-vault.bicep' = {
  name: 'runtime-key-vault-foundation'
  params: {
    location: location
    vaultName: runtimeKeyVaultName
    privateEndpointName: runtimeKeyVaultPrivateEndpointName
    privateEndpointSubnetId: network.outputs.privateEndpointSubnetId
    privateDnsZoneId: privateDns.outputs.keyVaultPrivateDnsZoneId
    enablePurgeProtection: enableKeyVaultPurgeProtection
    tags: union(commonTags, { component: 'runtime-secrets' })
  }
}

module migrationKeyVault 'modules/key-vault.bicep' = {
  name: 'migration-key-vault-foundation'
  params: {
    location: location
    vaultName: migrationKeyVaultName
    privateEndpointName: migrationKeyVaultPrivateEndpointName
    privateEndpointSubnetId: network.outputs.privateEndpointSubnetId
    privateDnsZoneId: privateDns.outputs.keyVaultPrivateDnsZoneId
    enablePurgeProtection: enableKeyVaultPurgeProtection
    tags: union(commonTags, { component: 'migration-secrets' })
  }
}

module identities 'modules/workload-identities.bicep' = {
  name: 'workload-identities-and-rbac'
  params: {
    location: location
    apiIdentityName: apiIdentityName
    migrationIdentityName: migrationIdentityName
    frontendIdentityName: frontendIdentityName
    registryName: registry.outputs.registryName
    runtimeKeyVaultName: runtimeKeyVault.outputs.vaultName
    migrationKeyVaultName: migrationKeyVault.outputs.vaultName
    tags: commonTags
  }
}

module migrationJob 'modules/migration-job.bicep' = {
  name: 'migration-job-foundation'
  params: {
    deploy: deployMigrationJob
    location: location
    jobName: migrationJobName
    environmentId: containerAppsEnvironment.outputs.environmentId
    workloadProfileName: acaWorkloadProfileType
    registryLoginServer: registry.outputs.loginServer
    migrationRepository: registry.outputs.repositoryNames.migration
    migrationImageDigest: validatedMigrationImageDigest
    migrationIdentityId: identities.outputs.migrationIdentity.id
    keyVaultUri: migrationKeyVault.outputs.vaultUri
    migrationConnectionSecretName: migrationDatabaseConnectionSecretName
    expectedDatabaseName: postgresql.outputs.databaseName
    lockTimeoutSeconds: migrationLockTimeoutSeconds
    replicaTimeoutSeconds: migrationReplicaTimeoutSeconds
    coordinatedRelease: coordinatedRelease
    tags: union(commonTags, { component: 'database-migration-job' })
  }
}

module mediaStorage 'modules/media-storage.bicep' = {
  name: 'durable-media-foundation'
  params: {
    deploy: deployApiC3
    location: location
    storageAccountName: mediaStorageAccountName
    fileShareName: mediaFileShareName
    shareQuotaGiB: mediaFileShareQuotaGiB
    environmentName: containerAppsEnvironment.outputs.environmentName
    environmentStorageName: mediaEnvironmentStorageName
    virtualNetworkId: network.outputs.virtualNetworkId
    privateEndpointSubnetId: network.outputs.privateEndpointSubnetId
    privateEndpointName: mediaPrivateEndpointName
    tags: union(commonTags, { component: 'durable-media' })
  }
}

module apiApp 'modules/api-container-app.bicep' = {
  name: 'api-container-app'
  params: {
    deploy: deployApiC3
    location: location
    appName: apiAppName
    environmentId: containerAppsEnvironment.outputs.environmentId
    workloadProfileName: acaWorkloadProfileType
    registryLoginServer: registry.outputs.loginServer
    repository: registry.outputs.repositoryNames.api
    imageDigest: validatedApiImageDigest
    identityId: identities.outputs.apiIdentity.id
    keyVaultUri: runtimeKeyVault.outputs.vaultUri
    runtimeDatabaseConnectionSecretName: runtimeDatabaseConnectionSecretName
    jwtSigningKeySecretName: jwtSigningKeySecretName
    cursorCurrentKeySecretName: cursorCurrentKeySecretName
    cursorPreviousKeySecretName: cursorPreviousKeySecretName
    cursorCurrentKeyId: cursorCurrentKeyId
    cursorPreviousKeyId: cursorPreviousKeyId
    aspnetcoreEnvironment: apiRuntimeEnvironment
    coordinatedRelease: coordinatedRelease
    jwtIssuer: jwtIssuer
    jwtAudience: jwtAudience
    jwtAccessTokenMinutes: jwtAccessTokenMinutes
    jwtRefreshTokenDays: jwtRefreshTokenDays
    runtimeDatabaseMaxPoolSize: runtimeDatabaseMaxPoolSize
    allowedDevelopmentOrigin: allowedLocalDevelopmentOrigin
    mediaStorageName: mediaStorage.outputs.environmentStorageName
    mediaMountPath: mediaMountPath
    observabilityEnabled: deployObservability
    applicationInsightsConnectionSecretName: applicationInsightsConnectionSecretName
    observabilitySamplingRatio: observabilitySamplingRatio
    deploymentEnvironmentName: environmentCode
    cpu: apiCpu
    memory: apiMemory
    minReplicas: apiMinReplicas
    maxReplicas: apiMaxReplicas
    tags: union(commonTags, { component: 'api' })
  }
}

module diagnostics 'modules/platform-diagnostics.bicep' = {
  name: 'platform-diagnostic-settings'
  params: {
    deploy: deployObservability
    deployMedia: deployApiC3
    workspaceId: logging.outputs.workspaceId
    registryName: registry.outputs.registryName
    postgresqlServerName: postgresql.outputs.serverName
    runtimeKeyVaultName: runtimeKeyVault.outputs.vaultName
    migrationKeyVaultName: migrationKeyVault.outputs.vaultName
    mediaStorageAccountName: mediaStorage.outputs.storageAccountName
  }
}

module frontendApp 'modules/frontend-container-app.bicep' = {
  name: 'frontend-container-app'
  params: {
    deploy: deployFrontendC3
    location: location
    appName: frontendAppName
    environmentId: containerAppsEnvironment.outputs.environmentId
    workloadProfileName: acaWorkloadProfileType
    registryLoginServer: registry.outputs.loginServer
    repository: registry.outputs.repositoryNames.frontend
    imageDigest: validatedFrontendImageDigest
    identityId: identities.outputs.frontendIdentity.id
    coordinatedRelease: coordinatedRelease
    cpu: frontendCpu
    memory: frontendMemory
    minReplicas: frontendMinReplicas
    maxReplicas: frontendMaxReplicas
    externalIngressEnabled: enableExternalIngress
    tags: union(commonTags, { component: 'frontend' })
  }
  dependsOn: [
    apiApp
  ]
}

module httpRoute 'modules/http-route-config.bicep' = {
  name: 'same-origin-http-route'
  params: {
    deploy: deployFrontendC3
    environmentName: containerAppsEnvironment.outputs.environmentName
    routeConfigName: routeConfigName
    apiAppName: apiApp.outputs.appName
    frontendAppName: frontendApp.outputs.appName
    customDomainName: customDomainName
    customDomainCertificateId: validatedCustomDomainCertificateResourceId
  }
}

output resourceGroupName string = resourceGroup().name
output deploymentLocation string = location
output virtualNetworkId string = network.outputs.virtualNetworkId
output subnetIds object = {
  acaInfrastructure: network.outputs.acaInfrastructureSubnetId
  postgresql: network.outputs.dataSubnetId
  privateEndpoints: network.outputs.privateEndpointSubnetId
}
output containerRegistry object = {
  id: registry.outputs.registryId
  name: registry.outputs.registryName
  loginServer: registry.outputs.loginServer
  repositories: registry.outputs.repositoryNames
  immutableReferenceFormat: '<login-server>/<repository>@sha256:<digest>'
}
output logAnalyticsWorkspace object = {
  id: logging.outputs.workspaceId
  name: logging.outputs.workspaceName
}
output containerAppsEnvironment object = {
  id: containerAppsEnvironment.outputs.environmentId
  name: containerAppsEnvironment.outputs.environmentName
  defaultDomain: containerAppsEnvironment.outputs.defaultDomain
  staticIp: containerAppsEnvironment.outputs.staticIp
}
output ingressContract object = {
  provisionedInC1: false
  futureResourceType: 'Microsoft.App/managedEnvironments/httpRouteConfigs'
  futureApiTarget: take('${baseName}-api', 32)
  futureFrontendTarget: take('${baseName}-web', 32)
  apiMatch: '/api'
  apiMatchKind: 'pathSeparatedPrefix'
  preserveApiPrefix: true
  defaultMatch: '/'
  defaultMatchKind: 'prefix'
  httpsOnly: true
  customDomainName: customDomainName
  certificateBinding: validatedUseAutomaticCertificate ? 'unsupported' : (!empty(validatedCustomDomainCertificateResourceId) ? 'approved-existing-certificate' : 'not-configured')
}
output betaTopologyContract object = {
  apiSteadyReplicas: 1
  apiHostedNotificationsWorker: true
  processLocalRateLimiter: true
  rolloutOverlapOnly: true
  productionScaleClaimed: false
}
output postgresqlContract object = {
  id: postgresql.outputs.serverId
  name: postgresql.outputs.serverName
  fullyQualifiedDomainName: postgresql.outputs.fullyQualifiedDomainName
  databaseName: postgresql.outputs.databaseName
  privateDnsZoneId: privateDns.outputs.postgresqlPrivateDnsZoneId
  runtimeRoleName: postgresqlRuntimeRoleName
  migrationRoleName: postgresqlMigrationRoleName
  runtimeMaxPoolSize: runtimeDatabaseMaxPoolSize
  migrationMaxPoolSize: migrationDatabaseMaxPoolSize
  publicNetworkAccess: postgresql.outputs.publicNetworkAccess
}
output keyVaultContract object = {
  runtime: {
    id: runtimeKeyVault.outputs.vaultId
    name: runtimeKeyVault.outputs.vaultName
    privateEndpointId: runtimeKeyVault.outputs.privateEndpointId
  }
  migration: {
    id: migrationKeyVault.outputs.vaultId
    name: migrationKeyVault.outputs.vaultName
    privateEndpointId: migrationKeyVault.outputs.privateEndpointId
  }
  privateDnsZoneId: privateDns.outputs.keyVaultPrivateDnsZoneId
}
output workloadIdentities object = {
  api: identities.outputs.apiIdentity
  migration: identities.outputs.migrationIdentity
  frontendPull: identities.outputs.frontendIdentity
}
output secretNameContract object = {
  runtimeDatabaseConnection: runtimeDatabaseConnectionSecretName
  migrationDatabaseConnection: migrationDatabaseConnectionSecretName
  jwtSigningKey: jwtSigningKeySecretName
  cursorCurrentKey: cursorCurrentKeySecretName
  cursorPreviousKey: cursorPreviousKeySecretName
  cursorCurrentKeyId: cursorCurrentKeyId
  cursorPreviousKeyId: cursorPreviousKeyId
  applicationInsightsConnection: applicationInsightsConnectionSecretName
}

output observabilityContract object = {
  provisioned: deployObservability
  alertsProvisioned: validatedDeployAlerts
  applicationInsightsId: observability.outputs.applicationInsightsId
  workbookId: observability.outputs.workbookId
  workspaceId: logging.outputs.workspaceId
  exporter: 'Azure Monitor OpenTelemetry distro'
  samplingRatio: observabilitySamplingRatio
  actionGroupConfigured: !empty(alertActionGroupResourceId)
  secretName: applicationInsightsConnectionSecretName
  connectionStringExposed: false
  diagnosticSettings: diagnostics.outputs.settingNames
}
output migrationJobContract object = {
  id: migrationJob.outputs.jobId
  name: migrationJob.outputs.jobName
  provisioned: migrationJob.outputs.provisioned
  immutableImage: migrationJob.outputs.migrationImage
  manualTriggerOnly: true
  parallelism: 1
  replicaCompletionCount: 1
  retryLimit: 0
}
output applicationPlatformContract object = {
  apiProvisioned: deployApiC3
  frontendAndRouteProvisioned: deployFrontendC3
  migrationGateApproved: migrationGateApproved
  apiReadinessGateApproved: apiReadinessGateApproved
  coordinatedRelease: coordinatedRelease
  api: {
    id: apiApp.outputs.appId
    name: apiApp.outputs.appName
    immutableImage: apiApp.outputs.immutableImage
    minReplicas: apiMinReplicas
    maxReplicas: apiMaxReplicas
    hostedNotificationsWorker: true
    revisionMode: apiApp.outputs.revisionMode
    directIngressExternal: apiApp.outputs.directIngressExternal
    intendedPublicBoundary: 'environment-http-route'
  }
  frontend: {
    id: frontendApp.outputs.appId
    name: frontendApp.outputs.appName
    immutableImage: frontendApp.outputs.immutableImage
    minReplicas: frontendMinReplicas
    maxReplicas: frontendMaxReplicas
    revisionMode: frontendApp.outputs.revisionMode
  }
  route: {
    id: httpRoute.outputs.routeName
    fqdn: httpRoute.outputs.fqdn
    defaultHost: routeConfigDefaultHost
    apiPrefix: '/api'
    prefixPreserved: true
    customDomain: customDomainName
    certificateResourceIdConfigured: !empty(customDomainCertificateResourceId)
  }
  media: {
    storageAccountId: mediaStorage.outputs.storageAccountId
    storageAccountName: mediaStorage.outputs.storageAccountName
    fileShareName: mediaStorage.outputs.fileShareName
    mountPath: mediaMountPath
    publicNetworkAccess: mediaStorage.outputs.publicNetworkAccess
    accountKeyExposed: mediaStorage.outputs.accountKeyExposed
  }
}
