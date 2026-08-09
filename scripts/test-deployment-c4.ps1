[CmdletBinding()]
param(
    [string]$BicepPath = 'bicep',
    [switch]$SkipCrossRepositoryFrontendChecks
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$temporaryRoot = Join-Path ([IO.Path]::GetTempPath()) ("novelverse-c4-" + [Guid]::NewGuid().ToString('N'))
. (Join-Path $PSScriptRoot 'DeploymentC4.Common.ps1')

function Assert-True([bool]$condition, [string]$message) {
    if (-not $condition) { throw $message }
}
function Expect-Failure([scriptblock]$operation, [string]$message) {
    try { & $operation; throw "Expected failure was not raised: $message" }
    catch {
        if ($_.Exception.Message -like 'Expected failure was not raised:*') { throw }
    }
}
function Clone($value) { return ($value | ConvertTo-Json -Depth 30 | ConvertFrom-Json) }
function Simulate-Rollout([string]$failureStage) {
    $stages = @('cloud', 'manifest', 'acr', 'key-vault', 'backup-pitr', 'migration',
        'api-ready', 'frontend-healthy', 'route', 'smoke', 'e2e')
    $completed = @()
    foreach ($stage in $stages) {
        if ($stage -eq $failureStage) { return [pscustomobject]@{ healthy = $false; stoppedAt = $stage; completed = $completed } }
        $completed += $stage
    }
    return [pscustomobject]@{ healthy = $true; stoppedAt = $null; completed = $completed }
}

try {
    New-Item -ItemType Directory -Path $temporaryRoot -Force | Out-Null
    $previousPassword = [Environment]::GetEnvironmentVariable('NOVELVERSE_POSTGRES_ADMIN_PASSWORD', 'Process')
    [Environment]::SetEnvironmentVariable('NOVELVERSE_POSTGRES_ADMIN_PASSWORD',
        'STATIC-VALIDATION-NON-DEPLOYABLE-VALUE', 'Process')

    $compiled = Join-Path $temporaryRoot 'main.json'
    & $BicepPath build (Join-Path $root 'infra/main.bicep') --outfile $compiled
    if ($LASTEXITCODE -ne 0) { throw 'C1+C2+C3+C4 Bicep compile/lint failed.' }
    foreach ($environment in @('development', 'beta')) {
        $parameters = Join-Path $temporaryRoot "$environment.parameters.json"
        & $BicepPath build-params (Join-Path $root "infra/environments/$environment.bicepparam") --outfile $parameters
        if ($LASTEXITCODE -ne 0) { throw "$environment parameter binding failed." }
        $source = Get-Content -Raw (Join-Path $root "infra/environments/$environment.bicepparam")
        foreach ($gate in @('deployObservability', 'deployAlerts', 'deployMigrationJob',
                'deployApplicationPlatform', 'migrationGateApproved', 'apiReadinessGateApproved')) {
            Assert-True ($source -match "(?m)^param\s+$gate\s*=\s*false\s*$") "$environment gate $gate is not false by default."
        }
        Assert-True ($source -match "param apiMinReplicas = 1" -and $source -match "param apiMaxReplicas = 1") `
            "$environment Beta API topology regressed."
        Assert-True ($source -match "sha256:REPLACE_") "$environment digest examples lost their explicit non-deployable contract."
    }
    $template = Get-Content -Raw $compiled
    foreach ($resourceType in @('Microsoft.Insights/components', 'Microsoft.Insights/workbooks',
            'Microsoft.Insights/scheduledQueryRules', 'Microsoft.Insights/diagnosticSettings',
            'Microsoft.App/containerApps', 'Microsoft.App/jobs', 'Microsoft.Storage/storageAccounts',
            'Microsoft.KeyVault/vaults', 'Microsoft.DBforPostgreSQL/flexibleServers')) {
        Assert-True ($template -match [regex]::Escape($resourceType)) "Compiled template is missing $resourceType."
    }
    foreach ($forbidden in @('Microsoft.Cache/redis', 'Microsoft.Web/sites', 'Microsoft.Compute/',
            'Microsoft.Sql/', 'Microsoft.Kubernetes/')) {
        Assert-True ($template -notmatch [regex]::Escape($forbidden)) "Unexpected Azure resource family found: $forbidden"
    }

    $observability = Get-Content -Raw (Join-Path $root 'infra/modules/observability.bicep')
    $diagnostics = Get-Content -Raw (Join-Path $root 'infra/modules/platform-diagnostics.bicep')
    $apiTelemetry = Get-Content -Raw (Join-Path $root 'NovelVerse.Api/Observability/DeploymentObservabilityExtensions.cs')
    $notificationTelemetry = Get-Content -Raw (Join-Path $root 'NovelVerse.Infrastructure/Notifications/NotificationTelemetry.cs')
    $infrastructureRegistration = Get-Content -Raw (Join-Path $root 'NovelVerse.Infrastructure/DependencyInjection.cs')
    $exceptionHandler = Get-Content -Raw (Join-Path $root 'NovelVerse.Api/Middleware/ApiExceptionHandler.cs')
    $apiApp = Get-Content -Raw (Join-Path $root 'infra/modules/api-container-app.bicep')
    Assert-True ($observability -match 'WorkspaceResourceId' -and $observability -match 'DisableLocalAuth:\s*true') `
        'Workspace-based Application Insights/local-auth policy is incomplete.'
    foreach ($signal in @('api-unavailable', 'frontend-unavailable', 'api-readiness-failure', 'api-five-xx',
            'postgresql-connectivity', 'notifications-backlog-age', 'notifications-dead-letter',
            'migration-failure', 'aca-revision-unhealthy', 'storage-signal')) {
        Assert-True ($observability.Contains($signal)) "Alert definition is missing $signal."
    }
    Assert-True ($observability -match 'deploy && deployAlerts' -and $observability -match 'actionGroups') `
        'Owned conditional alert deployment is missing.'
    foreach ($category in @('ContainerRegistryLoginEvents', 'ContainerRegistryRepositoryEvents',
            'PostgreSQLFlexSessions', 'AuditEvent', 'StorageRead', 'StorageWrite', 'StorageDelete')) {
        Assert-True ($diagnostics.Contains($category)) "Diagnostic category is missing: $category"
    }
    Assert-True ($diagnostics -notmatch "category:\s*'PostgreSQLLogs'") `
        'PostgreSQL statement-bearing server logs must not be exported.'
    $appSettings = Get-Content -Raw (Join-Path $root 'NovelVerse.Api/appsettings.json')
    Assert-True ($appSettings -match 'Microsoft\.EntityFrameworkCore\.Database\.Command"\s*:\s*"None"' -and
        $appSettings -match 'Npgsql\.Command"\s*:\s*"None"') `
        'Application SQL command logging must be disabled before log export.'
    Assert-True ($apiTelemetry -match 'UseAzureMonitor' -and $apiTelemetry -match 'AddNpgsql' -and `
        $apiTelemetry -match 'NovelVerse.Notifications' -and $apiTelemetry -match 'EnableTraceBasedLogsSampler') `
        'Single Azure Monitor/OpenTelemetry exporter wiring is incomplete.'
    Assert-True ($apiTelemetry.IndexOf('AddProcessor(new TelemetryPrivacyProcessor())', [StringComparison]::Ordinal) -lt
        $apiTelemetry.IndexOf('UseAzureMonitor', [StringComparison]::Ordinal)) `
        'Telemetry privacy processing must be registered before the Azure exporter.'
    foreach ($forbiddenTag in @('db.query.text', 'db.statement', 'http.url', 'url.full', 'url.query')) {
        Assert-True ($apiTelemetry.Contains($forbiddenTag)) "Telemetry privacy processor does not remove $forbiddenTag."
    }
    Assert-True (([regex]::Matches($apiApp, 'OTEL_DOTNET_EXPERIMENTAL_(ASPNETCORE|HTTPCLIENT)_DISABLE_URL_QUERY_REDACTION')).Count -eq 2 -and
        ([regex]::Matches($apiApp, "value:\s*'false'")).Count -ge 2) `
        'ASP.NET Core and HttpClient query-string redaction are not explicitly enabled.'
    Assert-True ($exceptionHandler -notmatch '\{RequestPath\}|LogError\(exception' -and `
        $apiTelemetry -match 'RecordException\s*=\s*false') `
        'Unhandled exception telemetry still records a raw path or exception payload.'
    foreach ($metric in @('pending', 'oldest_pending_seconds', 'dead_lettered', 'processed', 'retries',
            'dead_letters', 'duplicates', 'suppressions', 'worker_batch_ms', 'rate_limit_outcomes',
            'privacy_failures')) {
        Assert-True ($notificationTelemetry.Contains("novelverse.notifications.$metric")) "Notification metric is missing: $metric"
    }
    Assert-True ($notificationTelemetry -notmatch 'new KeyValuePair<string, object\?>\("(user|comment|story|event)_id"') `
        'Notification metrics contain an uncontrolled identifier dimension.'
    Assert-True ($infrastructureRegistration -match 'Name\s*=\s*"novelverse-runtime"' -and `
        $infrastructureRegistration -match 'UseNpgsql\(provider.GetRequiredService<NpgsqlDataSource>\(\)') `
        'Npgsql pool telemetry is not bound to a safe non-secret data-source name.'

    foreach ($name in @('api', 'migration', 'frontend')) {
        [IO.File]::WriteAllText((Join-Path $temporaryRoot "$name.tar"), "approved-$name-archive")
    }
    $hash = { param($name) (Get-FileHash (Join-Path $temporaryRoot "$name.tar") -Algorithm SHA256).Hash.ToLowerInvariant() }
    $commitB = 'b' * 40
    $commitF = 'f' * 40
    $digestA = 'sha256:' + ('a' * 64)
    $digestB = 'sha256:' + ('b' * 64)
    $digestC = 'sha256:' + ('c' * 64)
    $coordinated = [ordered]@{
        schemaVersion = 1; coordinatedVersion = 'v1.4.0-alpha.2'
        backend = [ordered]@{
            schemaVersion = 1; coordinatedVersion = 'v1.4.0-alpha.2'; component = 'backend'
            repository = 'jaruwith/NovelVerseApi'; commit = $commitB; workflowRunId = 'test'
            image = [ordered]@{ name = 'novelverse-api'; tag = $commitB; digest = $digestA; archiveSha256 = (& $hash 'api') }
            sbom = [ordered]@{ format = 'spdx-json'; sha256 = '1' * 64 }
            vulnerabilityScan = [ordered]@{ scanner = 'Trivy'; reportSha256 = '2' * 64 }
            migration = [ordered]@{ artifactSha256 = '3' * 64; expectedMigrationCount = 18
                expectedLastMigration = '20260804090851_NotificationsA1MarkAllPerformance'
                image = [ordered]@{ digest = $digestB; archiveSha256 = (& $hash 'migration');
                    sbomSha256 = '4' * 64; scanReportSha256 = '5' * 64 } }
        }
        frontend = [ordered]@{
            schemaVersion = 1; coordinatedVersion = 'v1.4.0-alpha.2'; component = 'frontend'
            repository = 'jaruwith/novelverse'; commit = $commitF; workflowRunId = 'test'
            image = [ordered]@{ name = 'novelverse-web'; tag = $commitF; digest = $digestC; archiveSha256 = (& $hash 'frontend') }
            sbom = [ordered]@{ format = 'spdx-json'; sha256 = '6' * 64 }
            vulnerabilityScan = [ordered]@{ scanner = 'Trivy'; reportSha256 = '7' * 64 }
        }
    }
    $sourceManifest = Join-Path $temporaryRoot 'coordinated.json'
    Write-JsonNoBom $coordinated $sourceManifest
    $sourceHash = (Get-FileHash $sourceManifest -Algorithm SHA256).Hash.ToLowerInvariant()
    $binding = [ordered]@{
        schemaVersion = 1; environment = 'Beta'; subscriptionId = '11111111-1111-1111-1111-111111111111'
        resourceGroup = 'novelverse-beta-approved'; region = 'approved-region'; resourceSuffix = 'test01'
        network = [ordered]@{ virtualNetworkAddressPrefix = '10.50.0.0/24'; acaInfrastructureSubnetPrefix = '10.50.0.0/27';
            dataSubnetPrefix = '10.50.0.32/28'; privateEndpointSubnetPrefix = '10.50.0.64/27' }
        platform = [ordered]@{ acrSku = 'Standard'; acaWorkloadProfileType = 'Consumption'; zoneRedundant = $false;
            logAnalyticsRetentionInDays = 0 }
        acr = [ordered]@{ name = 'novelversebetatest01acr'; loginServer = 'novelversebetatest01acr.azurecr.io';
            repositories = [ordered]@{ api = 'novelverse-api'; migration = 'novelverse-migrations'; frontend = 'novelverse-web' } }
        containerApps = [ordered]@{ environmentName = 'novelverse-beta-test01-aca'; apiAppName = 'novelverse-beta-test01-api';
            frontendAppName = 'novelverse-beta-test01-web'; migrationJobName = 'novel-beta-test01-mig';
            routeConfigName = 'rnovelversebetatest01route' }
        identities = [ordered]@{ apiPrincipalId = '22222222-2222-2222-2222-222222222222';
            migrationPrincipalId = '33333333-3333-3333-3333-333333333333';
            frontendPrincipalId = '44444444-4444-4444-4444-444444444444' }
        oidc = [ordered]@{ clientId = '55555555-5555-5555-5555-555555555555'; tenantId = '66666666-6666-6666-6666-666666666666';
            principalId = '77777777-7777-7777-7777-777777777777' }
        keyVault = [ordered]@{ runtimeName = 'novelvebetatest01rkv'; migrationName = 'novelvebetatest01mkv';
            runtimeSecretNames = @('database-runtime-connection', 'jwt-signing-key', 'notifications-cursor-current',
                'notifications-cursor-previous', 'application-insights-connection');
            migrationSecretNames = @('database-migration-connection') }
        postgresql = [ordered]@{ serverName = 'novelverse-beta-test01-pg'; databaseName = 'novelverse';
            administratorLogin = 'novelverse_bootstrap'; skuTier = 'Burstable'; skuName = 'Standard_B2s'; storageSizeGB = 32;
            backupRetentionDays = 7; geoRedundantBackup = $false; highAvailabilityMode = 'Disabled';
            minimumBackupRetentionDays = 7; requirePointInTimeRestore = $true }
        media = [ordered]@{ storageAccountName = 'nvbetatest01media'; fileShareName = 'media'; fileShareQuotaGiB = 100 }
        observability = [ordered]@{ applicationInsightsName = 'novelverse-beta-test01-appi'; samplingRatio = '0.1' }
        publicEndpoint = [ordered]@{ baseUrl = 'https://beta.example.invalid'; approvedHostname = 'beta.example.invalid';
            customDomainName = ''; customDomainCertificateResourceId = ''; useAutomaticCertificate = $false }
        alertActionGroupResourceId = '/subscriptions/11111111-1111-1111-1111-111111111111/resourceGroups/ops/providers/microsoft.insights/actionGroups/beta-owner'
        approvedSourceReleaseManifestSha256 = $sourceHash
        authorization = [ordered]@{ planApproved = $true; applyApproved = $false; approvedBy = 'test-owner'; approvedAtUtc = '2026-08-09T00:00:00Z' }
    }
    $bindingPath = Join-Path $temporaryRoot 'binding.json'
    Write-JsonNoBom $binding $bindingPath
    & (Join-Path $PSScriptRoot 'Promote-DeploymentRelease.ps1') -CoordinatedReleaseManifest $sourceManifest `
        -CloudBinding $bindingPath -ApiArchive (Join-Path $temporaryRoot 'api.tar') `
        -MigrationArchive (Join-Path $temporaryRoot 'migration.tar') -FrontendArchive (Join-Path $temporaryRoot 'frontend.tar') `
        -BackendProvenanceReference 'github-attestation://backend/api' `
        -MigrationProvenanceReference 'github-attestation://backend/migration' `
        -FrontendProvenanceReference 'github-attestation://frontend/image' -RunIdentity 'test'
    if ($LASTEXITCODE -ne 0) { throw 'Promotion validate-only contract failed.' }

    $promotedPath = Join-Path $temporaryRoot 'promoted.json'
    & (Join-Path $PSScriptRoot 'New-PromotedReleaseManifest.ps1') -CoordinatedReleaseManifest $sourceManifest `
        -TargetRegistry $binding.acr.loginServer -ApiRepository $binding.acr.repositories.api `
        -MigrationRepository $binding.acr.repositories.migration -FrontendRepository $binding.acr.repositories.frontend `
        -ApiDigest ('sha256:' + ('d' * 64)) -MigrationDigest ('sha256:' + ('e' * 64)) `
        -FrontendDigest ('sha256:' + ('f' * 64)) -BackendProvenanceReference 'github-attestation://backend/api' `
        -MigrationProvenanceReference 'github-attestation://backend/migration' `
        -FrontendProvenanceReference 'github-attestation://frontend/image' -RunIdentity 'test' -OutputPath $promotedPath
    $promoted = Read-DeploymentJson $promotedPath
    Assert-PromotedReleaseManifest $promoted
    Assert-True ($promoted.components.api.target.sourceDigestPreserved -eq $false) `
        'Source-to-ACR digest remapping was incorrectly claimed equal.'
    $promotionSource = Get-Content -Raw (Join-Path $root 'scripts/Promote-DeploymentRelease.ps1')
    Assert-True ($promotionSource -match 'archive immediately before load' -and
        $promotionSource -match 'org\.opencontainers\.image\.revision' -and
        $promotionSource -notmatch '\$loadedId\s+-ne\s+\$component\.image\.digest') `
        'Promotion confuses a BuildKit manifest digest with Docker config identity or lacks a final archive proof.'

    foreach ($componentName in @('api', 'migration', 'frontend')) {
        $bad = Clone $promoted
        $bad.components.$componentName.target.digest = 'latest'
        Expect-Failure { Assert-PromotedReleaseManifest $bad } "bad $componentName digest"
    }
    $badBinding = Clone $binding
    $badBinding.keyVault.runtimeSecretNames = @('database-runtime-connection')
    Expect-Failure { Assert-BetaCloudBinding $badBinding } 'missing Key Vault secret name'
    $badBinding = Clone $binding
    $badBinding.network.privateEndpointSubnetPrefix = '10.50.0.16/27'
    Expect-Failure { Assert-BetaCloudBinding $badBinding } 'overlapping network prefixes'
    $badBinding = Clone $binding
    $badBinding.publicEndpoint.useAutomaticCertificate = $true
    Expect-Failure { Assert-BetaCloudBinding $badBinding } 'unsupported automatic certificate'
    foreach ($failure in @('migration', 'api-ready', 'frontend-healthy', 'route', 'smoke', 'e2e')) {
        $result = Simulate-Rollout $failure
        Assert-True (-not $result.healthy -and $result.stoppedAt -eq $failure) "$failure did not block healthy release state."
    }
    Assert-True ((Simulate-Rollout '').healthy) 'Successful rollout model did not reach healthy state.'

    $binding.approvedPromotedReleaseManifestSha256 = (Get-FileHash $promotedPath -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-JsonNoBom $binding $bindingPath
    $rolloutEvidence = Join-Path $temporaryRoot 'rollout-validation.json'
    & (Join-Path $PSScriptRoot 'Invoke-BetaRollout.ps1') -Mode Validate -CloudBinding $bindingPath `
        -PromotedReleaseManifest $promotedPath -BicepParameterFile (Join-Path $root 'infra/environments/beta.bicepparam') `
        -BicepExecutable $BicepPath -OutputEvidencePath $rolloutEvidence
    $rollout = Read-DeploymentJson $rolloutEvidence
    Assert-True ($rollout.result -eq 'VALIDATED_NO_CLOUD_CALLS' -and $rollout.stages.Count -eq 14) `
        'Rollout stage order/validation contract failed.'

    $previous = Clone $promoted
    $previous.coordinatedVersion = 'v1.4.0-alpha.1'
    $previous.components.api.target.digest = 'sha256:' + ('8' * 64)
    $previous.components.api.target.immutableReference = "$($binding.acr.loginServer)/novelverse-api@$($previous.components.api.target.digest)"
    $previous.components.migration.target.digest = 'sha256:' + ('9' * 64)
    $previous.components.migration.target.immutableReference = "$($binding.acr.loginServer)/novelverse-migrations@$($previous.components.migration.target.digest)"
    $previous.components.frontend.target.digest = 'sha256:' + ('0' * 64)
    $previous.components.frontend.target.immutableReference = "$($binding.acr.loginServer)/novelverse-web@$($previous.components.frontend.target.digest)"
    $previousPath = Join-Path $temporaryRoot 'previous.json'
    Write-JsonNoBom $previous $previousPath
    $configurationPath = Join-Path $temporaryRoot 'previous-configuration.json'
    [IO.File]::WriteAllText($configurationPath, '{"configurationRevision":"approved-a"}')
    $configurationHash = (Get-FileHash $configurationPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $rollbackState = [ordered]@{
        currentRelease = $promoted.coordinatedVersion; previousRelease = $previous.coordinatedVersion
        currentRouteTarget = 'revision-b'; previousRouteTarget = 'revision-a'
        previousApiCompatibleWithCurrentSchema = $true; previousMediaCompatible = $true
        previousCursorKeyRetained = $true; mediaHashBefore = 'a' * 64
        previousDigests = [ordered]@{ api = $previous.components.api.target.digest;
            migration = $previous.components.migration.target.digest; frontend = $previous.components.frontend.target.digest }
    }
    $rollbackStatePath = Join-Path $temporaryRoot 'rollback-state.json'
    Write-JsonNoBom $rollbackState $rollbackStatePath
    $binding.approvedPreviousPromotedReleaseManifestSha256 = (Get-FileHash $previousPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $binding.approvedPreviousConfigurationSha256 = $configurationHash
    $binding.approvedRollbackStateSha256 = (Get-FileHash $rollbackStatePath -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-JsonNoBom $binding $bindingPath
    $rollbackEvidence = Join-Path $temporaryRoot 'rollback-evidence.json'
    & (Join-Path $PSScriptRoot 'Invoke-BetaRollback.ps1') -CloudBinding $bindingPath `
        -CurrentPromotedReleaseManifest $promotedPath -PreviousPromotedReleaseManifest $previousPath `
        -PreviousConfiguration $configurationPath -PreviousConfigurationSha256 $configurationHash `
        -RollbackState $rollbackStatePath -OutputEvidencePath $rollbackEvidence
    $rollback = Read-DeploymentJson $rollbackEvidence
    Assert-True ($rollback.result -eq 'PASS' -and $rollback.databaseDowngradeExecuted -eq $false -and `
        $rollback.transition[2].route -eq 'revision-a' -and $rollback.mediaHashAfter -eq $rollback.mediaHashBefore) `
        'A-to-B-to-A rollback simulation failed.'
    $tamperedState = Clone $rollbackState
    $tamperedState.previousMediaCompatible = $false
    Write-JsonNoBom $tamperedState $rollbackStatePath
    Expect-Failure {
        & (Join-Path $PSScriptRoot 'Invoke-BetaRollback.ps1') -CloudBinding $bindingPath `
            -CurrentPromotedReleaseManifest $promotedPath -PreviousPromotedReleaseManifest $previousPath `
            -PreviousConfiguration $configurationPath -PreviousConfigurationSha256 $configurationHash `
            -RollbackState $rollbackStatePath -OutputEvidencePath $rollbackEvidence
    } 'tampered rollback state'

    $workflow = Get-Content -Raw (Join-Path $root '.github/workflows/beta-deployment.yml')
    Assert-True ($workflow -notmatch 'pull_request_target|continue-on-error|client-secret') `
        'Deployment workflow has an unsafe trigger, bypass, or permanent Azure credential.'
    Assert-True ($workflow -match '(?m)^\s+id-token:\s+write\s*$' -and `
        $workflow -match 'environment: beta-plan' -and $workflow -match 'environment: beta-apply' -and `
        $workflow -match "if: github.event.inputs.mode == 'apply'") `
        'OIDC permissions or plan/apply protected separation is incomplete.'
    Assert-True ($workflow -match 'runs-on: \[self-hosted, linux, x64, novelverse-beta-private\]' -and `
        $workflow -match 'name: beta-plan-bundle-\$\{\{ github\.run_id \}\}' -and `
        $workflow -match 'actions/download-artifact@' -and `
        ([regex]::Matches($workflow, 'BETA_CLOUD_BINDING_JSON')).Count -eq 1 -and `
        ([regex]::Matches($workflow, 'BETA_PROMOTED_RELEASE_JSON')).Count -eq 1) `
        'Apply must use the exact plan artifact on the private runner and must not re-read mutable binding variables.'
    Assert-True ($workflow -match 'ReviewedPlanEvidencePath' -and
        ([regex]::Matches($workflow, 'NOVELVERSE_POSTGRES_ADMIN_PASSWORD:')).Count -eq 2 -and
        $workflow -notmatch '(?ms)^\s{4}env:\s*\r?\n\s+NOVELVERSE_POSTGRES_ADMIN_PASSWORD:') `
        'Apply does not consume reviewed plan evidence or secrets are broader than their exact rollout steps.'
    $rolloutSource = Get-Content -Raw (Join-Path $root 'scripts/Invoke-BetaRollout.ps1')
    foreach ($bindingField in @('cloudBindingSha256', 'promotedManifestSha256', 'deploymentSourceSha256',
            'bicepParameterFileSha256', 'bicepExecutableSha256', 'bootstrapSecretSha256')) {
        Assert-True (([regex]::Matches($rolloutSource, [regex]::Escape($bindingField))).Count -ge 2) `
            "Plan/apply evidence does not bind $bindingField."
    }
    foreach ($match in [regex]::Matches($workflow, 'uses:\s+[^\s]+@([^\s]+)')) {
        Assert-True ($match.Groups[1].Value -match '^[a-f0-9]{40}$') "Workflow action is not SHA pinned: $($match.Value)"
    }

    $browserE2eConfig = 'SEPARATE_FRONTEND_CI'
    if (-not $SkipCrossRepositoryFrontendChecks) {
        $frontendScript = Join-Path (Split-Path -Parent $root) 'novelverse/scripts/test-deployed-beta.mjs'
        & node --check $frontendScript
        if ($LASTEXITCODE -ne 0) { throw 'Deployed Browser E2E syntax failed.' }
        & node $frontendScript --validate-config-only --base-url 'https://beta.example.invalid' `
            --approved-hostname 'beta.example.invalid' --environment Beta --coordinated-release 'v1.4.0-alpha.2'
        if ($LASTEXITCODE -ne 0) { throw 'Deployed Browser E2E safe configuration validation failed.' }
        $ErrorActionPreference = 'Continue'
        & node $frontendScript --validate-config-only --base-url 'https://production.example.invalid' `
            --approved-hostname 'production.example.invalid' --environment Beta --coordinated-release 'v1.4.0-alpha.2' 2>$null
        $unsafeExitCode = $LASTEXITCODE
        $ErrorActionPreference = 'Stop'
        Assert-True ($unsafeExitCode -ne 0) 'Deployed Browser E2E accepted a Production-like hostname.'
        $browserE2eConfig = 'PASS'
    }

    [pscustomobject]@{
        result = 'PASS'
        bicep = 'PASS'
        parameterBindings = 2
        observabilityStatic = 'PASS'
        promotionManifest = 'PASS'
        rolloutStages = 14
        badReleaseCases = 10
        rollbackSimulation = 'A-B-A PASS'
        browserE2eConfig = $browserE2eConfig
        azureCalls = 0
    } | ConvertTo-Json
}
finally {
    [Environment]::SetEnvironmentVariable('NOVELVERSE_POSTGRES_ADMIN_PASSWORD', $previousPassword, 'Process')
    if (Test-Path $temporaryRoot) { Remove-Item -LiteralPath $temporaryRoot -Recurse -Force }
}
