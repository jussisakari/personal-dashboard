targetScope = 'resourceGroup'

@description('Azure region for all resources. Static Web App is always deployed to westeurope.')
param location string = resourceGroup().location

@description('Short project name used to build resource names.')
param projectName string = 'hki-dashboard'

@description('Digitransit API key (stored as a Function App setting).')
@secure()
param digitransitApiKey string

@description('HSL stop ID, e.g. HSL:1352148')
param busStopId string

@description('Bus line number shown in the UI')
param busLine string

@description('Bus headsign filter (optional)')
param busHeadsign string = ''

@description('Number of departures to show')
param busDeparturesCount string = '5'

@description('FMI weather station ID (numeric) or place name, e.g. 101009')
param weatherPlace string = '101009'

// Storage account name must be globally unique, lowercase, max 24 chars
var storageAccountName = toLower(take('st${replace(projectName, '-', '')}${uniqueString(resourceGroup().id)}', 24))

// ---------------------------------------------------------------------------
// Storage Account (required by Azure Functions)
// ---------------------------------------------------------------------------
resource storageAccount 'Microsoft.Storage/storageAccounts@2023-01-01' = {
  name: storageAccountName
  location: location
  sku: { name: 'Standard_LRS' }
  kind: 'StorageV2'
  properties: {
    minimumTlsVersion: 'TLS1_2'
    allowBlobPublicAccess: false
  }
}

// ---------------------------------------------------------------------------
// Application Insights (via Log Analytics workspace)
// ---------------------------------------------------------------------------
resource logAnalytics 'Microsoft.OperationalInsights/workspaces@2022-10-01' = {
  name: 'log-${projectName}'
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: 'appi-${projectName}'
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logAnalytics.id
  }
}

// ---------------------------------------------------------------------------
// Azure Functions (Consumption plan, Windows, .NET 8 isolated)
// ---------------------------------------------------------------------------
resource appServicePlan 'Microsoft.Web/serverfarms@2022-09-01' = {
  name: 'plan-${projectName}'
  location: location
  sku: {
    name: 'Y1'
    tier: 'Dynamic'
  }
  properties: {}
}

var storageConnectionString = 'DefaultEndpointsProtocol=https;AccountName=${storageAccount.name};AccountKey=${storageAccount.listKeys().keys[0].value};EndpointSuffix=core.windows.net'

resource functionApp 'Microsoft.Web/sites@2022-09-01' = {
  name: 'func-${projectName}'
  location: location
  kind: 'functionapp'
  properties: {
    serverFarmId: appServicePlan.id
    httpsOnly: true
    siteConfig: {
      netFrameworkVersion: 'v8.0'
      cors: {
        allowedOrigins: ['*']
      }
      appSettings: [
        { name: 'AzureWebJobsStorage',              value: storageConnectionString }
        { name: 'FUNCTIONS_EXTENSION_VERSION',      value: '~4' }
        { name: 'FUNCTIONS_WORKER_RUNTIME',         value: 'dotnet-isolated' }
        { name: 'WEBSITE_RUN_FROM_PACKAGE',         value: '1' }
        { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: appInsights.properties.ConnectionString }
        { name: 'DIGITRANSIT_API_KEY',              value: digitransitApiKey }
        { name: 'BUS_STOP_ID',                      value: busStopId }
        { name: 'BUS_LINE',                         value: busLine }
        { name: 'BUS_HEADSIGN',                     value: busHeadsign }
        { name: 'BUS_DEPARTURES_COUNT',             value: busDeparturesCount }
        { name: 'WEATHER_PLACE',                    value: weatherPlace }
      ]
    }
  }
}

// ---------------------------------------------------------------------------
// Azure Static Web App (Free tier, frontend hosting)
// Note: Static Web Apps are only available in a few regions.
// ---------------------------------------------------------------------------
resource staticWebApp 'Microsoft.Web/staticSites@2022-09-01' = {
  name: 'stapp-${projectName}'
  location: 'westeurope'
  sku: {
    name: 'Free'
    tier: 'Free'
  }
  properties: {}
}

// ---------------------------------------------------------------------------
// Outputs
// ---------------------------------------------------------------------------
output functionAppName string = functionApp.name
output functionAppUrl string = 'https://${functionApp.properties.defaultHostName}/api'
output staticWebAppName string = staticWebApp.name
output staticWebAppUrl string = 'https://${staticWebApp.properties.defaultHostname}'
