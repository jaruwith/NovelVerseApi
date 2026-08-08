[CmdletBinding()]
param([string]$ImageTag = "novelverse-api:deployment-b-promotion-proof")

$ErrorActionPreference = "Stop"
docker build --target runtime --tag $ImageTag .
if ($LASTEXITCODE -ne 0) { throw "Backend build-once image build failed." }
$before = docker image inspect $ImageTag --format "{{.Id}}"
try {
    & (Join-Path $PSScriptRoot "smoke-deployment-a-container.ps1") `
        -ImageTag $ImageTag -ContainerName "novelverse-api-deployment-b-dev" `
        -HostPort 5141 -RuntimeLogLevel Information -SkipBuild
    & (Join-Path $PSScriptRoot "smoke-deployment-a-container.ps1") `
        -ImageTag $ImageTag -ContainerName "novelverse-api-deployment-b-staging" `
        -HostPort 5142 -RuntimeLogLevel Warning -SkipBuild
    $after = docker image inspect $ImageTag --format "{{.Id}}"
    if ($before -ne $after) { throw "Backend image identity changed between environment runs." }
    Write-Output "Deployment B Backend build-once promotion proof PASS ($before)."
}
finally {
    docker image rm $ImageTag *> $null
}
