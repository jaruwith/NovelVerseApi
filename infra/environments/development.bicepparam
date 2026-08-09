using '../main.bicep'

param applicationName = 'novelverse'
param environmentCode = 'dev'
param resourceSuffix = 'example01'
param location = 'replace-with-approved-region'
param coordinatedRelease = 'v1.4.0-alpha.2'

param virtualNetworkAddressPrefix = '10.40.0.0/24'
param acaInfrastructureSubnetPrefix = '10.40.0.0/27'
param dataSubnetPrefix = '10.40.0.32/28'
param privateEndpointSubnetPrefix = '10.40.0.64/27'

param acrSku = 'Standard'
param enableAcrUntaggedRetention = false
param acrUntaggedRetentionDays = 0

param acaWorkloadProfileType = 'Consumption'
param dedicatedProfileMinimumCount = 0
param dedicatedProfileMaximumCount = 0
param zoneRedundant = false

param logAnalyticsSku = 'PerGB2018'
param logAnalyticsRetentionInDays = 0

param customDomainName = ''
param useAutomaticCertificate = false

param postgresqlAdministratorLogin = 'novelverse_bootstrap'
param postgresqlAdministratorPassword = readEnvironmentVariable('NOVELVERSE_POSTGRES_ADMIN_PASSWORD')
param postgresqlDatabaseName = 'novelverse'
param postgresqlRuntimeRoleName = 'novelverse_runtime'
param postgresqlMigrationRoleName = 'novelverse_migration'
param postgresqlSkuTier = 'Burstable'
param postgresqlSkuName = 'Standard_B1ms'
param postgresqlStorageSizeGB = 32
param postgresqlBackupRetentionDays = 7
param postgresqlGeoRedundantBackup = false
param postgresqlHighAvailabilityMode = 'Disabled'
param postgresqlAvailabilityZone = ''
param postgresqlStandbyAvailabilityZone = ''
param postgresqlUseCustomMaintenanceWindow = false
param postgresqlMaintenanceDayOfWeek = 0
param postgresqlMaintenanceStartHour = 0
param postgresqlMaintenanceStartMinute = 0

param enableKeyVaultPurgeProtection = false
param runtimeDatabaseConnectionSecretName = 'database-runtime-connection'
param migrationDatabaseConnectionSecretName = 'database-migration-connection'
param jwtSigningKeySecretName = 'jwt-signing-key'
param cursorCurrentKeySecretName = 'notifications-cursor-current'
param cursorPreviousKeySecretName = 'notifications-cursor-previous'
param cursorCurrentKeyId = 'dev-cursor-v1'
param cursorPreviousKeyId = ''

param runtimeDatabaseMaxPoolSize = 20
param migrationDatabaseMaxPoolSize = 5

param deployMigrationJob = false
param migrationImageDigest = 'sha256:REPLACE_XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX'
param migrationLockTimeoutSeconds = 60
param migrationReplicaTimeoutSeconds = 1800

param deployApplicationPlatform = false
param migrationGateApproved = false
param apiReadinessGateApproved = false
param apiImageDigest = 'sha256:REPLACE_XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX'
param frontendImageDigest = 'sha256:REPLACE_XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX'
param enableExternalIngress = true
param apiRuntimeEnvironment = 'Development'
param apiCpu = '0.5'
param apiMemory = '1Gi'
param apiMinReplicas = 1
param apiMaxReplicas = 1
param frontendCpu = '0.5'
param frontendMemory = '1Gi'
param frontendMinReplicas = 1
param frontendMaxReplicas = 2
param allowedLocalDevelopmentOrigin = 'http://localhost:3000'
param jwtIssuer = 'NovelVerse.Api'
param jwtAudience = 'NovelVerse.Client'
param jwtAccessTokenMinutes = 15
param jwtRefreshTokenDays = 30
param customDomainCertificateResourceId = ''
param mediaStorageAccountName = 'nvdevexample01media'
param mediaFileShareName = 'media'
param mediaFileShareQuotaGiB = 100
param mediaMountPath = '/var/lib/novelverse/media'

param deployObservability = false
param deployAlerts = false
param alertActionGroupResourceId = ''
param applicationInsightsConnectionSecretName = 'application-insights-connection'
param observabilitySamplingRatio = '0.1'
param betaAlertMinimumRequestCount = 20
param betaAlert5xxPercentage = 10
param betaAlertWorkerBacklogAgeSeconds = 900
