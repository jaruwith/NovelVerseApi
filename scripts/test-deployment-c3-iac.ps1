[CmdletBinding()]
param(
    [string]$BicepPath = "bicep",
    [switch]$SkipCompile
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$infra = Join-Path $root "infra"
$temporaryRoot = Join-Path ([IO.Path]::GetTempPath()) ("novelverse-c3-iac-" + [Guid]::NewGuid().ToString("N"))

function Assert-True([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
}

function Get-StringParameter([string]$Content, [string]$Name) {
    $match = [regex]::Match($Content, "(?m)^param\s+$([regex]::Escape($Name))\s*=\s*'([^']*)'\s*$")
    Assert-True $match.Success "Missing string parameter $Name."
    $match.Groups[1].Value
}

function Get-IntegerParameter([string]$Content, [string]$Name) {
    $match = [regex]::Match($Content, "(?m)^param\s+$([regex]::Escape($Name))\s*=\s*(\d+)\s*$")
    Assert-True $match.Success "Missing integer parameter $Name."
    [int]$match.Groups[1].Value
}

function Get-BooleanParameter([string]$Content, [string]$Name) {
    $match = [regex]::Match($Content, "(?m)^param\s+$([regex]::Escape($Name))\s*=\s*(true|false)\s*$")
    Assert-True $match.Success "Missing Boolean parameter $Name."
    $match.Groups[1].Value -eq "true"
}

function Test-ImageDigest([string]$Digest) {
    $Digest -cmatch '^sha256:[a-f0-9]{64}$'
}

function Resolve-Route([string]$Path) {
    if ($Path -eq "/api" -or $Path.StartsWith("/api/", [StringComparison]::OrdinalIgnoreCase)) { "api" }
    else { "frontend" }
}

try {
    New-Item -ItemType Directory -Path $temporaryRoot -Force | Out-Null
    $previousBootstrapPassword = [Environment]::GetEnvironmentVariable("NOVELVERSE_POSTGRES_ADMIN_PASSWORD", "Process")
    [Environment]::SetEnvironmentVariable("NOVELVERSE_POSTGRES_ADMIN_PASSWORD", "STATIC-VALIDATION-NON-DEPLOYABLE-VALUE", "Process")

    $required = @(
        "modules/api-container-app.bicep",
        "modules/frontend-container-app.bicep",
        "modules/http-route-config.bicep",
        "modules/media-storage.bicep",
        "environments/development.bicepparam",
        "environments/beta.bicepparam"
    )
    foreach ($relative in $required) {
        Assert-True (Test-Path (Join-Path $infra $relative)) "Missing C3 file: $relative"
    }

    $mainOutput = Join-Path $temporaryRoot "main.json"
    if (-not $SkipCompile) {
        & $BicepPath build (Join-Path $infra "main.bicep") --outfile $mainOutput
        if ($LASTEXITCODE -ne 0) { throw "Bicep C1+C2+C3 template compilation failed." }
    }

    foreach ($environment in @("development", "beta")) {
        $source = Join-Path $infra "environments\$environment.bicepparam"
        if (-not $SkipCompile) {
            $output = Join-Path $temporaryRoot "$environment.parameters.json"
            & $BicepPath build-params $source --outfile $output
            if ($LASTEXITCODE -ne 0) { throw "Bicep parameter compilation failed for $environment." }
        }
        $content = Get-Content -Raw -LiteralPath $source
        Assert-True (-not (Get-BooleanParameter $content "deployApplicationPlatform")) "$environment example must not apply Azure resources."
        Assert-True (-not (Get-BooleanParameter $content "migrationGateApproved")) "$environment example must not claim migration success."
        Assert-True (-not (Get-BooleanParameter $content "apiReadinessGateApproved")) "$environment example must not claim API readiness."
        Assert-True (Get-BooleanParameter $content "enableExternalIngress") "$environment frontend public ingress must remain enabled."
        Assert-True ((Get-StringParameter $content "apiImageDigest") -eq "sha256:REPLACE_XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX") "$environment API digest placeholder changed."
        Assert-True ((Get-StringParameter $content "frontendImageDigest") -eq "sha256:REPLACE_XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX") "$environment frontend digest placeholder changed."
        Assert-True ((Get-StringParameter $content "migrationImageDigest") -eq "sha256:REPLACE_XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX") "$environment migration digest placeholder changed."
        Assert-True ((Get-StringParameter $content "coordinatedRelease") -eq "v1.4.0-alpha.2") "$environment coordinated release is not bound."
        Assert-True ((Get-IntegerParameter $content "apiMinReplicas") -eq 1) "$environment API minimum must be one."
        Assert-True ((Get-IntegerParameter $content "apiMaxReplicas") -eq 1) "$environment API maximum must be one."
        $frontendMin = Get-IntegerParameter $content "frontendMinReplicas"
        $frontendMax = Get-IntegerParameter $content "frontendMaxReplicas"
        Assert-True ($frontendMin -ge 1 -and $frontendMax -ge $frontendMin -and $frontendMax -le 3) "$environment frontend scale is not bounded."
        Assert-True ((Get-StringParameter $content "customDomainName") -eq "") "$environment invents a custom domain."
        Assert-True ((Get-StringParameter $content "customDomainCertificateResourceId") -eq "") "$environment invents a certificate binding."
        Assert-True ((Get-StringParameter $content "mediaMountPath") -eq "/var/lib/novelverse/media") "$environment media root does not match the image contract."
        if (Get-BooleanParameter $content "deployMigrationJob") {
            Assert-True (Test-ImageDigest (Get-StringParameter $content "migrationImageDigest")) "$environment enabled migration image is mutable or malformed."
        }
        if (Get-BooleanParameter $content "deployApplicationPlatform") {
            Assert-True (Test-ImageDigest (Get-StringParameter $content "apiImageDigest")) "$environment enabled API image is mutable or malformed."
            Assert-True (Test-ImageDigest (Get-StringParameter $content "frontendImageDigest")) "$environment enabled Frontend image is mutable or malformed."
        }
    }

    $mainSource = Get-Content -Raw -LiteralPath (Join-Path $infra "main.bicep")
    $apiSource = Get-Content -Raw -LiteralPath (Join-Path $infra "modules\api-container-app.bicep")
    $frontendSource = Get-Content -Raw -LiteralPath (Join-Path $infra "modules\frontend-container-app.bicep")
    $routeSource = Get-Content -Raw -LiteralPath (Join-Path $infra "modules\http-route-config.bicep")
    $mediaSource = Get-Content -Raw -LiteralPath (Join-Path $infra "modules\media-storage.bicep")
    $serviceSource = Get-Content -Raw -LiteralPath (Join-Path $root "NovelVerse.Api\Extensions\ServiceCollectionExtensions.cs")
    $acrSource = Get-Content -Raw -LiteralPath (Join-Path $infra "modules\acr.bicep")
    $environmentSource = Get-Content -Raw -LiteralPath (Join-Path $infra "modules\container-app-environment.bicep")
    $networkSource = Get-Content -Raw -LiteralPath (Join-Path $infra "modules\network.bicep")
    $postgresSource = Get-Content -Raw -LiteralPath (Join-Path $infra "modules\postgresql.bicep")
    $keyVaultSource = Get-Content -Raw -LiteralPath (Join-Path $infra "modules\key-vault.bicep")
    $identitySource = Get-Content -Raw -LiteralPath (Join-Path $infra "modules\workload-identities.bicep")
    $migrationJobSource = Get-Content -Raw -LiteralPath (Join-Path $infra "modules\migration-job.bicep")

    $c3SourceText = @($mainSource, $apiSource, $frontendSource, $routeSource, $mediaSource) -join "`n"
    foreach ($type in @("Microsoft.App/containerApps", "Microsoft.App/managedEnvironments/httpRouteConfigs", "Microsoft.App/managedEnvironments/storages", "Microsoft.Storage/storageAccounts")) {
        Assert-True ($c3SourceText -match [regex]::Escape($type)) "C3 source is missing $type."
    }
    if (-not $SkipCompile) {
        $templateText = Get-Content -Raw -LiteralPath $mainOutput
        foreach ($type in @("Microsoft.App/containerApps", "Microsoft.App/managedEnvironments/httpRouteConfigs", "Microsoft.App/managedEnvironments/storages", "Microsoft.Storage/storageAccounts")) {
            Assert-True ($templateText -match [regex]::Escape($type)) "Compiled C3 template is missing $type."
        }
        Assert-True (($templateText | Select-String -Pattern 'Microsoft.App/containerApps' -AllMatches).Matches.Count -ge 2) "API and frontend apps are both required."
    }
    foreach ($source in @($apiSource, $frontendSource)) {
        Assert-True ($source -match "activeRevisionsMode:\s*'Single'") "Single revision mode is required."
        Assert-True ($source -match 'allowInsecure:\s*false') "HTTPS-only ingress is required."
        Assert-True ($source -match '@\$\{imageDigest\}') "A container image is not digest-bound."
    }
    Assert-True ($apiSource -match 'external:\s*false') "API direct ingress must remain internal."
    Assert-True ($frontendSource -match 'external:\s*externalIngressEnabled') "Frontend public ingress contract is missing."
    Assert-True ($apiSource -match "path:\s*'/api/v1/health/live'" -and $apiSource -match "path:\s*'/api/v1/health/ready'") "API live/ready probes are missing."
    Assert-True ($frontendSource -match "path:\s*'/health'") "Frontend health probe is missing."
    Assert-True ($apiSource -match "(?s)Notifications__Worker__Enabled'.*?value:\s*'true'" -and $apiSource -match "(?s)Notifications__Worker__LeaseSeconds'.*?value:\s*'30'" -and $apiSource -match "(?s)Notifications__Worker__Concurrency'.*?value:\s*'4'") "Hosted worker settings are incomplete."
    Assert-True ($apiSource -notmatch '(?i)(dotnet\s+ef|database\.migrate|migrat(e|ion).*command)') "API contains a startup migration command."
    Assert-True ($apiSource -match 'keyVaultUrl:' -and $apiSource -match 'database-runtime-connection' -and $apiSource -match 'jwt-signing-key' -and $apiSource -match 'notifications-cursor-current') "API Key Vault secret references are incomplete."
    Assert-True ($frontendSource -notmatch '(?i)(secretRef|keyVaultUrl|NEXT_PUBLIC_)') "Frontend must receive no deployment secret or API build-time origin."
    Assert-True ($routeSource -match "pathSeparatedPrefix:\s*'/api'" -and $routeSource -match "prefix:\s*'/'") "Route precedence/catch-all contract is missing."
    Assert-True ($routeSource -notmatch 'prefixRewrite') "The API prefix must not be rewritten."
    Assert-True ((Resolve-Route '/api/v1/health/live') -eq 'api' -and (Resolve-Route '/api/v1/stories') -eq 'api') "API routing simulation failed."
    foreach ($path in @('/health', '/', '/login', '/notifications')) {
        Assert-True ((Resolve-Route $path) -eq 'frontend') "Frontend routing simulation failed for $path."
    }
    Assert-True ($mainSource -match 'apiMinReplicas int = 1' -and $mainSource -match 'apiMaxReplicas int = 1') "Root API scale contract is missing."
    Assert-True ($mainSource -match 'deployApplicationPlatform && migrationGateApproved') "Migration-before-API gate is missing."
    Assert-True ($mainSource -match 'deployApiC3 && apiReadinessGateApproved' -and $mainSource -match 'dependsOn:\s*\[\s*apiApp') "API-readiness-before-Frontend gate is missing."
    foreach ($digestName in @('migrationImageDigest', 'apiImageDigest', 'frontendImageDigest')) {
        Assert-True ($mainSource -match "fail\('$digestName must be sha256:") "Template-level digest rejection is missing for $digestName."
    }
    Assert-True ($mediaSource -match "publicNetworkAccess:\s*'Disabled'" -and $mediaSource -match "defaultAction:\s*'Deny'" -and $mediaSource -match "minimumTlsVersion:\s*'TLS1_2'") "Media storage network/TLS controls are incomplete."
    Assert-True ($mediaSource -match "privatelink\.file\.\$\{az\.environment\(\)\.suffixes\.storage\}" -and $mediaSource -match "groupIds:\s*\[\s*'file'") "Media private endpoint/DNS path is missing or is not cloud-aware."
    Assert-True ($apiSource -match "storageType:\s*'AzureFile'" -and $apiSource -match 'MediaStorage__LocalRoot') "Durable media mount is missing from API."
    Assert-True ($apiSource -match 'Deployment__ExpectedRuntimeMaxPoolSize' -and $mainSource -match 'runtimeDatabaseMaxPoolSize:\s*runtimeDatabaseMaxPoolSize') "API connection-budget enforcement is not wired."
    Assert-True ($serviceSource -match 'ForwardedHeaders\.XForwardedProto' -and $serviceSource -notmatch 'ForwardedHeaders\.XForwardedFor' -and $serviceSource -notmatch 'ForwardedHeaders\.XForwardedHost') "Forwarded-header trust is broader than the ACA-owned protocol field."
    Assert-True ($acrSource -match 'adminUserEnabled:\s*false' -and $acrSource -match 'anonymousPullEnabled:\s*false') "C1 ACR access hardening regressed."
    Assert-True ($environmentSource -match 'internal:\s*false' -and $networkSource -match 'Microsoft\.App/environments' -and $networkSource -match 'Microsoft\.DBforPostgreSQL/flexibleServers') "C1 ACA/network binding regressed."
    Assert-True ($postgresSource -match "version:\s*'16'" -and $postgresSource -match "publicNetworkAccess:\s*'Disabled'" -and $postgresSource -match "name:\s*'require_secure_transport'") "C2 private PostgreSQL/TLS contract regressed."
    Assert-True ($keyVaultSource -match 'enableRbacAuthorization:\s*true' -and $keyVaultSource -match "publicNetworkAccess:\s*'Disabled'") "C2 private RBAC Key Vault contract regressed."
    Assert-True ($identitySource -match '7f951dda-4ed3-4680-a7ca-43fe172d538d' -and $identitySource -match '4633458b-17de-408a-b874-0445c86b69e6' -and $identitySource -notmatch 'frontendKeyVault') "C2 workload identity roles regressed."
    Assert-True ($migrationJobSource -match "triggerType:\s*'Manual'" -and $migrationJobSource -match 'parallelism:\s*1' -and $migrationJobSource -match 'replicaRetryLimit:\s*0' -and $migrationJobSource -match '@\$\{migrationImageDigest\}') "C2 migration job contract regressed."
    Assert-True ($c3SourceText -notmatch 'Microsoft\.Insights/components') "C4 Application Insights is out of scope."
    Assert-True ($c3SourceText -notmatch '(?i)(redis|distributed.?rate|worker-container-app)') "C4/D topology leaked into C3."

    $validDigest = 'sha256:' + ('a' * 64)
    Assert-True (Test-ImageDigest $validDigest) "Valid lowercase SHA-256 digest was rejected."
    foreach ($invalidDigest in @('latest', 'v1.2.3', 'sha256:abc', ('sha256:' + ('A' * 64)), ('sha512:' + ('a' * 64)))) {
        Assert-True (-not (Test-ImageDigest $invalidDigest)) "Mutable or malformed digest was accepted: $invalidDigest"
    }
    $validReference = 'example.azurecr.io/novelverse-api@' + $validDigest
    $digestPattern = '^[a-z0-9][a-z0-9.-]*\.azurecr\.io/[a-z0-9][a-z0-9._/-]*@sha256:[a-f0-9]{64}$'
    Assert-True ($validReference -match $digestPattern) "Valid immutable reference was rejected."
    foreach ($invalid in @('example.azurecr.io/novelverse-api:latest', 'example.azurecr.io/novelverse-api:v1.2.3', 'novelverse-api@sha256:abc', 'example.azurecr.io/novelverse-api')) {
        Assert-True ($invalid -notmatch $digestPattern) "Mutable or malformed reference was accepted: $invalid"
    }

    $sourceText = (Get-ChildItem -Path $infra -Recurse -File | ForEach-Object { Get-Content -Raw -LiteralPath $_.FullName }) -join "`n"
    Assert-True ($sourceText -notmatch '(?i)(AccountKey=|SharedAccessSignature=|clientSecret\s*=\s*["''][^"'']+|subscriptionId\s*=\s*["''][^"'']+|tenantId\s*=\s*["''][^"'']+|BEGIN (RSA |EC )?PRIVATE KEY)') "IaC contains secret material or hardcoded cloud identity."

    $result = if ($SkipCompile) { 'PASS_STATIC_ONLY' } else { 'PASS' }
    [pscustomobject]@{
        result = $result
        bicepCompile = -not $SkipCompile
        parameterFiles = 2
        apiReplicaContract = '1/1'
        frontendReplicaContract = 'bounded-1-to-3'
        routeCases = 6
        digestCases = 11
        durableMedia = 'private-azure-files'
        cumulativeC1C2C3SourceRegression = $true
        secretLikeLiterals = 0
    } | ConvertTo-Json
}
finally {
    [Environment]::SetEnvironmentVariable("NOVELVERSE_POSTGRES_ADMIN_PASSWORD", $previousBootstrapPassword, "Process")
    if (Test-Path $temporaryRoot) { Remove-Item -LiteralPath $temporaryRoot -Recurse -Force }
}
