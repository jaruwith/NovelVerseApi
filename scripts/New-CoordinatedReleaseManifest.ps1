[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BackendComponentManifest,
    [Parameter(Mandatory)][string]$FrontendComponentManifest,
    [Parameter(Mandatory)][string]$OutputPath
)

$ErrorActionPreference = "Stop"
$backend = Get-Content -LiteralPath $BackendComponentManifest -Raw | ConvertFrom-Json
$frontend = Get-Content -LiteralPath $FrontendComponentManifest -Raw | ConvertFrom-Json

foreach ($component in @($backend, $frontend)) {
    if ($component.schemaVersion -ne 1 -or
        $component.commit -notmatch '^[a-f0-9]{40}$' -or
        $component.image.digest -notmatch '^sha256:[a-f0-9]{64}$' -or
        $component.image.tag -ne $component.commit -or
        $component.sbom.sha256 -notmatch '^[a-f0-9]{64}$' -or
        $component.vulnerabilityScan.reportSha256 -notmatch '^[a-f0-9]{64}$') {
        throw "A component manifest is incomplete, mutable, or malformed."
    }
}
if ($backend.component -ne "backend" -or $frontend.component -ne "frontend") {
    throw "The coordinated manifest requires one Backend and one Frontend component."
}
if ($backend.coordinatedVersion -ne $frontend.coordinatedVersion) {
    throw "Backend and Frontend coordinated versions do not match."
}
if (-not $backend.migration -or $backend.migration.artifactSha256 -notmatch '^[a-f0-9]{64}$' -or
    $backend.migration.image.digest -notmatch '^sha256:[a-f0-9]{64}$' -or
    $backend.migration.image.sbomSha256 -notmatch '^[a-f0-9]{64}$' -or
    $backend.migration.image.scanReportSha256 -notmatch '^[a-f0-9]{64}$') {
    throw "The coordinated release is missing its Backend migration artifact identity."
}

$coordinated = [ordered]@{
    schemaVersion = 1
    coordinatedVersion = $backend.coordinatedVersion
    backend = $backend
    frontend = $frontend
    approvalBoundary = "Coordinated approval binds these exact repository commits and artifact digests."
}
$parent = Split-Path -Parent $OutputPath
if ($parent) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
$json = $coordinated | ConvertTo-Json -Depth 12
[IO.File]::WriteAllText([IO.Path]::GetFullPath($OutputPath), $json, [Text.UTF8Encoding]::new($false))
