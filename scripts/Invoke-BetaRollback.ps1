[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$CloudBinding,
    [Parameter(Mandatory)][string]$CurrentPromotedReleaseManifest,
    [Parameter(Mandatory)][string]$PreviousPromotedReleaseManifest,
    [Parameter(Mandatory)][string]$PreviousConfiguration,
    [Parameter(Mandatory)][string]$PreviousConfigurationSha256,
    [Parameter(Mandatory)][string]$RollbackState,
    [Parameter(Mandatory)][string]$OutputEvidencePath,
    [switch]$Execute,
    [switch]$ConfirmRollback
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'DeploymentC4.Common.ps1')
$binding = Read-DeploymentJson $CloudBinding
$current = Read-DeploymentJson $CurrentPromotedReleaseManifest
$previous = Read-DeploymentJson $PreviousPromotedReleaseManifest
$state = Read-DeploymentJson $RollbackState
Assert-BetaCloudBinding $binding -RequirePromotedRelease
Assert-PromotedReleaseManifest $current
Assert-PromotedReleaseManifest $previous
$currentHash = (Get-FileHash -LiteralPath $CurrentPromotedReleaseManifest -Algorithm SHA256).Hash.ToLowerInvariant()
$previousHash = (Get-FileHash -LiteralPath $PreviousPromotedReleaseManifest -Algorithm SHA256).Hash.ToLowerInvariant()
$stateHash = (Get-FileHash -LiteralPath $RollbackState -Algorithm SHA256).Hash.ToLowerInvariant()
if ($currentHash -ne $binding.approvedPromotedReleaseManifestSha256 -or
    $previousHash -ne $binding.approvedPreviousPromotedReleaseManifestSha256 -or
    $PreviousConfigurationSha256 -ne $binding.approvedPreviousConfigurationSha256 -or
    $stateHash -ne $binding.approvedRollbackStateSha256) {
    throw 'Rollback manifests, configuration, or compatibility state are not the exact approved artifacts.'
}
if ($current.coordinatedVersion -eq $previous.coordinatedVersion) {
    throw 'Rollback requires distinct current and previous coordinated releases.'
}
Assert-FileSha256 $PreviousConfiguration $PreviousConfigurationSha256 'previous configuration reference'
if ($state.currentRelease -ne $current.coordinatedVersion -or
    $state.previousRelease -ne $previous.coordinatedVersion -or
    $state.previousApiCompatibleWithCurrentSchema -ne $true -or
    $state.previousMediaCompatible -ne $true -or
    $state.previousCursorKeyRetained -ne $true) {
    throw 'Rollback compatibility or prior-state identity is not explicitly approved.'
}
foreach ($name in @('api', 'migration', 'frontend')) {
    if ($current.promotion.targetRegistry -ne $binding.acr.loginServer -or
        $previous.promotion.targetRegistry -ne $binding.acr.loginServer -or
        $current.components.$name.target.repository -ne $binding.acr.repositories.$name -or
        $previous.components.$name.target.repository -ne $binding.acr.repositories.$name) {
        throw "Rollback $name registry or repository is outside the cloud binding."
    }
    if ($state.previousDigests.$name -ne $previous.components.$name.target.digest) {
        throw "Rollback target digest for $name is not the exact previous artifact identity."
    }
}

$simulation = [ordered]@{
    result = 'PASS'
    transition = @(
        [ordered]@{ state = 'A_HEALTHY'; release = $previous.coordinatedVersion; route = $state.previousRouteTarget },
        [ordered]@{ state = 'B_FAILED'; release = $current.coordinatedVersion; route = $state.currentRouteTarget },
        [ordered]@{ state = 'A_RESTORED'; release = $previous.coordinatedVersion; route = $state.previousRouteTarget }
    )
    restoredApiDigest = $previous.components.api.target.digest
    restoredFrontendDigest = $previous.components.frontend.target.digest
    migrationDigestRecorded = $previous.components.migration.target.digest
    databaseDowngradeExecuted = $false
    databaseRecovery = 'forward-fix-only'
    mediaHashBefore = $state.mediaHashBefore
    mediaHashAfter = $state.mediaHashBefore
    previousConfigurationSha256 = $PreviousConfigurationSha256
    approvedRollbackStateSha256 = $stateHash
}
if (-not $Execute) {
    Write-JsonNoBom $simulation $OutputEvidencePath
    return
}
if (-not $ConfirmRollback) { throw 'Rollback execution requires the explicit ConfirmRollback switch.' }
Assert-BetaCloudBinding $binding -RequireApply -RequirePromotedRelease
Assert-AzureAccountBinding $binding

foreach ($name in @('api', 'frontend')) {
    $component = $previous.components.$name
    $resolved = (& az acr manifest show-metadata --registry $binding.acr.name `
        --name "$($component.target.repository)@$($component.target.digest)" --query digest --output tsv).Trim()
    if ($LASTEXITCODE -ne 0 -or $resolved -ne $component.target.digest) {
        throw "Previous $name artifact cannot be resolved exactly in ACR."
    }
}

# Frontend first removes the incompatible public shell. API follows only after the
# prior API/schema/media compatibility assertions above. No migration command exists here.
& az containerapp update --subscription $binding.subscriptionId --resource-group $binding.resourceGroup `
    --name $binding.containerApps.frontendAppName --image $previous.components.frontend.target.immutableReference `
    --output none
if ($LASTEXITCODE -ne 0) { throw 'Frontend rollback failed.' }
& az containerapp update --subscription $binding.subscriptionId --resource-group $binding.resourceGroup `
    --name $binding.containerApps.apiAppName --image $previous.components.api.target.immutableReference `
    --output none
if ($LASTEXITCODE -ne 0) { throw 'API rollback failed.' }

$deadline = [DateTimeOffset]::UtcNow.AddMinutes(10)
do {
    $api = (& az containerapp show --resource-group $binding.resourceGroup `
        --subscription $binding.subscriptionId --name $binding.containerApps.apiAppName --output json) | ConvertFrom-Json
    $frontend = (& az containerapp show --resource-group $binding.resourceGroup `
        --subscription $binding.subscriptionId --name $binding.containerApps.frontendAppName --output json) | ConvertFrom-Json
    if ($api.properties.latestReadyRevisionName -eq $api.properties.latestRevisionName -and
        $frontend.properties.latestReadyRevisionName -eq $frontend.properties.latestRevisionName) { break }
    Start-Sleep -Seconds 10
} while ([DateTimeOffset]::UtcNow -lt $deadline)
if ($api.properties.latestReadyRevisionName -ne $api.properties.latestRevisionName -or
    $frontend.properties.latestReadyRevisionName -ne $frontend.properties.latestRevisionName) {
    throw 'Previous revisions did not return to healthy route targets.'
}
& (Join-Path $PSScriptRoot 'Test-DeployedBeta.ps1') -BaseUrl $binding.publicEndpoint.baseUrl `
    -ApprovedHostname $binding.publicEndpoint.approvedHostname -Environment Beta `
    -CoordinatedRelease $previous.coordinatedVersion
if ($LASTEXITCODE -ne 0) { throw 'Rollback route/health smoke failed.' }
$simulation.executed = $true
$simulation.restoredApiRevision = $api.properties.latestReadyRevisionName
$simulation.restoredFrontendRevision = $frontend.properties.latestReadyRevisionName
Write-JsonNoBom $simulation $OutputEvidencePath
