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
param coordinatedRelease string
param cpu string
param memory string
param minReplicas int
param maxReplicas int
param externalIngressEnabled bool
param tags object

var image = '${registryLoginServer}/${repository}@${imageDigest}'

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
        external: externalIngressEnabled
        targetPort: 3000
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
    }
    template: {
      containers: [
        {
          name: 'novelverse-web'
          image: image
          env: [
            {
              name: 'NOVELVERSE_COORDINATED_RELEASE'
              value: coordinatedRelease
            }
          ]
          probes: [
            {
              type: 'Liveness'
              httpGet: {
                path: '/health'
                port: 3000
                scheme: 'HTTP'
              }
              initialDelaySeconds: 10
              periodSeconds: 15
              timeoutSeconds: 3
              failureThreshold: 3
              successThreshold: 1
            }
            {
              type: 'Readiness'
              httpGet: {
                path: '/health'
                port: 3000
                scheme: 'HTTP'
              }
              initialDelaySeconds: 5
              periodSeconds: 10
              timeoutSeconds: 3
              failureThreshold: 6
              successThreshold: 1
            }
          ]
          resources: {
            cpu: json(cpu)
            memory: memory
          }
        }
      ]
      scale: {
        minReplicas: minReplicas
        maxReplicas: maxReplicas
      }
      terminationGracePeriodSeconds: 30
    }
  }
}

output appId string = deploy ? app.id : ''
output appName string = appName
output immutableImage string = image
output revisionMode string = 'Single'
