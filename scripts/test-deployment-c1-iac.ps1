[CmdletBinding()]
param(
    [string]$BicepPath = "bicep"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$infra = Join-Path $root "infra"
$temporaryRoot = Join-Path ([IO.Path]::GetTempPath()) ("novelverse-c1-iac-" + [Guid]::NewGuid().ToString("N"))

function Assert-True {
    param([bool]$Condition, [string]$Message)
    if (-not $Condition) { throw $Message }
}

function ConvertTo-IPv4Number {
    param([string]$Address)
    $bytes = [Net.IPAddress]::Parse($Address).GetAddressBytes()
    Assert-True ($bytes.Length -eq 4) "Only IPv4 example networks are supported."
    [Array]::Reverse($bytes)
    return [BitConverter]::ToUInt32($bytes, 0)
}

function Get-CidrRange {
    param([string]$Cidr)
    Assert-True ($Cidr -match '^(?<address>(?:\d{1,3}\.){3}\d{1,3})/(?<prefix>\d{1,2})$') "Invalid CIDR: $Cidr"
    $prefix = [int]$Matches.prefix
    Assert-True ($prefix -ge 0 -and $prefix -le 32) "Invalid CIDR prefix: $Cidr"
    $address = ConvertTo-IPv4Number $Matches.address
    $mask = if ($prefix -eq 0) { [uint32]0 } else { [uint32]::MaxValue -shl (32 - $prefix) }
    $start = $address -band $mask
    $size = [uint64]1 -shl (32 - $prefix)
    return [pscustomobject]@{ Start = [uint64]$start; End = [uint64]$start + $size - 1; Prefix = $prefix }
}

function Get-ParameterLiteral {
    param([string]$Content, [string]$Name)
    $match = [regex]::Match($Content, "(?m)^param\s+$([regex]::Escape($Name))\s*=\s*'([^']*)'\s*$")
    Assert-True $match.Success "Missing string parameter $Name."
    return $match.Groups[1].Value
}

function Get-IntegerParameter {
    param([string]$Content, [string]$Name)
    $match = [regex]::Match($Content, "(?m)^param\s+$([regex]::Escape($Name))\s*=\s*(\d+)\s*$")
    Assert-True $match.Success "Missing integer parameter $Name."
    return [int]$match.Groups[1].Value
}

function Get-BooleanParameter {
    param([string]$Content, [string]$Name)
    $match = [regex]::Match($Content, "(?m)^param\s+$([regex]::Escape($Name))\s*=\s*(true|false)\s*$")
    Assert-True $match.Success "Missing Boolean parameter $Name."
    return $match.Groups[1].Value -eq "true"
}

try {
    New-Item -ItemType Directory -Path $temporaryRoot -Force | Out-Null
    $previousBootstrapPassword = [Environment]::GetEnvironmentVariable("NOVELVERSE_POSTGRES_ADMIN_PASSWORD", "Process")
    [Environment]::SetEnvironmentVariable(
        "NOVELVERSE_POSTGRES_ADMIN_PASSWORD",
        "STATIC-VALIDATION-NON-DEPLOYABLE-VALUE",
        "Process")

    $requiredFiles = @(
        "main.bicep",
        "bicepconfig.json",
        "modules/acr.bicep",
        "modules/container-app-environment.bicep",
        "modules/logging.bicep",
        "modules/network.bicep",
        "environments/development.bicepparam",
        "environments/beta.bicepparam"
    )
    foreach ($relative in $requiredFiles) {
        Assert-True (Test-Path (Join-Path $infra $relative)) "Missing IaC file: $relative"
    }

    $mainOutput = Join-Path $temporaryRoot "main.json"
    & $BicepPath build (Join-Path $infra "main.bicep") --outfile $mainOutput
    if ($LASTEXITCODE -ne 0) { throw "Bicep main template compilation failed." }

    foreach ($environment in @("development", "beta")) {
        $source = Join-Path $infra "environments\$environment.bicepparam"
        $output = Join-Path $temporaryRoot "$environment.parameters.json"
        & $BicepPath build-params $source --outfile $output
        if ($LASTEXITCODE -ne 0) { throw "Bicep parameter compilation failed for $environment." }

        $content = Get-Content -Raw -LiteralPath $source
        $vnet = Get-CidrRange (Get-ParameterLiteral $content "virtualNetworkAddressPrefix")
        $subnets = @(
            Get-CidrRange (Get-ParameterLiteral $content "acaInfrastructureSubnetPrefix")
            Get-CidrRange (Get-ParameterLiteral $content "dataSubnetPrefix")
            Get-CidrRange (Get-ParameterLiteral $content "privateEndpointSubnetPrefix")
        )
        foreach ($subnet in $subnets) {
            Assert-True ($subnet.Start -ge $vnet.Start -and $subnet.End -le $vnet.End) "$environment subnet is outside its VNet."
        }
        for ($left = 0; $left -lt $subnets.Count; $left++) {
            for ($right = $left + 1; $right -lt $subnets.Count; $right++) {
                Assert-True ($subnets[$left].End -lt $subnets[$right].Start -or $subnets[$right].End -lt $subnets[$left].Start) "$environment subnets overlap."
            }
        }
        Assert-True ($subnets[0].Prefix -le 27) "$environment ACA subnet must be /27 or larger."

        $application = Get-ParameterLiteral $content "applicationName"
        Assert-True ($application -match '^[a-z][a-z0-9-]{1,19}$') "$environment application name is not Azure-name safe."
        $suffix = Get-ParameterLiteral $content "resourceSuffix"
        Assert-True ($suffix -match '^[a-z0-9]{3,10}$') "$environment resource suffix is not Azure-name safe."
        Assert-True ((Get-ParameterLiteral $content "location") -eq 'replace-with-approved-region') "$environment example must not invent an Azure region."
        Assert-True ((Get-ParameterLiteral $content "customDomainName") -eq '') "$environment example must not invent a DNS domain."
        $acrSku = Get-ParameterLiteral $content "acrSku"
        $retentionEnabled = Get-BooleanParameter $content "enableAcrUntaggedRetention"
        $retentionDays = Get-IntegerParameter $content "acrUntaggedRetentionDays"
        Assert-True ($acrSku -eq 'Standard') "$environment Beta-safe ACR default must be Standard."
        Assert-True (-not $retentionEnabled -and $retentionDays -eq 0) "$environment example must not enable an unapproved retention policy."

        $profile = Get-ParameterLiteral $content "acaWorkloadProfileType"
        $profileMinimum = Get-IntegerParameter $content "dedicatedProfileMinimumCount"
        $profileMaximum = Get-IntegerParameter $content "dedicatedProfileMaximumCount"
        Assert-True ($profile -eq 'Consumption' -and $profileMinimum -eq 0 -and $profileMaximum -eq 0) "$environment example must use the minimum Consumption profile."

        $automaticCertificate = Get-BooleanParameter $content "useAutomaticCertificate"
        $domain = Get-ParameterLiteral $content "customDomainName"
        Assert-True (-not $automaticCertificate -and [string]::IsNullOrEmpty($domain)) "$environment example must not request an unapproved certificate or domain."
    }

    $compiled = Get-Content -Raw -LiteralPath $mainOutput | ConvertFrom-Json
    $templateText = Get-Content -Raw -LiteralPath $mainOutput
    $resourceTypes = @($compiled.resources | ForEach-Object type)
    foreach ($requiredType in @(
        "Microsoft.Network/virtualNetworks",
        "Microsoft.ContainerRegistry/registries",
        "Microsoft.OperationalInsights/workspaces",
        "Microsoft.App/managedEnvironments"
    )) {
        Assert-True ($resourceTypes -contains "Microsoft.Resources/deployments") "Main template must compose modules as nested deployments."
        Assert-True ($templateText -match [regex]::Escape($requiredType)) "Compiled template is missing $requiredType."
    }

    Assert-True ($templateText -match '"adminUserEnabled"\s*:\s*false') "ACR admin access must be disabled."
    Assert-True ($templateText -match '"anonymousPullEnabled"\s*:\s*false') "ACR anonymous pull must be disabled."
    Assert-True ($templateText -match '"publicNetworkAccess"\s*:\s*"Enabled"') "C1 must explicitly declare its authenticated public endpoint decision."
    Assert-True ($templateText -match 'Microsoft\.App/environments') "ACA subnet delegation is missing."
    Assert-True ($templateText -match 'Microsoft\.DBforPostgreSQL/flexibleServers') "Future PostgreSQL subnet delegation is missing."
    Assert-True ($templateText -match '"infrastructureSubnetId"') "ACA environment is not bound to the infrastructure subnet."
    Assert-True ($templateText -match '"destination"\s*:\s*"log-analytics"') "ACA platform-log destination is missing."
    Assert-True ($templateText -match '"internal"\s*:\s*false') "C1 external ACA environment contract is missing."
    Assert-True ($templateText -match 'novelverse-api' -and $templateText -match 'novelverse-migrations' -and $templateText -match 'novelverse-web') "Canonical ACR repository names are missing."
    Assert-True ($templateText -match '<repository>@sha256:<digest>') "Immutable digest contract is missing."
    Assert-True ($templateText -notmatch '(?i):latest\b') "Mutable latest image references are prohibited."
    Assert-True ($templateText -match 'Microsoft\.Insights/components') "Cumulative C4 Application Insights output is missing."
    Assert-True ($templateText -notmatch 'Microsoft\.Network/dnsZones') "DNS resources require an approved domain and belong to Deployment C3."
    Assert-True ($templateText -notmatch 'Microsoft\.App/managedCertificates') "Certificates require an approved domain and belong to Deployment C3."

    $allSource = (Get-ChildItem -Path $infra -Recurse -File | ForEach-Object { Get-Content -Raw -LiteralPath $_.FullName }) -join "`n"
    Assert-True ($allSource -notmatch '(?i)(AccountKey=|SharedAccessSignature=|clientSecret\s*=\s*["''][^"'']+|subscriptionId\s*=\s*["''][^"'']+|tenantId\s*=\s*["''][^"'']+|BEGIN (RSA |EC )?PRIVATE KEY)') "IaC contains a secret-like or cloud-identity literal."

    $outputNames = @($compiled.outputs.PSObject.Properties.Name)
    Assert-True (-not ($outputNames | Where-Object { $_ -match '(?i)(secretValue|password|keyValue|credential|token)' })) "A template output has a secret-value-like name."

    [pscustomobject]@{
        result = "PASS"
        bicepCompile = $true
        parameterFiles = 2
        requiredResourceTypes = 4
        secureAcr = $true
        cidrExamples = "valid/non-overlapping"
        immutableArtifactContract = $true
        cumulativeC1Regression = $true
        secretLikeLiterals = 0
    } | ConvertTo-Json
}
finally {
    [Environment]::SetEnvironmentVariable(
        "NOVELVERSE_POSTGRES_ADMIN_PASSWORD",
        $previousBootstrapPassword,
        "Process")
    if (Test-Path $temporaryRoot) {
        Remove-Item -LiteralPath $temporaryRoot -Recurse -Force
    }
}
