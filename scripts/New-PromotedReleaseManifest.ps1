[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$CoordinatedReleaseManifest,
    [Parameter(Mandatory)][string]$TargetRegistry,
    [Parameter(Mandatory)][string]$ApiRepository,
    [Parameter(Mandatory)][string]$MigrationRepository,
    [Parameter(Mandatory)][string]$FrontendRepository,
    [Parameter(Mandatory)][string]$ApiDigest,
    [Parameter(Mandatory)][string]$MigrationDigest,
    [Parameter(Mandatory)][string]$FrontendDigest,
    [Parameter(Mandatory)][string]$BackendProvenanceReference,
    [Parameter(Mandatory)][string]$MigrationProvenanceReference,
    [Parameter(Mandatory)][string]$FrontendProvenanceReference,
    [Parameter(Mandatory)][string]$RunIdentity,
    [Parameter(Mandatory)][string]$OutputPath
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'DeploymentC4.Common.ps1')
$source = Read-DeploymentJson $CoordinatedReleaseManifest
Assert-CoordinatedReleaseManifest $source
if ($TargetRegistry -notmatch '^[a-z0-9]+\.azurecr\.io$') { throw 'TargetRegistry is not an ACR login server.' }
foreach ($item in @(
    @{ Name = 'API'; Digest = $ApiDigest },
    @{ Name = 'migration'; Digest = $MigrationDigest },
    @{ Name = 'Frontend'; Digest = $FrontendDigest })) {
    Assert-Sha256Digest $item.Digest "$($item.Name) ACR digest"
}
foreach ($repository in @($ApiRepository, $MigrationRepository, $FrontendRepository)) {
    if ($repository -match '(^|/)(latest|main|stable)$' -or [string]::IsNullOrWhiteSpace($repository)) {
        throw 'A promoted target repository is mutable or empty.'
    }
}

function Component([string]$repository, [string]$targetDigest, $component, $image,
    [string]$sbomHash, [string]$scanHash, [string]$provenance) {
    return [ordered]@{
        source = [ordered]@{
            repository = $component.repository
            commit = $component.commit
            digest = $image.digest
            archiveSha256 = $image.archiveSha256
        }
        target = [ordered]@{
            repository = $repository
            digest = $targetDigest
            immutableReference = "$TargetRegistry/$repository@$targetDigest"
            sourceDigestPreserved = $image.digest -eq $targetDigest
        }
        evidence = [ordered]@{
            sbomSha256 = $sbomHash
            scanSha256 = $scanHash
            provenanceReference = $provenance
        }
    }
}

$manifest = [ordered]@{
    schemaVersion = 1
    coordinatedVersion = $source.coordinatedVersion
    promotion = [ordered]@{
        timestampUtc = [DateTimeOffset]::UtcNow.ToString('O')
        runIdentity = $RunIdentity
        targetRegistry = $TargetRegistry
    }
    components = [ordered]@{
        api = Component $ApiRepository $ApiDigest $source.backend $source.backend.image `
            $source.backend.sbom.sha256 $source.backend.vulnerabilityScan.reportSha256 $BackendProvenanceReference
        migration = Component $MigrationRepository $MigrationDigest $source.backend $source.backend.migration.image `
            $source.backend.migration.image.sbomSha256 $source.backend.migration.image.scanReportSha256 $MigrationProvenanceReference
        frontend = Component $FrontendRepository $FrontendDigest $source.frontend $source.frontend.image `
            $source.frontend.sbom.sha256 $source.frontend.vulnerabilityScan.reportSha256 $FrontendProvenanceReference
    }
}
Assert-PromotedReleaseManifest $manifest
Write-JsonNoBom $manifest $OutputPath
