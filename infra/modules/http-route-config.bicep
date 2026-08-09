param deploy bool
param environmentName string
param routeConfigName string
param apiAppName string
param frontendAppName string
param customDomainName string
param customDomainCertificateId string

resource environment 'Microsoft.App/managedEnvironments@2026-01-01' existing = {
  name: environmentName
}

resource route 'Microsoft.App/managedEnvironments/httpRouteConfigs@2026-01-01' = if (deploy) {
  parent: environment
  name: routeConfigName
  properties: {
    customDomains: !empty(customDomainName) && !empty(customDomainCertificateId) ? [
      {
        bindingType: 'SniEnabled'
        certificateId: customDomainCertificateId
        name: customDomainName
      }
    ] : []
    rules: [
      {
        description: 'Preserve and route the path-separated API prefix.'
        routes: [
          {
            match: {
              caseSensitive: false
              pathSeparatedPrefix: '/api'
            }
          }
        ]
        targets: [
          { containerApp: apiAppName }
        ]
      }
      {
        description: 'Route all remaining paths to the standalone frontend.'
        routes: [
          {
            match: {
              caseSensitive: false
              prefix: '/'
            }
          }
        ]
        targets: [
          { containerApp: frontendAppName }
        ]
      }
    ]
  }
}

output fqdn string = deploy ? route!.properties.fqdn : ''
output routeName string = routeConfigName
