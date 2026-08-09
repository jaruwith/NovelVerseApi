param deploy bool
param location string
param appName string
param environmentId string
param workloadProfileName string
param registryLoginServer string
param repository string
@minLength(71)
@maxLength(71)
param imageDigest string
param identityId string
param keyVaultUri string
param runtimeDatabaseConnectionSecretName string
param jwtSigningKeySecretName string
param cursorCurrentKeySecretName string
param cursorPreviousKeySecretName string
param cursorCurrentKeyId string
param cursorPreviousKeyId string
param aspnetcoreEnvironment string
param coordinatedRelease string
param jwtIssuer string
param jwtAudience string
param jwtAccessTokenMinutes int
param jwtRefreshTokenDays int
param runtimeDatabaseMaxPoolSize int
param allowedDevelopmentOrigin string
param mediaStorageName string
param mediaMountPath string
param observabilityEnabled bool
param applicationInsightsConnectionSecretName string
param observabilitySamplingRatio string
param deploymentEnvironmentName string
param cpu string
param memory string
param minReplicas int
param maxReplicas int
param tags object

var image = '${registryLoginServer}/${repository}@${imageDigest}'
var hasPreviousCursorKey = !empty(cursorPreviousKeyId)
var secrets = concat([
  {
    identity: identityId
    keyVaultUrl: '${keyVaultUri}secrets/${runtimeDatabaseConnectionSecretName}'
    name: 'database-runtime-connection'
  }
  {
    identity: identityId
    keyVaultUrl: '${keyVaultUri}secrets/${jwtSigningKeySecretName}'
    name: 'jwt-signing-key'
  }
  {
    identity: identityId
    keyVaultUrl: '${keyVaultUri}secrets/${cursorCurrentKeySecretName}'
    name: 'notifications-cursor-current'
  }
], hasPreviousCursorKey ? [
  {
    identity: identityId
    keyVaultUrl: '${keyVaultUri}secrets/${cursorPreviousKeySecretName}'
    name: 'notifications-cursor-previous'
  }
] : [], observabilityEnabled ? [
  {
    identity: identityId
    keyVaultUrl: '${keyVaultUri}secrets/${applicationInsightsConnectionSecretName}'
    name: 'application-insights-connection'
  }
] : [])

var environmentVariables = concat([
  {
    name: 'ASPNETCORE_ENVIRONMENT'
    value: aspnetcoreEnvironment
  }
  {
    name: 'ConnectionStrings__NovelVerse'
    secretRef: 'database-runtime-connection'
  }
  {
    name: 'Deployment__ExpectedRuntimeMaxPoolSize'
    value: string(runtimeDatabaseMaxPoolSize)
  }
  {
    name: 'Jwt__Issuer'
    value: jwtIssuer
  }
  {
    name: 'Jwt__Audience'
    value: jwtAudience
  }
  {
    name: 'Jwt__SigningKey'
    secretRef: 'jwt-signing-key'
  }
  {
    name: 'Jwt__AccessTokenMinutes'
    value: string(jwtAccessTokenMinutes)
  }
  {
    name: 'Jwt__RefreshTokenDays'
    value: string(jwtRefreshTokenDays)
  }
  {
    name: 'Notifications__Cursor__CurrentKeyId'
    value: cursorCurrentKeyId
  }
  {
    name: 'Notifications__Cursor__CurrentKeyBase64'
    secretRef: 'notifications-cursor-current'
  }
  {
    name: 'Notifications__Worker__Enabled'
    value: 'true'
  }
  {
    name: 'Notifications__Worker__PollIntervalMilliseconds'
    value: '2000'
  }
  {
    name: 'Notifications__Worker__BatchSize'
    value: '100'
  }
  {
    name: 'Notifications__Worker__Concurrency'
    value: '4'
  }
  {
    name: 'Notifications__Worker__LeaseSeconds'
    value: '30'
  }
  {
    name: 'Notifications__Worker__RenewalSeconds'
    value: '10'
  }
  {
    name: 'Notifications__Worker__MaximumAttempts'
    value: '8'
  }
  {
    name: 'Notifications__Worker__RetryDelaySeconds__0'
    value: '5'
  }
  {
    name: 'Notifications__Worker__RetryDelaySeconds__1'
    value: '30'
  }
  {
    name: 'Notifications__Worker__RetryDelaySeconds__2'
    value: '120'
  }
  {
    name: 'Notifications__Worker__RetryDelaySeconds__3'
    value: '600'
  }
  {
    name: 'Notifications__Worker__RetryDelaySeconds__4'
    value: '3600'
  }
  {
    name: 'Notifications__Worker__RetryDelaySeconds__5'
    value: '3600'
  }
  {
    name: 'Notifications__Worker__RetryDelaySeconds__6'
    value: '3600'
  }
  {
    name: 'Notifications__ProcessEvidence__Enabled'
    value: 'false'
  }
  {
    name: 'MediaStorage__Provider'
    value: 'LOCAL'
  }
  {
    name: 'MediaStorage__LocalRoot'
    value: mediaMountPath
  }
  {
    name: 'Deployment__RequireDurableMediaMount'
    value: 'true'
  }
  {
    name: 'NOVELVERSE_COORDINATED_RELEASE'
    value: coordinatedRelease
  }
], !empty(allowedDevelopmentOrigin) ? [
  {
    name: 'Cors__AllowedOrigins__0'
    value: allowedDevelopmentOrigin
  }
] : [], hasPreviousCursorKey ? [
  {
    name: 'Notifications__Cursor__PreviousKeys__${cursorPreviousKeyId}'
    secretRef: 'notifications-cursor-previous'
  }
] : [], observabilityEnabled ? [
  {
    name: 'Observability__Enabled'
    value: 'true'
  }
  {
    name: 'Observability__SamplingRatio'
    value: observabilitySamplingRatio
  }
  {
    name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
    secretRef: 'application-insights-connection'
  }
  {
    name: 'OTEL_SERVICE_NAME'
    value: 'novelverse-api'
  }
  {
    name: 'OTEL_RESOURCE_ATTRIBUTES'
    value: 'deployment.environment.name=${deploymentEnvironmentName},service.version=${coordinatedRelease}'
  }
  {
    name: 'OTEL_DOTNET_EXPERIMENTAL_ASPNETCORE_DISABLE_URL_QUERY_REDACTION'
    value: 'false'
  }
  {
    name: 'OTEL_DOTNET_EXPERIMENTAL_HTTPCLIENT_DISABLE_URL_QUERY_REDACTION'
    value: 'false'
  }
] : [])

resource app 'Microsoft.App/containerApps@2025-07-01' = if (deploy) {
  name: appName
  location: location
  tags: tags
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identityId}': {}
    }
  }
  properties: {
    environmentId: environmentId
    workloadProfileName: workloadProfileName
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        allowInsecure: false
        external: false
        targetPort: 8080
        traffic: [
          {
            latestRevision: true
            weight: 100
          }
        ]
        transport: 'auto'
      }
      registries: [
        {
          identity: identityId
          server: registryLoginServer
        }
      ]
      secrets: secrets
    }
    template: {
      containers: [
        {
          name: 'novelverse-api'
          image: image
          env: environmentVariables
          probes: [
            {
              type: 'Liveness'
              httpGet: {
                path: '/api/v1/health/live'
                port: 8080
                scheme: 'HTTP'
              }
              initialDelaySeconds: 15
              periodSeconds: 15
              timeoutSeconds: 3
              failureThreshold: 3
              successThreshold: 1
            }
            {
              type: 'Readiness'
              httpGet: {
                path: '/api/v1/health/ready'
                port: 8080
                scheme: 'HTTP'
              }
              initialDelaySeconds: 10
              periodSeconds: 10
              timeoutSeconds: 5
              failureThreshold: 6
              successThreshold: 1
            }
          ]
          resources: {
            cpu: json(cpu)
            memory: memory
          }
          volumeMounts: [
            {
              mountPath: mediaMountPath
              volumeName: 'durable-media'
            }
          ]
        }
      ]
      scale: {
        minReplicas: minReplicas
        maxReplicas: maxReplicas
      }
      terminationGracePeriodSeconds: 60
      volumes: [
        {
          name: 'durable-media'
          storageName: mediaStorageName
          storageType: 'AzureFile'
        }
      ]
    }
  }
}

output appId string = deploy ? app.id : ''
output appName string = appName
output immutableImage string = image
output directIngressExternal bool = false
output revisionMode string = 'Single'
