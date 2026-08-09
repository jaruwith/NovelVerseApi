[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Validate', 'Plan', 'Apply')][string]$Mode,
    [Parameter(Mandatory)][string]$CloudBinding,
    [Parameter(Mandatory)][string]$PromotedReleaseManifest,
    [Parameter(Mandatory)][string]$BicepParameterFile,
    [Parameter(Mandatory)][string]$BicepExecutable,
    [Parameter(Mandatory)][string]$OutputEvidencePath,
    [string]$ReviewedPlanEvidencePath,
    [string]$FrontendRepositoryPath,
    [string]$BetaAccessTokenEnvironmentVariable = 'NOVELVERSE_BETA_ACCESS_TOKEN',
    [switch]$ConfirmApply
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'DeploymentC4.Common.ps1')
$binding = Read-DeploymentJson $CloudBinding
$release = Read-DeploymentJson $PromotedReleaseManifest
Assert-BetaCloudBinding $binding -RequirePromotedRelease
Assert-PromotedReleaseManifest $release
$manifestHash = (Get-FileHash -LiteralPath $PromotedReleaseManifest -Algorithm SHA256).Hash.ToLowerInvariant()
$bindingHash = (Get-FileHash -LiteralPath $CloudBinding -Algorithm SHA256).Hash.ToLowerInvariant()
if ($manifestHash -ne $binding.approvedPromotedReleaseManifestSha256) {
    throw 'The promoted release manifest is not the exact manifest approved by the cloud binding.'
}
if ($release.promotion.targetRegistry -ne $binding.acr.loginServer) {
    throw 'Promoted ACR and cloud-bound ACR do not match.'
}
foreach ($name in @('api', 'migration', 'frontend')) {
    if ($release.components.$name.target.repository -ne $binding.acr.repositories.$name) {
        throw "Promoted $name repository does not match the cloud binding."
    }
}
if (-not (Test-Path -LiteralPath $BicepParameterFile -PathType Leaf) -or
    -not (Test-Path -LiteralPath $BicepExecutable -PathType Leaf)) {
    throw 'Pinned Bicep or its environment parameter file is missing.'
}
$rootTemplate = Join-Path (Split-Path -Parent $PSScriptRoot) 'infra/main.bicep'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$deploymentSourceHash = Get-DeploymentSourceSha256 $repositoryRoot
$parameterFileHash = (Get-FileHash -LiteralPath $BicepParameterFile -Algorithm SHA256).Hash.ToLowerInvariant()
$bicepExecutableHash = (Get-FileHash -LiteralPath $BicepExecutable -Algorithm SHA256).Hash.ToLowerInvariant()
& $BicepExecutable build $rootTemplate --stdout | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Pinned Bicep compile/lint failed.' }

$orderedStages = @(
    'validate-cloud-binding', 'validate-release-manifest', 'validate-acr-digests',
    'validate-key-vault-references', 'validate-postgresql-backup-pitr',
    'execute-migration-job', 'wait-migration-terminal-success', 'deploy-api-revision',
    'wait-api-liveness-readiness', 'deploy-frontend-revision', 'validate-route',
    'deployed-smoke', 'browser-e2e', 'mark-release-healthy')
if ($Mode -eq 'Validate') {
    Write-JsonNoBom ([ordered]@{
        result = 'VALIDATED_NO_CLOUD_CALLS'
        coordinatedVersion = $release.coordinatedVersion
        promotedManifestSha256 = $manifestHash
        stages = $orderedStages
        noContinueOnError = $true
        azureMutation = $false
    }) $OutputEvidencePath
    return
}

Assert-BetaCloudBinding $binding -RequirePlan -RequirePromotedRelease
Assert-AzureAccountBinding $binding
$bootstrapPassword = [Environment]::GetEnvironmentVariable('NOVELVERSE_POSTGRES_ADMIN_PASSWORD')
if ([string]::IsNullOrWhiteSpace($bootstrapPassword)) {
    throw 'The protected PostgreSQL bootstrap password is absent.'
}
$bootstrapPasswordHash = Get-StringSha256 $bootstrapPassword
$overrides = @(
    "location=$($binding.region)",
    "resourceSuffix=$($binding.resourceSuffix)",
    "virtualNetworkAddressPrefix=$($binding.network.virtualNetworkAddressPrefix)",
    "acaInfrastructureSubnetPrefix=$($binding.network.acaInfrastructureSubnetPrefix)",
    "dataSubnetPrefix=$($binding.network.dataSubnetPrefix)",
    "privateEndpointSubnetPrefix=$($binding.network.privateEndpointSubnetPrefix)",
    "acrSku=$($binding.platform.acrSku)",
    "acaWorkloadProfileType=$($binding.platform.acaWorkloadProfileType)",
    "zoneRedundant=$($binding.platform.zoneRedundant.ToString().ToLowerInvariant())",
    "logAnalyticsRetentionInDays=$($binding.platform.logAnalyticsRetentionInDays)",
    "postgresqlAdministratorLogin=$($binding.postgresql.administratorLogin)",
    "postgresqlDatabaseName=$($binding.postgresql.databaseName)",
    "postgresqlSkuTier=$($binding.postgresql.skuTier)",
    "postgresqlSkuName=$($binding.postgresql.skuName)",
    "postgresqlStorageSizeGB=$($binding.postgresql.storageSizeGB)",
    "postgresqlBackupRetentionDays=$($binding.postgresql.backupRetentionDays)",
    "postgresqlGeoRedundantBackup=$($binding.postgresql.geoRedundantBackup.ToString().ToLowerInvariant())",
    "postgresqlHighAvailabilityMode=$($binding.postgresql.highAvailabilityMode)",
    "mediaStorageAccountName=$($binding.media.storageAccountName)",
    "mediaFileShareName=$($binding.media.fileShareName)",
    "mediaFileShareQuotaGiB=$($binding.media.fileShareQuotaGiB)",
    "observabilitySamplingRatio=$($binding.observability.samplingRatio)",
    "customDomainName=$($binding.publicEndpoint.customDomainName)",
    "customDomainCertificateResourceId=$($binding.publicEndpoint.customDomainCertificateResourceId)",
    "useAutomaticCertificate=$($binding.publicEndpoint.useAutomaticCertificate.ToString().ToLowerInvariant())",
    "coordinatedRelease=$($release.coordinatedVersion)",
    "migrationImageDigest=$($release.components.migration.target.digest)",
    "apiImageDigest=$($release.components.api.target.digest)",
    "frontendImageDigest=$($release.components.frontend.target.digest)",
    'deployMigrationJob=true', 'deployApplicationPlatform=true',
    'migrationGateApproved=true', 'apiReadinessGateApproved=true',
    'deployObservability=true', 'deployAlerts=true',
    "alertActionGroupResourceId=$($binding.alertActionGroupResourceId)"
)
$deploymentName = "novelverse-beta-$($release.coordinatedVersion -replace '[^0-9A-Za-z-]', '-')"
if ($Mode -eq 'Plan') {
    $whatIf = & az deployment group what-if --subscription $binding.subscriptionId `
        --resource-group $binding.resourceGroup --name "$deploymentName-plan" `
        --template-file $rootTemplate --parameters $BicepParameterFile --parameters @overrides `
        --no-pretty-print --output json
    if ($LASTEXITCODE -ne 0) { throw 'Azure resource-group what-if failed.' }
    $whatIfText = $whatIf -join "`n"
    if ($whatIfText.Contains($bootstrapPassword, [StringComparison]::Ordinal)) {
        throw 'Azure what-if output exposed the protected PostgreSQL bootstrap password.'
    }
    Write-JsonNoBom ([ordered]@{
        schemaVersion = 1
        result = 'WHAT_IF_COMPLETE_APPLY_NOT_AUTHORIZED_BY_THIS_MODE'
        coordinatedVersion = $release.coordinatedVersion
        cloudBindingSha256 = $bindingHash
        promotedManifestSha256 = $manifestHash
        deploymentSourceSha256 = $deploymentSourceHash
        bicepParameterFileSha256 = $parameterFileHash
        bicepExecutableSha256 = $bicepExecutableHash
        bootstrapSecretSha256 = $bootstrapPasswordHash
        whatIf = ($whatIf | ConvertFrom-Json)
        requiresSeparateProtectedApply = $true
    }) $OutputEvidencePath 50
    return
}

if (-not $ConfirmApply) { throw 'Apply requires the explicit ConfirmApply switch in addition to protected binding approval.' }
Assert-BetaCloudBinding $binding -RequirePlan -RequireApply -RequirePromotedRelease
if ([string]::IsNullOrWhiteSpace($ReviewedPlanEvidencePath)) {
    throw 'Apply requires the immutable reviewed plan evidence artifact.'
}
$reviewedPlan = Read-DeploymentJson $ReviewedPlanEvidencePath
if ($reviewedPlan.schemaVersion -ne 1 -or
    $reviewedPlan.result -ne 'WHAT_IF_COMPLETE_APPLY_NOT_AUTHORIZED_BY_THIS_MODE' -or
    $reviewedPlan.coordinatedVersion -ne $release.coordinatedVersion -or
    $reviewedPlan.cloudBindingSha256 -ne $bindingHash -or
    $reviewedPlan.promotedManifestSha256 -ne $manifestHash -or
    $reviewedPlan.deploymentSourceSha256 -ne $deploymentSourceHash -or
    $reviewedPlan.bicepParameterFileSha256 -ne $parameterFileHash -or
    $reviewedPlan.bicepExecutableSha256 -ne $bicepExecutableHash -or
    $reviewedPlan.bootstrapSecretSha256 -ne $bootstrapPasswordHash -or
    -not $reviewedPlan.whatIf) {
    throw 'Apply inputs do not exactly match the immutable reviewed what-if evidence.'
}

function Assert-AcrDigest([string]$repository, [string]$digest) {
    $resolved = (& az acr manifest show-metadata --registry $binding.acr.name `
        --name "$repository@$digest" --query digest --output tsv).Trim()
    if ($LASTEXITCODE -ne 0 -or $resolved -ne $digest) { throw "ACR digest gate failed for $repository." }
}
Assert-AcrDigest $binding.acr.repositories.api $release.components.api.target.digest
Assert-AcrDigest $binding.acr.repositories.migration $release.components.migration.target.digest
Assert-AcrDigest $binding.acr.repositories.frontend $release.components.frontend.target.digest

$runtimeSecretNames = @(& az keyvault secret list --vault-name $binding.keyVault.runtimeName `
    --query '[].name' --output tsv)
if ($LASTEXITCODE -ne 0) { throw 'Runtime Key Vault secret metadata is unavailable.' }
foreach ($name in @($binding.keyVault.runtimeSecretNames)) {
    if ($name -notin $runtimeSecretNames) { throw "A required runtime Key Vault secret reference is unresolved: $name" }
}
$migrationSecretNames = @(& az keyvault secret list --vault-name $binding.keyVault.migrationName `
    --query '[].name' --output tsv)
if ($LASTEXITCODE -ne 0) { throw 'Migration Key Vault secret metadata is unavailable.' }
foreach ($name in @($binding.keyVault.migrationSecretNames)) {
    if ($name -notin $migrationSecretNames) { throw "A required migration Key Vault secret reference is unresolved: $name" }
}
$runtimeVaultId = (& az keyvault show --name $binding.keyVault.runtimeName --query id --output tsv).Trim()
$migrationVaultId = (& az keyvault show --name $binding.keyVault.migrationName --query id --output tsv).Trim()
$baseName = "novelverse-beta-$($binding.resourceSuffix)"
$identityContracts = @(
    @{ Name = "$baseName-api-id"; Principal = $binding.identities.apiPrincipalId; Kind = 'api' },
    @{ Name = "$baseName-migration-id"; Principal = $binding.identities.migrationPrincipalId; Kind = 'migration' },
    @{ Name = "$baseName-web-pull-id"; Principal = $binding.identities.frontendPrincipalId; Kind = 'frontend' }
)
$prohibitedRoles = @('Owner', 'Contributor', 'User Access Administrator', 'AcrPush',
    'Key Vault Administrator', 'Key Vault Secrets Officer')
foreach ($identity in $identityContracts) {
    $actualPrincipal = (& az identity show --subscription $binding.subscriptionId `
        --resource-group $binding.resourceGroup --name $identity.Name --query principalId --output tsv).Trim()
    if ($LASTEXITCODE -ne 0 -or $actualPrincipal -ne $identity.Principal) {
        throw "The $($identity.Kind) managed identity does not match its exact cloud binding."
    }
    $assignments = @((& az role assignment list --subscription $binding.subscriptionId `
        --assignee $identity.Principal --all --output json) | ConvertFrom-Json)
    if ($LASTEXITCODE -ne 0 -or @($assignments | Where-Object { $_.roleDefinitionName -in $prohibitedRoles }).Count -gt 0) {
        throw "The $($identity.Kind) managed identity has a prohibited broad role."
    }
    if (($identity.Kind -eq 'api' -and @($assignments | Where-Object { $_.scope -like "$migrationVaultId*" }).Count -gt 0) -or
        ($identity.Kind -eq 'migration' -and @($assignments | Where-Object { $_.scope -like "$runtimeVaultId*" }).Count -gt 0) -or
        ($identity.Kind -eq 'frontend' -and @($assignments | Where-Object { $_.scope -like "$runtimeVaultId*" -or $_.scope -like "$migrationVaultId*" }).Count -gt 0)) {
        throw "The $($identity.Kind) managed identity crosses a Key Vault privilege boundary."
    }
}
$frontendRuntimeRoles = @(& az role assignment list --assignee $binding.identities.frontendPrincipalId `
    --scope $runtimeVaultId --query '[].id' --output tsv)
$frontendMigrationRoles = @(& az role assignment list --assignee $binding.identities.frontendPrincipalId `
    --scope $migrationVaultId --query '[].id' --output tsv)
if ($frontendRuntimeRoles.Count -gt 0 -or $frontendMigrationRoles.Count -gt 0) {
    throw 'Frontend identity unexpectedly has Key Vault access.'
}

$postgres = (& az postgres flexible-server show --subscription $binding.subscriptionId `
    --resource-group $binding.resourceGroup --name $binding.postgresql.serverName --output json) | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or $postgres.state -ne 'Ready' -or
    $postgres.backup.backupRetentionDays -lt $binding.postgresql.minimumBackupRetentionDays -or
    [string]::IsNullOrWhiteSpace([string]$postgres.fullyQualifiedDomainName)) {
    throw 'PostgreSQL readiness/backup/PITR precondition failed.'
}

function Invoke-TemplateApply([bool]$migrationGate, [bool]$apiGate) {
    $stageOverrides = @($overrides | Where-Object {
        $_ -notmatch '^(migrationGateApproved|apiReadinessGateApproved)='
    }) + @("migrationGateApproved=$($migrationGate.ToString().ToLowerInvariant())",
        "apiReadinessGateApproved=$($apiGate.ToString().ToLowerInvariant())")
    & az deployment group create --subscription $binding.subscriptionId `
        --resource-group $binding.resourceGroup --name $deploymentName `
        --template-file $rootTemplate --parameters $BicepParameterFile --parameters @stageOverrides `
        --output none
    if ($LASTEXITCODE -ne 0) { throw 'A rollout IaC stage failed.' }
}

# Foundation and the manual job exist, while application rollout gates remain closed.
Invoke-TemplateApply $false $false
$execution = (& az containerapp job start --subscription $binding.subscriptionId `
    --resource-group $binding.resourceGroup --name $binding.containerApps.migrationJobName --output json) | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace([string]$execution.name)) {
    throw 'Migration job did not start with an observable execution identity.'
}
$deadline = [DateTimeOffset]::UtcNow.AddMinutes(35)
do {
    $job = (& az containerapp job execution show --subscription $binding.subscriptionId `
        --resource-group $binding.resourceGroup --name $execution.name `
        --job-name $binding.containerApps.migrationJobName --output json) | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0) { throw 'Migration job execution state could not be read.' }
    if ($job.properties.status -in @('Failed', 'Canceled', 'Cancelled')) { throw 'Migration job failed; API rollout is blocked.' }
    if ($job.properties.status -eq 'Succeeded') { break }
    Start-Sleep -Seconds 10
} while ([DateTimeOffset]::UtcNow -lt $deadline)
if ($job.properties.status -ne 'Succeeded') { throw 'Migration job did not reach terminal success in its bounded window.' }

# The artifact itself verifies expected DB, advisory lock, exactly 18 applied migrations,
# expected latest migration, and zero pending before returning exit 0.
Invoke-TemplateApply $true $false
$apiDeadline = [DateTimeOffset]::UtcNow.AddMinutes(10)
do {
    $api = (& az containerapp show --subscription $binding.subscriptionId --resource-group $binding.resourceGroup `
        --name $binding.containerApps.apiAppName --output json) | ConvertFrom-Json
    $apiRevision = $api.properties.latestReadyRevisionName
    if ($api.properties.latestRevisionName -eq $apiRevision -and -not [string]::IsNullOrWhiteSpace($apiRevision)) { break }
    Start-Sleep -Seconds 10
} while ([DateTimeOffset]::UtcNow -lt $apiDeadline)
if ($api.properties.latestRevisionName -ne $apiRevision -or
    $api.properties.template.scale.minReplicas -ne 1 -or $api.properties.template.scale.maxReplicas -ne 1 -or
    $api.properties.configuration.ingress.external -ne $false -or
    $api.properties.template.containers[0].image -ne $release.components.api.target.immutableReference) {
    throw 'API exact-image, Beta 1/1, or readiness revision gate failed.'
}

Invoke-TemplateApply $true $true
$frontend = (& az containerapp show --subscription $binding.subscriptionId --resource-group $binding.resourceGroup `
    --name $binding.containerApps.frontendAppName --output json) | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or $frontend.properties.latestReadyRevisionName -ne $frontend.properties.latestRevisionName -or
    $frontend.properties.template.containers[0].image -ne $release.components.frontend.target.immutableReference) {
    throw 'Frontend exact-image or readiness revision gate failed.'
}

$environmentId = (& az containerapp env show --subscription $binding.subscriptionId `
    --resource-group $binding.resourceGroup --name $binding.containerApps.environmentName --query id --output tsv).Trim()
$route = (& az rest --method get --url `
    "https://management.azure.com$environmentId/httpRouteConfigs/$($binding.containerApps.routeConfigName)?api-version=2026-01-01" `
    --output json) | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or @($route.properties.rules).Count -ne 2 -or
    $route.properties.rules[0].routes[0].match.pathSeparatedPrefix -ne '/api' -or
    $route.properties.rules[0].targets[0].containerApp -ne $binding.containerApps.apiAppName -or
    $route.properties.rules[1].routes[0].match.prefix -ne '/' -or
    $route.properties.rules[1].targets[0].containerApp -ne $binding.containerApps.frontendAppName) {
    throw 'The deployed /api-before-catch-all route contract is invalid.'
}

$token = [Environment]::GetEnvironmentVariable($BetaAccessTokenEnvironmentVariable)
& (Join-Path $PSScriptRoot 'Test-DeployedBeta.ps1') -BaseUrl $binding.publicEndpoint.baseUrl `
    -ApprovedHostname $binding.publicEndpoint.approvedHostname -Environment Beta `
    -CoordinatedRelease $release.coordinatedVersion -AccessToken $token
if ($LASTEXITCODE -ne 0) { throw 'Deployed smoke failed.' }
if ([string]::IsNullOrWhiteSpace($FrontendRepositoryPath)) {
    throw 'FrontendRepositoryPath is required for the rollout-critical deployed Browser E2E gate.'
}
& node (Join-Path $FrontendRepositoryPath 'scripts/test-deployed-beta.mjs') `
    --base-url $binding.publicEndpoint.baseUrl --approved-hostname $binding.publicEndpoint.approvedHostname `
    --environment Beta --coordinated-release $release.coordinatedVersion
if ($LASTEXITCODE -ne 0) { throw 'Deployed Browser E2E failed.' }

Write-JsonNoBom ([ordered]@{
    result = 'HEALTHY'
    coordinatedVersion = $release.coordinatedVersion
    promotedManifestSha256 = $manifestHash
    reviewedPlanEvidenceSha256 = (Get-FileHash -LiteralPath $ReviewedPlanEvidencePath -Algorithm SHA256).Hash.ToLowerInvariant()
    migrationExecution = $execution.name
    apiRevision = $apiRevision
    frontendRevision = $frontend.properties.latestReadyRevisionName
    routeValidated = $true
    smokePassed = $true
    browserE2ePassed = $true
    migrationDownExecuted = $false
}) $OutputEvidencePath
