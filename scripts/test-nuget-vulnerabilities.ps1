[CmdletBinding()]
param(
    [string]$ReportPath
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$reportText = if ($ReportPath) {
    if (-not (Test-Path -LiteralPath $ReportPath -PathType Leaf)) {
        throw "The supplied NuGet vulnerability report does not exist."
    }
    Get-Content -LiteralPath $ReportPath -Raw
}
else {
    $generated = & dotnet list (Join-Path $root "NovelVerseApi.slnx") package `
        --vulnerable --include-transitive --format json
    if ($LASTEXITCODE -ne 0) {
        throw "NuGet vulnerability report generation failed."
    }
    $generated
}

try {
    $report = ($reportText | Out-String) | ConvertFrom-Json
}
catch {
    throw "NuGet vulnerability report was not valid JSON."
}

$findings = @()
foreach ($project in @($report.projects)) {
    foreach ($framework in @($project.frameworks)) {
        foreach ($package in @($framework.topLevelPackages) + @($framework.transitivePackages)) {
            if ($null -ne $package -and @($package.vulnerabilities).Count -gt 0) {
                $findings += [pscustomobject]@{
                    project = $project.path
                    framework = $framework.framework
                    package = $package.id
                    resolvedVersion = $package.resolvedVersion
                    vulnerabilityCount = @($package.vulnerabilities).Count
                }
            }
        }
    }
}

if ($findings.Count -gt 0) {
    Write-Output ($findings | Format-Table -AutoSize | Out-String)
    throw "NuGet direct/transitive vulnerability gate failed with $($findings.Count) affected package entries."
}

Write-Output "NuGet direct/transitive vulnerability gate PASS (0 affected packages)."
