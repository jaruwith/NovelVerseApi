Set-StrictMode -Version Latest

function Read-DeploymentJson {
    param([Parameter(Mandatory)][string]$Path)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "Required JSON file is missing: $Path" }
    try { return Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json }
    catch { throw "JSON file is invalid: $Path" }
}

function Assert-Sha256Digest {
    param([Parameter(Mandatory)][string]$Value, [Parameter(Mandatory)][string]$Name)
    if ($Value -notmatch '^sha256:[a-f0-9]{64}$') { throw "$Name must be an immutable SHA-256 digest." }
}

function Assert-FileSha256 {
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$Expected, [Parameter(Mandatory)][string]$Name)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "$Name is missing." }
    $actual = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -ne $Expected) { throw "$Name SHA-256 does not match the approved component manifest." }
}

function Get-StringSha256 {
    param([Parameter(Mandatory)][string]$Value)
    $bytes = [Text.Encoding]::UTF8.GetBytes($Value)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash($bytes)) -replace '-', '').ToLowerInvariant() }
    finally { $sha.Dispose(); [Array]::Clear($bytes, 0, $bytes.Length) }
}

function Get-DeploymentSourceSha256 {
    param([Parameter(Mandatory)][string]$RepositoryRoot)
    $paths = @(
        Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'infra') -Recurse -File |
            Where-Object { $_.Extension -in @('.bicep', '.bicepparam', '.json') }
        Get-Item -LiteralPath (Join-Path $RepositoryRoot 'scripts/DeploymentC4.Common.ps1')
        Get-Item -LiteralPath (Join-Path $RepositoryRoot 'scripts/Invoke-BetaRollout.ps1')
        Get-Item -LiteralPath (Join-Path $RepositoryRoot 'scripts/Test-DeployedBeta.ps1')
    ) | Sort-Object FullName
    $rootPath = [IO.Path]::GetFullPath($RepositoryRoot).TrimEnd('\', '/')
    $rootPrefix = $rootPath + [IO.Path]::DirectorySeparatorChar
    $pathComparison = if ([IO.Path]::DirectorySeparatorChar -eq '\') {
        [StringComparison]::OrdinalIgnoreCase
    } else {
        [StringComparison]::Ordinal
    }
    $lines = foreach ($path in $paths) {
        $fullPath = [IO.Path]::GetFullPath($path.FullName)
        if (-not $fullPath.StartsWith($rootPrefix, $pathComparison)) {
            throw "Deployment source path escaped the repository root: $($path.FullName)"
        }
        $relative = $fullPath.Substring($rootPrefix.Length).Replace('\', '/')
        "$relative`t$((Get-FileHash -LiteralPath $path.FullName -Algorithm SHA256).Hash.ToLowerInvariant())"
    }
    return Get-StringSha256 ($lines -join "`n")
}

function Get-Ipv4Range {
    param([Parameter(Mandatory)][string]$Prefix)
    if ($Prefix -notmatch '^([^/]+)/([0-9]|[12][0-9]|3[0-2])$') { throw "Invalid IPv4 CIDR: $Prefix" }
    $address = $null
    if (-not [Net.IPAddress]::TryParse($Matches[1], [ref]$address) -or
        $address.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork) { throw "Invalid IPv4 CIDR: $Prefix" }
    $length = [int]$Matches[2]
    $bytes = $address.GetAddressBytes(); [Array]::Reverse($bytes)
    $value = [BitConverter]::ToUInt32($bytes, 0)
    $mask64 = if ($length -eq 0) { [uint64]0 } else {
        (([uint64]4294967295) -shl (32 - $length)) -band [uint64]4294967295
    }
    $mask = [uint32]$mask64
    $start = [uint32]($value -band $mask)
    $end = [uint32]([uint64]$start + ([uint64]1 -shl (32 - $length)) - 1)
    return [pscustomobject]@{ Start = [uint64]$start; End = [uint64]$end; Length = $length }
}

function Assert-CoordinatedReleaseManifest {
    param([Parameter(Mandatory)]$Manifest)
    if ($Manifest.schemaVersion -ne 1 -or $Manifest.coordinatedVersion -notmatch '^v\d+\.\d+\.\d+' -or
        $Manifest.backend.component -ne 'backend' -or $Manifest.frontend.component -ne 'frontend') {
        throw 'The coordinated release manifest identity is invalid.'
    }
    foreach ($component in @($Manifest.backend, $Manifest.frontend)) {
        if ($component.commit -notmatch '^[a-f0-9]{40}$' -or $component.image.tag -ne $component.commit) {
            throw 'A coordinated component commit/tag identity is mutable or malformed.'
        }
        Assert-Sha256Digest $component.image.digest "$($component.component) source image digest"
        foreach ($hash in @($component.image.archiveSha256, $component.sbom.sha256,
                $component.vulnerabilityScan.reportSha256)) {
            if ($hash -notmatch '^[a-f0-9]{64}$') { throw 'A coordinated component evidence hash is malformed.' }
        }
    }
    if (-not $Manifest.backend.migration) { throw 'The coordinated release has no migration identity.' }
    Assert-Sha256Digest $Manifest.backend.migration.image.digest 'migration source image digest'
}

function Assert-PromotedReleaseManifest {
    param([Parameter(Mandatory)]$Manifest)
    if ($Manifest.schemaVersion -ne 1 -or $Manifest.coordinatedVersion -notmatch '^v\d+\.\d+\.\d+' -or
        $Manifest.promotion.targetRegistry -notmatch '^[a-z0-9]+\.azurecr\.io$') {
        throw 'The promoted release header is invalid.'
    }
    foreach ($name in @('api', 'migration', 'frontend')) {
        $component = $Manifest.components.$name
        if (-not $component -or $component.source.commit -notmatch '^[a-f0-9]{40}$') {
            throw "Promoted component '$name' is missing or malformed."
        }
        Assert-Sha256Digest $component.source.digest "$name source digest"
        Assert-Sha256Digest $component.target.digest "$name target digest"
        $expectedReference = "$($Manifest.promotion.targetRegistry)/$($component.target.repository)@$($component.target.digest)"
        if ($component.target.immutableReference -ne $expectedReference) {
            throw "Promoted component '$name' is not bound to its exact ACR digest."
        }
        if ([string]::IsNullOrWhiteSpace($component.evidence.provenanceReference)) {
            throw "Promoted component '$name' has no provenance reference."
        }
    }
}

function Assert-BetaCloudBinding {
    param([Parameter(Mandatory)]$Binding, [switch]$RequirePlan, [switch]$RequireApply,
        [switch]$RequirePromotedRelease)
    if ($Binding.schemaVersion -ne 1 -or $Binding.environment -ne 'Beta') {
        throw 'Cloud binding must explicitly identify schemaVersion 1 and environment Beta.'
    }
    foreach ($property in @('subscriptionId', 'resourceGroup', 'region', 'alertActionGroupResourceId',
            'approvedSourceReleaseManifestSha256')) {
        if ([string]::IsNullOrWhiteSpace([string]$Binding.$property)) { throw "Cloud binding is missing $property." }
    }
    $subscriptionGuid = [Guid]::Empty
    if (-not [Guid]::TryParseExact([string]$Binding.subscriptionId, 'D', [ref]$subscriptionGuid) -or
        $Binding.approvedSourceReleaseManifestSha256 -notmatch '^[a-f0-9]{64}$') {
        throw 'Cloud binding subscription or release-manifest identity is malformed.'
    }
    foreach ($identity in @($Binding.oidc.clientId, $Binding.oidc.tenantId, $Binding.oidc.principalId,
            $Binding.identities.apiPrincipalId, $Binding.identities.migrationPrincipalId,
            $Binding.identities.frontendPrincipalId)) {
        $identityGuid = [Guid]::Empty
        if (-not [Guid]::TryParseExact([string]$identity, 'D', [ref]$identityGuid)) {
            throw 'Cloud binding contains a malformed OIDC or workload identity.'
        }
    }
    if ($RequirePromotedRelease -and
        ([string]::IsNullOrWhiteSpace([string]$Binding.approvedPromotedReleaseManifestSha256) -or
         $Binding.approvedPromotedReleaseManifestSha256 -notmatch '^[a-f0-9]{64}$')) {
        throw 'Cloud binding has no approved promoted-release manifest identity.'
    }
    $baseUri = [Uri]$Binding.publicEndpoint.baseUrl
    if ($baseUri.Scheme -ne 'https' -or $baseUri.Host -ne $Binding.publicEndpoint.approvedHostname -or
        $baseUri.IsLoopback -or $baseUri.AbsolutePath -ne '/' -or $baseUri.Query -or $baseUri.Fragment -or
        -not $baseUri.IsDefaultPort -or $baseUri.Host -match '(^|[.-])(prod|production)([.-]|$)') {
        throw 'Beta public endpoint must be an exact approved non-Production HTTPS hostname.'
    }
    if ($Binding.publicEndpoint.useAutomaticCertificate -ne $false) {
        throw 'Automatic certificates are not implemented by Deployment C; an approved existing certificate is required.'
    }
    $hasDomain = -not [string]::IsNullOrWhiteSpace([string]$Binding.publicEndpoint.customDomainName)
    $hasCertificate = -not [string]::IsNullOrWhiteSpace([string]$Binding.publicEndpoint.customDomainCertificateResourceId)
    if ($hasDomain -ne $hasCertificate -or ($hasDomain -and
            $Binding.publicEndpoint.customDomainName -ne $Binding.publicEndpoint.approvedHostname)) {
        throw 'Custom domain and existing certificate binding must be supplied together for the approved hostname.'
    }
    if ($Binding.acr.loginServer -notmatch '^[a-z0-9]+\.azurecr\.io$' -or
        $Binding.acr.repositories.api -ne 'novelverse-api' -or
        $Binding.acr.repositories.migration -ne 'novelverse-migrations' -or
        $Binding.acr.repositories.frontend -ne 'novelverse-web') {
        throw 'Cloud binding ACR identity or repositories are invalid.'
    }
    foreach ($value in @($Binding.containerApps.environmentName, $Binding.containerApps.apiAppName,
            $Binding.containerApps.frontendAppName, $Binding.containerApps.migrationJobName,
            $Binding.containerApps.routeConfigName, $Binding.keyVault.runtimeName,
            $Binding.keyVault.migrationName, $Binding.postgresql.serverName,
            $Binding.postgresql.databaseName, $Binding.identities.apiPrincipalId,
            $Binding.identities.migrationPrincipalId, $Binding.identities.frontendPrincipalId)) {
        if ([string]::IsNullOrWhiteSpace([string]$value)) { throw 'Cloud binding contains an empty required resource identity.' }
    }
    if ($Binding.resourceSuffix -notmatch '^[a-z0-9]{3,10}$') { throw 'Cloud binding resource suffix is invalid.' }
    $baseName = "novelverse-beta-$($Binding.resourceSuffix)"
    $expected = @{
        registry = "novelversebeta$($Binding.resourceSuffix)acr"
        environment = "$baseName-aca"
        api = "$baseName-api"
        frontend = "$baseName-web"
        migration = "novel-beta-$($Binding.resourceSuffix)-mig"
        route = "rnovelversebeta$($Binding.resourceSuffix)route"
        runtimeVault = "novelvebeta$($Binding.resourceSuffix)rkv"
        migrationVault = "novelvebeta$($Binding.resourceSuffix)mkv"
        postgres = "$baseName-pg"
        appInsights = "$baseName-appi"
    }
    if ($Binding.acr.name -ne $expected.registry -or
        $Binding.containerApps.environmentName -ne $expected.environment -or
        $Binding.containerApps.apiAppName -ne $expected.api -or
        $Binding.containerApps.frontendAppName -ne $expected.frontend -or
        $Binding.containerApps.migrationJobName -ne $expected.migration -or
        $Binding.containerApps.routeConfigName -ne $expected.route -or
        $Binding.keyVault.runtimeName -ne $expected.runtimeVault -or
        $Binding.keyVault.migrationName -ne $expected.migrationVault -or
        $Binding.postgresql.serverName -ne $expected.postgres -or
        $Binding.observability.applicationInsightsName -ne $expected.appInsights) {
        throw 'Explicit resource identities do not match the deterministic Bicep naming contract.'
    }
    $vnet = Get-Ipv4Range $Binding.network.virtualNetworkAddressPrefix
    $subnets = @(
        Get-Ipv4Range $Binding.network.acaInfrastructureSubnetPrefix
        Get-Ipv4Range $Binding.network.dataSubnetPrefix
        Get-Ipv4Range $Binding.network.privateEndpointSubnetPrefix
    )
    if ($subnets[0].Length -gt 27 -or $subnets[1].Length -gt 28) {
        throw 'ACA and PostgreSQL subnet prefixes are smaller than the approved minimums.'
    }
    foreach ($subnet in $subnets) {
        if ($subnet.Start -lt $vnet.Start -or $subnet.End -gt $vnet.End) {
            throw 'A subnet prefix falls outside the approved virtual network.'
        }
    }
    for ($i = 0; $i -lt $subnets.Count; $i++) {
        for ($j = $i + 1; $j -lt $subnets.Count; $j++) {
            if ($subnets[$i].Start -le $subnets[$j].End -and $subnets[$j].Start -le $subnets[$i].End) {
                throw 'Approved subnet prefixes overlap.'
            }
        }
    }
    if ($Binding.platform.acrSku -notin @('Standard', 'Premium') -or
        $Binding.platform.acaWorkloadProfileType -notin @('Consumption', 'D4') -or
        $Binding.platform.logAnalyticsRetentionInDays -lt 0 -or
        $Binding.media.storageAccountName -notmatch '^[a-z0-9]{3,24}$' -or
        $Binding.observability.samplingRatio -notin @('0.05', '0.1', '0.25')) {
        throw 'Cloud binding platform, media, or observability parameters are invalid.'
    }
    if ($Binding.postgresql.backupRetentionDays -lt $Binding.postgresql.minimumBackupRetentionDays) {
        throw 'Desired PostgreSQL backup retention is below the approved rollout minimum.'
    }
    $requiredRuntimeSecrets = @('database-runtime-connection', 'jwt-signing-key',
        'notifications-cursor-current', 'application-insights-connection')
    foreach ($secret in $requiredRuntimeSecrets) {
        if ($secret -notin @($Binding.keyVault.runtimeSecretNames)) { throw "Runtime Key Vault binding is missing '$secret'." }
    }
    if ('database-migration-connection' -notin @($Binding.keyVault.migrationSecretNames)) {
        throw 'Migration Key Vault binding is missing database-migration-connection.'
    }
    if ($Binding.postgresql.minimumBackupRetentionDays -lt 7 -or
        $Binding.postgresql.requirePointInTimeRestore -ne $true) {
        throw 'PostgreSQL backup/PITR gate is incomplete.'
    }
    $actionGroupPattern = '^/subscriptions/' + [regex]::Escape([string]$Binding.subscriptionId) +
        '/resourceGroups/[^/]+/providers/Microsoft\.Insights/actionGroups/[^/]+$'
    if ([string]$Binding.alertActionGroupResourceId -notmatch $actionGroupPattern) {
        throw 'Alert action group is not an exact resource in the approved subscription.'
    }
    if ($RequirePlan -and $Binding.authorization.planApproved -ne $true) {
        throw 'The protected cloud binding does not authorize a plan/what-if.'
    }
    if ($RequireApply -and ($Binding.authorization.applyApproved -ne $true -or
            [string]::IsNullOrWhiteSpace([string]$Binding.authorization.approvedBy) -or
            [string]::IsNullOrWhiteSpace([string]$Binding.authorization.approvedAtUtc))) {
        throw 'The protected cloud binding does not authorize an apply.'
    }
}

function Assert-AzureAccountBinding {
    param([Parameter(Mandatory)]$Binding)
    $accountJson = & az account show --output json 2>$null
    if ($LASTEXITCODE -ne 0) { throw 'Azure CLI authentication is unavailable.' }
    $account = $accountJson | ConvertFrom-Json
    if ($account.id -ne $Binding.subscriptionId -or $account.tenantId -ne $Binding.oidc.tenantId -or
        $account.user.type -ne 'servicePrincipal' -or $account.user.name -ne $Binding.oidc.clientId) {
        throw 'Authenticated Azure subscription, tenant, or OIDC client does not match the approved binding.'
    }
    $actualPrincipal = (& az ad sp show --id $Binding.oidc.clientId --query id --output tsv 2>$null).Trim()
    if ($LASTEXITCODE -ne 0 -or $actualPrincipal -ne $Binding.oidc.principalId) {
        throw 'Authenticated OIDC service-principal object does not match the approved binding.'
    }
    $assignments = @((& az role assignment list --subscription $Binding.subscriptionId `
        --assignee $Binding.oidc.principalId --all --output json) | ConvertFrom-Json)
    $prohibited = @('Owner', 'Contributor', 'User Access Administrator', 'Key Vault Administrator',
        'Key Vault Secrets User', 'Key Vault Secrets Officer')
    if ($LASTEXITCODE -ne 0 -or @($assignments | Where-Object { $_.roleDefinitionName -in $prohibited }).Count -gt 0) {
        throw 'The deployment OIDC principal has a prohibited broad or secret-reading role.'
    }
}

function Write-JsonNoBom {
    param([Parameter(Mandatory)]$Value, [Parameter(Mandatory)][string]$Path, [int]$Depth = 20)
    $parent = Split-Path -Parent $Path
    if ($parent) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
    [IO.File]::WriteAllText([IO.Path]::GetFullPath($Path),
        ($Value | ConvertTo-Json -Depth $Depth), [Text.UTF8Encoding]::new($false))
}
