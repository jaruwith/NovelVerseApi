param deploy bool
param location string
param jobName string
param environmentId string
param workloadProfileName string
param registryLoginServer string
param migrationRepository string
@minLength(71)
@maxLength(71)
param migrationImageDigest string
param migrationIdentityId string
param keyVaultUri string
param migrationConnectionSecretName string
param expectedDatabaseName string
param lockTimeoutSeconds int
param replicaTimeoutSeconds int
param coordinatedRelease string
param tags object

var migrationImage = '${registryLoginServer}/${migrationRepository}@${migrationImageDigest}'
var migrationConnectionSecretUri = '${keyVaultUri}secrets/${migrationConnectionSecretName}'

resource job 'Microsoft.App/jobs@2025-07-01' = if (deploy) {
  name: jobName
  location: location
  tags: tags
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${migrationIdentityId}': {}
    }
  }
  properties: {
    configuration: {
      manualTriggerConfig: {
        parallelism: 1
        replicaCompletionCount: 1
      }
      registries: [
        {
          identity: migrationIdentityId
          server: registryLoginServer
        }
      ]
      replicaRetryLimit: 0
      replicaTimeout: replicaTimeoutSeconds
      secrets: [
        {
          identity: migrationIdentityId
          keyVaultUrl: migrationConnectionSecretUri
          name: 'database-migration-connection'
        }
      ]
      triggerType: 'Manual'
    }
    environmentId: environmentId
    template: {
      containers: [
        {
          env: [
            {
              name: 'ConnectionStrings__NovelVerse'
              secretRef: 'database-migration-connection'
            }
            {
              name: 'NOVELVERSE_MIGRATION_EXPECTED_DATABASE'
              value: expectedDatabaseName
            }
            {
              name: 'NOVELVERSE_MIGRATION_LOCK_TIMEOUT_SECONDS'
              value: string(lockTimeoutSeconds)
            }
            {
              name: 'NOVELVERSE_COORDINATED_RELEASE'
              value: coordinatedRelease
            }
          ]
          image: migrationImage
          name: 'novelverse-migrations'
          resources: {
            cpu: json('1.0')
            memory: '2Gi'
          }
        }
      ]
    }
    workloadProfileName: workloadProfileName
  }
}

output jobId string = deploy ? job.id : ''
output jobName string = deploy ? job.name : jobName
output provisioned bool = deploy
output migrationImage string = migrationImage
