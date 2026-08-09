param deploy bool
param deployAlerts bool
param location string
param applicationInsightsName string
param workbookName string
param workspaceId string
param actionGroupResourceId string
param minimumRequestCount int
param fiveXxPercentage int
param workerBacklogAgeSeconds int
param apiAppName string
param frontendAppName string
param mediaStorageAccountName string
param tags object

resource applicationInsights 'Microsoft.Insights/components@2020-02-02' = if (deploy) {
  name: applicationInsightsName
  location: location
  kind: 'web'
  tags: tags
  properties: {
    Application_Type: 'web'
    DisableLocalAuth: true
    Flow_Type: 'Bluefield'
    IngestionMode: 'LogAnalytics'
    Request_Source: 'rest'
    WorkspaceResourceId: workspaceId
    publicNetworkAccessForIngestion: 'Enabled'
    publicNetworkAccessForQuery: 'Enabled'
  }
}

var workbookContent = {
  version: 'Notebook/1.0'
  items: [
    {
      type: 1
      name: 'contract'
      content: {
        json: '# NovelVerse Beta operations\nAvailability, latency, dependency, Notifications, migration, Frontend health, and revision state. No product analytics or user-content dimensions.'
      }
    }
    {
      type: 3
      name: 'platform-health'
      content: {
        version: 'KqlItem/1.0'
        query: 'AzureMetrics | where TimeGenerated > ago(1h) and ResourceProvider == "MICROSOFT.APP" and MetricName == "Replicas" | where _ResourceId endswith "/${apiAppName}" or _ResourceId endswith "/${frontendAppName}" | summarize Running=min(Average) by _ResourceId, bin(TimeGenerated, 5m)'
        size: 0
        timeContext: { durationMs: 3600000 }
        queryType: 0
        resourceType: 'microsoft.operationalinsights/workspaces'
      }
    }
    {
      type: 3
      name: 'api-overview'
      content: {
        version: 'KqlItem/1.0'
        query: 'AppRequests | where TimeGenerated > ago(1h) | summarize Requests=count(), Failures=countif(toint(ResultCode) >= 500), P50=percentile(DurationMs, 50), P95=percentile(DurationMs, 95) by bin(TimeGenerated, 5m)'
        size: 0
        timeContext: { durationMs: 3600000 }
        queryType: 0
        resourceType: 'microsoft.operationalinsights/workspaces'
      }
    }
    {
      type: 3
      name: 'dependencies-worker'
      content: {
        version: 'KqlItem/1.0'
        query: 'union (AppDependencies | where TimeGenerated > ago(1h) | summarize Failures=countif(Success == false), P95=percentile(DurationMs, 95) by DependencyType), (AppMetrics | where TimeGenerated > ago(1h) and Name startswith "novelverse.notifications." | summarize Value=max(Sum) by Name)'
        size: 0
        timeContext: { durationMs: 3600000 }
        queryType: 0
        resourceType: 'microsoft.operationalinsights/workspaces'
      }
    }
    {
      type: 3
      name: 'platform-revisions'
      content: {
        version: 'KqlItem/1.0'
        query: 'union isfuzzy=true ContainerAppSystemLogs_CL, ContainerAppConsoleLogs_CL | where TimeGenerated > ago(1h) | project TimeGenerated, RevisionName_s, Log_s | order by TimeGenerated desc'
        size: 0
        timeContext: { durationMs: 3600000 }
        queryType: 0
        resourceType: 'microsoft.operationalinsights/workspaces'
      }
    }
  ]
  fallbackResourceIds: [ workspaceId ]
}

resource workbook 'Microsoft.Insights/workbooks@2023-06-01' = if (deploy) {
  name: workbookName
  location: location
  kind: 'shared'
  tags: tags
  properties: {
    category: 'workbook'
    displayName: 'NovelVerse Beta operations'
    serializedData: string(workbookContent)
    sourceId: workspaceId
    version: '1.0'
  }
}

var alertDefinitions = [
  {
    name: 'api-unavailable'
    description: 'The Beta API app reported fewer than one running replica during a sustained evaluation window.'
    severity: 1
    query: 'let Running=toscalar(AzureMetrics | where TimeGenerated > ago(10m) and ResourceProvider == "MICROSOFT.APP" and MetricName == "Replicas" and _ResourceId endswith "/${apiAppName}" | summarize min(Average)); print Breach=iff(isnull(Running) or Running < 1, 1, 0) | where Breach == 1'
  }
  {
    name: 'frontend-unavailable'
    description: 'The Beta Frontend app reported fewer than one running replica during a sustained evaluation window.'
    severity: 1
    query: 'let Running=toscalar(AzureMetrics | where TimeGenerated > ago(10m) and ResourceProvider == "MICROSOFT.APP" and MetricName == "Replicas" and _ResourceId endswith "/${frontendAppName}" | summarize min(Average)); print Breach=iff(isnull(Running) or Running < 1, 1, 0) | where Breach == 1'
  }
  {
    name: 'api-readiness-failure'
    description: 'The API readiness route failed repeatedly in Beta.'
    severity: 1
    query: 'AppRequests | where TimeGenerated > ago(10m) and Name has "health/ready" | summarize Failures=countif(Success == false) | where Failures >= 3'
  }
  {
    name: 'api-five-xx'
    description: 'The Beta API sustained an elevated 5xx ratio above the documented starting threshold.'
    severity: 2
    query: 'AppRequests | where TimeGenerated > ago(10m) and AppRoleName == "novelverse-api" | summarize Total=count(), Failures=countif(toint(ResultCode) >= 500) | where Total >= ${minimumRequestCount} and (100.0 * Failures / Total) >= ${fiveXxPercentage}'
  }
  {
    name: 'postgresql-connectivity'
    description: 'PostgreSQL dependency operations failed repeatedly in Beta.'
    severity: 1
    query: 'AppDependencies | where TimeGenerated > ago(10m) and DependencyType has "postgres" | summarize Failures=countif(Success == false) | where Failures >= 3'
  }
  {
    name: 'notifications-backlog-age'
    description: 'The oldest pending Notifications outbox event exceeded the Beta operational default.'
    severity: 2
    query: 'AppMetrics | where TimeGenerated > ago(10m) and Name == "novelverse.notifications.oldest_pending_seconds" | summarize Age=max(Sum) | where Age >= ${workerBacklogAgeSeconds}'
  }
  {
    name: 'notifications-dead-letter'
    description: 'At least one Notifications dead letter is present and requires owned triage.'
    severity: 2
    query: 'AppMetrics | where TimeGenerated > ago(10m) and Name == "novelverse.notifications.dead_lettered" | summarize DeadLetters=max(Sum) | where DeadLetters > 0'
  }
  {
    name: 'migration-failure'
    description: 'The one-shot migration job emitted a terminal failure classification.'
    severity: 0
    query: 'ContainerAppConsoleLogs_CL | where TimeGenerated > ago(30m) and ContainerName_s == "novelverse-migrations" and Log_s has_any ("failed", "cancelled", "Timed out") | summarize Failures=count() | where Failures > 0'
  }
  {
    name: 'aca-revision-unhealthy'
    description: 'ACA reported an unhealthy or failed revision state.'
    severity: 1
    query: 'ContainerAppSystemLogs_CL | where TimeGenerated > ago(10m) and Log_s has_any ("Unhealthy", "Failed", "probe failed") | summarize Failures=count() | where Failures >= 3'
  }
  {
    name: 'storage-signal'
    description: 'Azure Files reported a sustained availability signal requiring review; capacity paging awaits an owned threshold.'
    severity: 2
    query: 'AzureMetrics | where TimeGenerated > ago(15m) and ResourceProvider == "MICROSOFT.STORAGE" and MetricName == "Availability" and _ResourceId endswith "/${mediaStorageAccountName}" | summarize Lowest=min(Average) | where Lowest < 99'
  }
]

resource alertRules 'Microsoft.Insights/scheduledQueryRules@2023-12-01' = [for alert in alertDefinitions: if (deploy && deployAlerts) {
  name: take('${applicationInsightsName}-${alert.name}', 260)
  location: location
  tags: tags
  properties: {
    actions: {
      actionGroups: [ actionGroupResourceId ]
    }
    autoMitigate: true
    criteria: {
      allOf: [
        {
          query: alert.query
          operator: 'GreaterThan'
          threshold: 0
          timeAggregation: 'Count'
          failingPeriods: {
            minFailingPeriodsToAlert: 1
            numberOfEvaluationPeriods: 1
          }
        }
      ]
    }
    description: alert.description
    displayName: 'NovelVerse Beta ${alert.name}'
    enabled: true
    evaluationFrequency: 'PT5M'
    scopes: [ workspaceId ]
    severity: alert.severity
    skipQueryValidation: false
    targetResourceTypes: [ 'Microsoft.OperationalInsights/workspaces' ]
    windowSize: 'PT10M'
  }
}]

output applicationInsightsId string = deploy ? applicationInsights.id : ''
output workbookId string = deploy ? workbook.id : ''
output alertRuleNames array = deploy && deployAlerts ? map(alertDefinitions, alert => take('${applicationInsightsName}-${alert.name}', 260)) : []
