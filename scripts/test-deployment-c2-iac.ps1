[CmdletBinding()]
param(
    [string]$BicepPath = "bicep"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$infra = Join-Path $root "infra"
$temporaryRoot = Join-Path ([IO.Path]::GetTempPath()) ("novelverse-c2-iac-" + [Guid]::NewGuid().ToString("N"))

function Assert-True {
    param([bool]$Condition, [string]$Message)
    if (-not $Condition) { throw $Message }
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
        "modules/private-dns.bicep",
        "modules/postgresql.bicep",
        "modules/key-vault.bicep",
        "modules/workload-identities.bicep",
        "modules/migration-job.bicep",
        "database/bootstrap-roles.psql",
        "environments/development.bicepparam",
        "environments/beta.bicepparam"
    )
    foreach ($relative in $requiredFiles) {
        Assert-True (Test-Path (Join-Path $infra $relative)) "Missing C2 file: $relative"
    }

    $mainOutput = Join-Path $temporaryRoot "main.json"
    & $BicepPath build (Join-Path $infra "main.bicep") --outfile $mainOutput
    if ($LASTEXITCODE -ne 0) { throw "Bicep C1+C2 template compilation failed." }

    foreach ($environment in @("development", "beta")) {
        $source = Join-Path $infra "environments\$environment.bicepparam"
        $output = Join-Path $temporaryRoot "$environment.parameters.json"
        & $BicepPath build-params $source --outfile $output
        if ($LASTEXITCODE -ne 0) { throw "Bicep parameter compilation failed for $environment." }

        $content = Get-Content -Raw -LiteralPath $source
        Assert-True ($content -match "readEnvironmentVariable\('NOVELVERSE_POSTGRES_ADMIN_PASSWORD'\)") "$environment must obtain the bootstrap password from a deployment environment variable."
        Assert-True ((Get-ParameterLiteral $content "postgresqlDatabaseName") -eq "novelverse") "$environment database identity is unexpected."
        Assert-True ((Get-ParameterLiteral $content "postgresqlRuntimeRoleName") -ne (Get-ParameterLiteral $content "postgresqlMigrationRoleName")) "$environment runtime and migration roles must differ."
        foreach ($databaseIdentifier in @(
            "postgresqlAdministratorLogin",
            "postgresqlDatabaseName",
            "postgresqlRuntimeRoleName",
            "postgresqlMigrationRoleName"
        )) {
            Assert-True ((Get-ParameterLiteral $content $databaseIdentifier) -match '^[a-z][a-z0-9_]{0,62}$') "$environment $databaseIdentifier is not PostgreSQL-identifier safe."
        }
        Assert-True ((Get-ParameterLiteral $content "postgresqlAdministratorLogin") -notmatch '^pg_') "$environment bootstrap login must not use a PostgreSQL-reserved prefix."
        Assert-True ((Get-IntegerParameter $content "postgresqlBackupRetentionDays") -ge 7) "$environment backup retention is below Azure support."
        Assert-True ((Get-IntegerParameter $content "migrationDatabaseMaxPoolSize") -lt (Get-IntegerParameter $content "runtimeDatabaseMaxPoolSize")) "$environment migration pool must remain bounded below runtime capacity."
        Assert-True (-not (Get-BooleanParameter $content "deployMigrationJob")) "$environment example must not deploy a migration job before secrets and artifact binding are approved."
        Assert-True ((Get-ParameterLiteral $content "migrationImageDigest") -eq "sha256:REPLACE_XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX") "$environment example must use the explicit non-deployable digest placeholder."
        Assert-True ((Get-ParameterLiteral $content "cursorPreviousKeyId") -eq "") "$environment example must not claim an active cursor-key overlap."
        Assert-True ((Get-ParameterLiteral $content "cursorCurrentKeyId") -match '^[A-Za-z0-9_-]{1,32}$') "$environment current cursor key ID violates runtime validation."

        foreach ($secretName in @(
            "runtimeDatabaseConnectionSecretName",
            "migrationDatabaseConnectionSecretName",
            "jwtSigningKeySecretName",
            "cursorCurrentKeySecretName",
            "cursorPreviousKeySecretName"
        )) {
            Assert-True ((Get-ParameterLiteral $content $secretName) -match '^[a-z][a-z0-9-]{2,126}$') "$environment $secretName is not Key Vault-name safe."
        }
    }

    $compiled = Get-Content -Raw -LiteralPath $mainOutput | ConvertFrom-Json
    $templateText = Get-Content -Raw -LiteralPath $mainOutput
    $postgresSource = Get-Content -Raw -LiteralPath (Join-Path $infra "modules\postgresql.bicep")
    $keyVaultSource = Get-Content -Raw -LiteralPath (Join-Path $infra "modules\key-vault.bicep")
    $identitySource = Get-Content -Raw -LiteralPath (Join-Path $infra "modules\workload-identities.bicep")
    $jobSource = Get-Content -Raw -LiteralPath (Join-Path $infra "modules\migration-job.bicep")
    $mainSource = Get-Content -Raw -LiteralPath (Join-Path $infra "main.bicep")
    foreach ($requiredType in @(
        "Microsoft.DBforPostgreSQL/flexibleServers",
        "Microsoft.Network/privateDnsZones",
        "Microsoft.KeyVault/vaults",
        "Microsoft.ManagedIdentity/userAssignedIdentities",
        "Microsoft.Authorization/roleAssignments",
        "Microsoft.App/jobs"
    )) {
        Assert-True ($templateText -match [regex]::Escape($requiredType)) "Compiled template is missing $requiredType."
    }

    Assert-True ($postgresSource -match "version:\s*'16'") "PostgreSQL 16 is required."
    Assert-True ($postgresSource -match "publicNetworkAccess:\s*'Disabled'") "PostgreSQL public access must be disabled."
    Assert-True ($templateText -match 'Microsoft\.DBforPostgreSQL/flexibleServers' -and $templateText -match 'postgresql-flexible-server-delegation') "PostgreSQL delegated-subnet binding is missing."
    Assert-True ($templateText -match '\.postgres\.database\.azure\.com') "PostgreSQL private DNS suffix is missing."
    Assert-True ($postgresSource -match "name:\s*'require_secure_transport'" -and $postgresSource -match "value:\s*'on'") "PostgreSQL TLS enforcement is missing."
    Assert-True ($keyVaultSource -match 'enableRbacAuthorization:\s*true') "Key Vault RBAC authorization is required."
    Assert-True ($keyVaultSource -match "publicNetworkAccess:\s*'Disabled'") "Key Vault public access must be disabled."
    Assert-True ($templateText -match 'privatelink\.vaultcore\.azure\.net') "Key Vault private DNS is missing."
    Assert-True ($templateText -match '7f951dda-4ed3-4680-a7ca-43fe172d538d') "AcrPull binding is missing."
    Assert-True ($templateText -match '4633458b-17de-408a-b874-0445c86b69e6') "Key Vault Secrets User binding is missing."
    Assert-True ($identitySource -match 'scope:\s*runtimeKeyVault' -and $identitySource -match 'scope:\s*migrationKeyVault') "API and migration secret access must use separate vault scopes."
    Assert-True ($mainSource -match "module runtimeKeyVault 'modules/key-vault\.bicep'" -and $mainSource -match "module migrationKeyVault 'modules/key-vault\.bicep'") "Runtime and migration Key Vault instances must remain separate."
    Assert-True ($identitySource -notmatch 'frontendKeyVault') "Frontend identity must not receive Key Vault access."
    Assert-True ($templateText -notmatch '(?i)(b24988ac-6180-42a0-ab88-20f7382dd24c|8e3af657-a8ff-443c-a75c-2fe8c4bcb635|8311e382-0749-4cb8-b61a-304f252e45ec)') "Owner, Contributor, and AcrPush are prohibited for workload identities."
    Assert-True ($jobSource -match "triggerType:\s*'Manual'") "Migration job must be manual."
    Assert-True ($jobSource -match 'parallelism:\s*1') "Migration job parallelism must be one."
    Assert-True ($jobSource -match 'replicaCompletionCount:\s*1') "Migration job completion count must be one."
    Assert-True ($jobSource -match 'replicaRetryLimit:\s*0') "Migration job must not automatically retry schema mutation."
    Assert-True ($jobSource -match '@\$\{migrationImageDigest\}') "Migration job must use a digest-only image contract."
    Assert-True ($jobSource -match 'keyVaultUrl:') "Migration credential must use a Key Vault reference."
    Assert-True ($templateText -match 'Microsoft\.Insights/components') "Cumulative C4 Application Insights output is missing."

    $bootstrap = Get-Content -Raw -LiteralPath (Join-Path $infra "database\bootstrap-roles.psql")
    Assert-True ($bootstrap -match 'NOSUPERUSER' -and $bootstrap -match 'NOCREATEDB' -and $bootstrap -match 'NOCREATEROLE' -and $bootstrap -match 'NOBYPASSRLS') "Bootstrap roles must be non-privileged."
    Assert-True ($bootstrap -match 'REVOKE CREATE ON SCHEMA public FROM PUBLIC') "Public schema creation must be restricted."
    Assert-True ($bootstrap -match 'ALTER SCHEMA public OWNER TO %I') "Migration role must own the application schema."
    Assert-True ($bootstrap -notmatch '(?i)(password\s*=\s*["''][^"'']+)') "Bootstrap SQL contains a password literal."

    $sourceText = (Get-ChildItem -Path $infra -Recurse -File | ForEach-Object { Get-Content -Raw -LiteralPath $_.FullName }) -join "`n"
    Assert-True ($sourceText -notmatch '(?i)(AccountKey=|SharedAccessSignature=|clientSecret\s*=\s*["''][^"'']+|subscriptionId\s*=\s*["''][^"'']+|tenantId\s*=\s*["''][^"'']+|BEGIN (RSA |EC )?PRIVATE KEY)') "IaC contains secret material or a hardcoded cloud identifier."

    $outputNames = @($compiled.outputs.PSObject.Properties.Name)
    Assert-True (-not ($outputNames | Where-Object { $_ -match '(?i)(password|secretValue|keyValue|credential|token)' })) "A template output exposes a secret-like value."

    [pscustomobject]@{
        result = "PASS"
        bicepCompile = $true
        parameterFiles = 2
        postgresqlVersion = 16
        publicDatabaseAccess = $false
        keyVaultRbac = $true
        workloadIdentities = 3
        migrationJobParallelism = 1
        migrationJobRetryLimit = 0
        cumulativeC2Regression = $true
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
