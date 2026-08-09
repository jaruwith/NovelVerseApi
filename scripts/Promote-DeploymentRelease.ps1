[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$CoordinatedReleaseManifest,
    [Parameter(Mandatory)][string]$CloudBinding,
    [Parameter(Mandatory)][string]$ApiArchive,
    [Parameter(Mandatory)][string]$MigrationArchive,
    [Parameter(Mandatory)][string]$FrontendArchive,
    [Parameter(Mandatory)][string]$BackendProvenanceReference,
    [Parameter(Mandatory)][string]$MigrationProvenanceReference,
    [Parameter(Mandatory)][string]$FrontendProvenanceReference,
    [Parameter(Mandatory)][string]$RunIdentity,
    [string]$OutputPath,
    [switch]$Execute
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'DeploymentC4.Common.ps1')
$source = Read-DeploymentJson $CoordinatedReleaseManifest
$binding = Read-DeploymentJson $CloudBinding
Assert-CoordinatedReleaseManifest $source
Assert-BetaCloudBinding $binding -RequirePlan
$sourceManifestHash = (Get-FileHash -LiteralPath $CoordinatedReleaseManifest -Algorithm SHA256).Hash.ToLowerInvariant()
if ($sourceManifestHash -ne $binding.approvedSourceReleaseManifestSha256) {
    throw 'The coordinated source manifest is not the manifest approved by the cloud binding.'
}
Assert-FileSha256 $ApiArchive $source.backend.image.archiveSha256 'API archive'
Assert-FileSha256 $MigrationArchive $source.backend.migration.image.archiveSha256 'migration archive'
Assert-FileSha256 $FrontendArchive $source.frontend.image.archiveSha256 'Frontend archive'

if (-not $Execute) {
    [pscustomobject]@{
        result = 'VALIDATED_NOT_PROMOTED'
        coordinatedVersion = $source.coordinatedVersion
        targetRegistry = $binding.acr.loginServer
        noRebuild = $true
        sourceHashesVerified = $true
        azureMutation = $false
    }
    return
}
if ([string]::IsNullOrWhiteSpace($OutputPath)) { throw 'OutputPath is required for an executed promotion.' }
Assert-BetaCloudBinding $binding -RequireApply
Assert-AzureAccountBinding $binding
& docker info --format '{{json .ServerVersion}}' | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Docker Engine is unavailable for exact archive promotion.' }
& az acr login --name $binding.acr.name --output none
if ($LASTEXITCODE -ne 0) { throw 'ACR login failed.' }

function Verify-Attestation([string]$archive, $component) {
    & gh attestation verify $archive --repo $component.repository | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "GitHub attestation verification failed for $($component.component)." }
}

function Push-ExactImage([string]$archive, [string]$approvedArchiveSha256, $component, [string]$repository) {
    Assert-FileSha256 $archive $approvedArchiveSha256 "$repository archive immediately before load"
    & docker load --input $archive | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Docker could not load the approved $repository archive." }
    $sourceReference = "$($component.image.name):$($component.commit)"
    $loadedId = (& docker image inspect $sourceReference --format '{{.Id}}').Trim()
    $loadedRevision = (& docker image inspect $sourceReference `
        --format '{{index .Config.Labels "org.opencontainers.image.revision"}}').Trim()
    if ($LASTEXITCODE -ne 0 -or $loadedId -notmatch '^sha256:[a-f0-9]{64}$' -or
        $loadedRevision -ne $component.commit) {
        throw "Loaded $repository identity does not match its approved archive revision."
    }
    $targetTag = "$($binding.acr.loginServer)/${repository}:$($component.commit)"
    & docker tag $sourceReference $targetTag
    if ($LASTEXITCODE -ne 0) { throw "Tagging the exact $repository image failed." }
    $pushOutput = (& docker push $targetTag 2>&1 | Out-String)
    if ($LASTEXITCODE -ne 0) { throw "Pushing the exact $repository image failed." }
    $match = [regex]::Match($pushOutput, 'digest:\s*(sha256:[a-f0-9]{64})')
    if (-not $match.Success) { throw "ACR did not return an immutable digest for $repository." }
    $digest = $match.Groups[1].Value
    $resolved = (& az acr manifest show-metadata --registry $binding.acr.name `
        --name "$repository@$digest" --query digest --output tsv).Trim()
    if ($LASTEXITCODE -ne 0 -or $resolved -ne $digest) {
        throw "ACR digest resolution failed for $repository."
    }
    return $digest
}

Verify-Attestation $ApiArchive $source.backend
Verify-Attestation $MigrationArchive $source.backend
Verify-Attestation $FrontendArchive $source.frontend
$apiDigest = Push-ExactImage $ApiArchive $source.backend.image.archiveSha256 `
    $source.backend $binding.acr.repositories.api
$migrationComponent = [pscustomobject]@{
    component = 'migration'
    repository = $source.backend.repository
    commit = $source.backend.commit
    image = [pscustomobject]@{
        name = $binding.acr.repositories.migration
        digest = $source.backend.migration.image.digest
    }
}
$migrationDigest = Push-ExactImage $MigrationArchive $source.backend.migration.image.archiveSha256 `
    $migrationComponent $binding.acr.repositories.migration
$frontendDigest = Push-ExactImage $FrontendArchive $source.frontend.image.archiveSha256 `
    $source.frontend $binding.acr.repositories.frontend

& (Join-Path $PSScriptRoot 'New-PromotedReleaseManifest.ps1') `
    -CoordinatedReleaseManifest $CoordinatedReleaseManifest `
    -TargetRegistry $binding.acr.loginServer `
    -ApiRepository $binding.acr.repositories.api `
    -MigrationRepository $binding.acr.repositories.migration `
    -FrontendRepository $binding.acr.repositories.frontend `
    -ApiDigest $apiDigest -MigrationDigest $migrationDigest -FrontendDigest $frontendDigest `
    -BackendProvenanceReference $BackendProvenanceReference `
    -MigrationProvenanceReference $MigrationProvenanceReference `
    -FrontendProvenanceReference $FrontendProvenanceReference `
    -RunIdentity $RunIdentity -OutputPath $OutputPath
if ($LASTEXITCODE -ne 0) { throw 'Promoted-release manifest generation failed.' }

[pscustomobject]@{
    result = 'PROMOTED_AWAITING_ROLLOUT_APPROVAL'
    promotedManifest = [IO.Path]::GetFullPath($OutputPath)
    promotedManifestSha256 = (Get-FileHash -LiteralPath $OutputPath -Algorithm SHA256).Hash.ToLowerInvariant()
    note = 'Bind this exact promoted-manifest hash in the protected cloud binding before plan or apply.'
}
