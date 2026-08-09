param location string
param apiIdentityName string
param migrationIdentityName string
param frontendIdentityName string
param registryName string
param runtimeKeyVaultName string
param migrationKeyVaultName string
param tags object

var acrPullRoleDefinitionId = subscriptionResourceId(
  'Microsoft.Authorization/roleDefinitions',
  '7f951dda-4ed3-4680-a7ca-43fe172d538d')
var keyVaultSecretsUserRoleDefinitionId = subscriptionResourceId(
  'Microsoft.Authorization/roleDefinitions',
  '4633458b-17de-408a-b874-0445c86b69e6')

resource apiIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = {
  name: apiIdentityName
  location: location
  tags: union(tags, { component: 'api-identity' })
}

resource migrationIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = {
  name: migrationIdentityName
  location: location
  tags: union(tags, { component: 'migration-identity' })
}

resource frontendIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = {
  name: frontendIdentityName
  location: location
  tags: union(tags, { component: 'frontend-pull-identity' })
}

resource registry 'Microsoft.ContainerRegistry/registries@2025-04-01' existing = {
  name: registryName
}

resource runtimeKeyVault 'Microsoft.KeyVault/vaults@2025-05-01' existing = {
  name: runtimeKeyVaultName
}

resource migrationKeyVault 'Microsoft.KeyVault/vaults@2025-05-01' existing = {
  name: migrationKeyVaultName
}

resource apiAcrPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, apiIdentity.id, acrPullRoleDefinitionId)
  scope: registry
  properties: {
    principalId: apiIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: acrPullRoleDefinitionId
  }
}

resource migrationAcrPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, migrationIdentity.id, acrPullRoleDefinitionId)
  scope: registry
  properties: {
    principalId: migrationIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: acrPullRoleDefinitionId
  }
}

resource frontendAcrPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, frontendIdentity.id, acrPullRoleDefinitionId)
  scope: registry
  properties: {
    principalId: frontendIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: acrPullRoleDefinitionId
  }
}

resource apiKeyVaultSecretsUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(runtimeKeyVault.id, apiIdentity.id, keyVaultSecretsUserRoleDefinitionId)
  scope: runtimeKeyVault
  properties: {
    principalId: apiIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: keyVaultSecretsUserRoleDefinitionId
  }
}

resource migrationKeyVaultSecretsUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(migrationKeyVault.id, migrationIdentity.id, keyVaultSecretsUserRoleDefinitionId)
  scope: migrationKeyVault
  properties: {
    principalId: migrationIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: keyVaultSecretsUserRoleDefinitionId
  }
}

output apiIdentity object = {
  id: apiIdentity.id
  clientId: apiIdentity.properties.clientId
  principalId: apiIdentity.properties.principalId
}
output migrationIdentity object = {
  id: migrationIdentity.id
  clientId: migrationIdentity.properties.clientId
  principalId: migrationIdentity.properties.principalId
}
output frontendIdentity object = {
  id: frontendIdentity.id
  clientId: frontendIdentity.properties.clientId
  principalId: frontendIdentity.properties.principalId
}
