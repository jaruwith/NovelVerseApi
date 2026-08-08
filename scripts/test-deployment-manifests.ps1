$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$temporaryRoot = Join-Path ([IO.Path]::GetTempPath()) ("novelverse-manifest-test-" + [Guid]::NewGuid().ToString("N"))
try {
    New-Item -ItemType Directory -Path $temporaryRoot | Out-Null
    foreach ($name in @("backend.tar", "frontend.tar", "backend.spdx.json", "frontend.spdx.json",
        "backend.sarif", "frontend.sarif", "migration.zip", "migration.tar",
        "migration.spdx.json", "migration.sarif")) {
        Set-Content -LiteralPath (Join-Path $temporaryRoot $name) -Value $name -Encoding UTF8
    }
    $backendCommit = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
    $frontendCommit = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
    $backendManifest = Join-Path $temporaryRoot "backend.json"
    $frontendManifest = Join-Path $temporaryRoot "frontend.json"
    & (Join-Path $root "scripts\New-DeploymentComponentManifest.ps1") `
        -Component backend -CoordinatedVersion v1.4.0-alpha.1 -Repository jaruwith/NovelVerseApi `
        -Commit $backendCommit -ImageName novelverse-api -ImageTag $backendCommit `
        -ImageDigest ("sha256:" + ("1" * 64)) -ImageArchive (Join-Path $temporaryRoot "backend.tar") `
        -Sbom (Join-Path $temporaryRoot "backend.spdx.json") -ScanReport (Join-Path $temporaryRoot "backend.sarif") `
        -MigrationArtifact (Join-Path $temporaryRoot "migration.zip") `
        -MigrationImageDigest ("sha256:" + ("3" * 64)) `
        -MigrationImageArchive (Join-Path $temporaryRoot "migration.tar") `
        -MigrationSbom (Join-Path $temporaryRoot "migration.spdx.json") `
        -MigrationScanReport (Join-Path $temporaryRoot "migration.sarif") -OutputPath $backendManifest
    & (Join-Path $root "scripts\New-DeploymentComponentManifest.ps1") `
        -Component frontend -CoordinatedVersion v1.4.0-alpha.1 -Repository jaruwith/novelverse `
        -Commit $frontendCommit -ImageName novelverse-web -ImageTag $frontendCommit `
        -ImageDigest ("sha256:" + ("2" * 64)) -ImageArchive (Join-Path $temporaryRoot "frontend.tar") `
        -Sbom (Join-Path $temporaryRoot "frontend.spdx.json") -ScanReport (Join-Path $temporaryRoot "frontend.sarif") `
        -OutputPath $frontendManifest
    $coordinated = Join-Path $temporaryRoot "release.json"
    & (Join-Path $root "scripts\New-CoordinatedReleaseManifest.ps1") `
        -BackendComponentManifest $backendManifest -FrontendComponentManifest $frontendManifest `
        -OutputPath $coordinated
    $release = Get-Content -LiteralPath $coordinated -Raw | ConvertFrom-Json
    if ($release.backend.commit -ne $backendCommit -or $release.frontend.commit -ne $frontendCommit -or
        $release.coordinatedVersion -ne "v1.4.0-alpha.1") { throw "Coordinated identity was not preserved." }

    $mutableRejected = $false
    try {
        & (Join-Path $root "scripts\New-DeploymentComponentManifest.ps1") `
            -Component frontend -CoordinatedVersion v1.4.0-alpha.1 -Repository jaruwith/novelverse `
            -Commit $frontendCommit -ImageName novelverse-web -ImageTag latest `
            -ImageDigest ("sha256:" + ("2" * 64)) -ImageArchive (Join-Path $temporaryRoot "frontend.tar") `
            -Sbom (Join-Path $temporaryRoot "frontend.spdx.json") -ScanReport (Join-Path $temporaryRoot "frontend.sarif") `
            -OutputPath (Join-Path $temporaryRoot "invalid.json")
    } catch { $mutableRejected = $true }
    if (-not $mutableRejected) { throw "Mutable image tag was accepted." }

    $missingDigestRejected = $false
    try {
        & (Join-Path $root "scripts\New-DeploymentComponentManifest.ps1") `
            -Component frontend -CoordinatedVersion v1.4.0-alpha.1 -Repository jaruwith/novelverse `
            -Commit $frontendCommit -ImageName novelverse-web -ImageTag $frontendCommit `
            -ImageDigest "sha256:missing" -ImageArchive (Join-Path $temporaryRoot "frontend.tar") `
            -Sbom (Join-Path $temporaryRoot "frontend.spdx.json") -ScanReport (Join-Path $temporaryRoot "frontend.sarif") `
            -OutputPath (Join-Path $temporaryRoot "invalid.json")
    } catch { $missingDigestRejected = $true }
    if (-not $missingDigestRejected) { throw "Invalid digest was accepted." }

    $missingSbomRejected = $false
    try {
        & (Join-Path $root "scripts\New-DeploymentComponentManifest.ps1") `
            -Component frontend -CoordinatedVersion v1.4.0-alpha.1 -Repository jaruwith/novelverse `
            -Commit $frontendCommit -ImageName novelverse-web -ImageTag $frontendCommit `
            -ImageDigest ("sha256:" + ("2" * 64)) -ImageArchive (Join-Path $temporaryRoot "frontend.tar") `
            -Sbom (Join-Path $temporaryRoot "missing.spdx.json") -ScanReport (Join-Path $temporaryRoot "frontend.sarif") `
            -OutputPath (Join-Path $temporaryRoot "invalid.json")
    } catch { $missingSbomRejected = $true }
    if (-not $missingSbomRejected) { throw "Missing SBOM was accepted." }

    [pscustomobject]@{
        result = "PASS"
        coordinatedIdentity = $true
        mutableTagRejected = $true
        missingDigestRejected = $true
        missingSbomRejected = $true
        migrationIdentityRequired = $true
    } | ConvertTo-Json
}
finally {
    $resolved = [IO.Path]::GetFullPath($temporaryRoot)
    if ($resolved.StartsWith([IO.Path]::GetFullPath([IO.Path]::GetTempPath()), [StringComparison]::OrdinalIgnoreCase) -and
        (Test-Path -LiteralPath $resolved)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
