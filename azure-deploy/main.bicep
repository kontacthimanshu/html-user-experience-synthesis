// Azure resources for the SoMockup portal (web/Uxc.Web with the uxc converter), deployed by deploy.ps1.
//
// Everything signs in with the web app's system-assigned managed identity; no key, connection string or password is
// stored in app settings:
//   * Container Registry  -> AcrPull                  (the app pulls its image)
//   * Storage (archive)   -> Storage Blob Data Contributor
//   * Key Vault           -> Key Vault Secrets User   (Razorpay secrets, as Key Vault references)
//   * Communication Svcs  -> Contributor on that one resource (sends email)
//
// Deploying again is safe and is how the script finishes the custom domain and email domain once their DNS records
// exist (customDomainReady, emailDomainVerified).

targetScope = 'resourceGroup'

@description('Azure region for the app, registry, storage, key vault and logs.')
param location string = resourceGroup().location

@description('Names of the resources (deploy.ps1 derives them from the name prefix and a stable suffix).')
param names object

@description('The public domain, for example somockup.com.')
param domain string

@description('The brand shown on the site and as the email sender name.')
param brandName string = 'SoMockup'

@description('The container image tag to run (built into the registry by deploy.ps1).')
param imageTag string

@description('App Service plan SKU. Conversions need memory: P1v3 (8 GB) or larger.')
param appServiceSku string = 'P1v3'

@description('Where Communication Services keeps its data, for example "United States", "Europe" or "India".')
param dataLocation string = 'United States'

@description('True once somockup.com and www are bound to the app with certificates: the site then uses the domain as its address, redirects other host names to it and allows indexing.')
param customDomainReady bool = false

@description('True once the email domain passed verification: mail is then sent from no-reply@<domain>.')
param emailDomainVerified bool = false

@description('Razorpay key id; empty keeps the value already in Key Vault.')
@secure()
param razorpayKeyId string = ''

@description('Razorpay key secret; empty keeps the value already in Key Vault.')
@secure()
param razorpayKeySecret string = ''

@description('Razorpay webhook secret; empty keeps the value already in Key Vault.')
@secure()
param razorpayWebhookSecret string = ''

@description('Business name shown on Contact Us (payment gateways require one).')
param legalName string = ''

@description('Postal address shown on Contact Us and the policies.')
param postalAddress string = ''

@description('Support telephone number shown on Contact Us and the policies (Razorpay usually asks for one).')
param supportPhone string = ''

var roles = {
  acrPull: '7f951dda-4ed3-4680-a7ca-43fe172d538d'
  storageBlobDataContributor: 'ba92f5b4-2d11-453d-a403-e96b0029c9fe'
  keyVaultSecretsUser: '4633458b-17de-408a-b874-0445c86b69e6'
  contributor: 'b24988ac-6180-42a0-ab88-20f7382dd24c'
}

var tags = {
  application: 'somockup'
  'managed-by': 'azure-deploy/deploy.ps1'
}

// ---- Logs -----------------------------------------------------------------------------------------------------------

resource logs 'Microsoft.OperationalInsights/workspaces@2022-10-01' = {
  name: names.logAnalytics
  location: location
  tags: tags
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
  }
}

// ---- Container registry ---------------------------------------------------------------------------------------------

resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: names.registry
  location: location
  tags: tags
  sku: { name: 'Basic' }
  properties: {
    adminUserEnabled: false
  }
}

// ---- Storage: the conversion archive (failures/ and successful/) -----------------------------------------------------

resource storage 'Microsoft.Storage/storageAccounts@2023-01-01' = {
  name: names.storage
  location: location
  tags: tags
  kind: 'StorageV2'
  sku: { name: 'Standard_LRS' }
  properties: {
    accessTier: 'Hot'
    allowBlobPublicAccess: false
    allowSharedKeyAccess: false
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
  }
}

resource blobs 'Microsoft.Storage/storageAccounts/blobServices@2023-01-01' = {
  parent: storage
  name: 'default'
}

resource failures 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-01-01' = {
  parent: blobs
  name: 'failures'
  properties: { publicAccess: 'None' }
}

resource successful 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-01-01' = {
  parent: blobs
  name: 'successful'
  properties: { publicAccess: 'None' }
}

// ---- Key Vault: Razorpay secrets ------------------------------------------------------------------------------------

resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: names.keyVault
  location: location
  tags: tags
  properties: {
    tenantId: subscription().tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 30
    publicNetworkAccess: 'Enabled'
  }
}

resource razorpayKeyIdSecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = if (!empty(razorpayKeyId)) {
  parent: vault
  name: 'razorpay-key-id'
  properties: { value: razorpayKeyId }
}

resource razorpayKeySecretSecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = if (!empty(razorpayKeySecret)) {
  parent: vault
  name: 'razorpay-key-secret'
  properties: { value: razorpayKeySecret }
}

resource razorpayWebhookSecretSecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = if (!empty(razorpayWebhookSecret)) {
  parent: vault
  name: 'razorpay-webhook-secret'
  properties: { value: razorpayWebhookSecret }
}

// ---- Email: Azure Communication Services ----------------------------------------------------------------------------

resource emailService 'Microsoft.Communication/emailServices@2023-04-01' = {
  name: names.emailService
  location: 'global'
  tags: tags
  properties: {
    dataLocation: dataLocation
  }
}

// Verified at once by Azure; sends as DoNotReply@<guid>.azurecomm.net until the custom domain is verified.
resource managedDomain 'Microsoft.Communication/emailServices/domains@2023-04-01' = {
  parent: emailService
  name: 'AzureManagedDomain'
  location: 'global'
  properties: {
    domainManagement: 'AzureManaged'
    userEngagementTracking: 'Disabled'
  }
}

// somockup.com: verified once the TXT/SPF/DKIM records Azure lists are added at the DNS host (deploy.ps1 prints them).
resource customDomain 'Microsoft.Communication/emailServices/domains@2023-04-01' = {
  parent: emailService
  name: domain
  location: 'global'
  properties: {
    domainManagement: 'CustomerManaged'
    userEngagementTracking: 'Disabled'
  }
}

resource noReply 'Microsoft.Communication/emailServices/domains/senderUsernames@2023-04-01' = if (emailDomainVerified) {
  parent: customDomain
  name: 'no-reply'
  properties: {
    username: 'no-reply'
    displayName: brandName
  }
}

resource communication 'Microsoft.Communication/communicationServices@2023-04-01' = {
  name: names.communication
  location: 'global'
  tags: tags
  properties: {
    dataLocation: dataLocation
    linkedDomains: emailDomainVerified ? [ managedDomain.id, customDomain.id ] : [ managedDomain.id ]
  }
  dependsOn: [ noReply ]
}

// ---- App Service ----------------------------------------------------------------------------------------------------

resource plan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: names.plan
  location: location
  tags: tags
  kind: 'linux'
  sku: {
    name: appServiceSku
    capacity: 1   // one instance: jobs, payments and Data Protection keys live on the app's /home storage
  }
  properties: {
    reserved: true
  }
}

var publicBaseUrl = customDomainReady ? 'https://${domain}' : 'https://${names.webApp}.azurewebsites.net'
var emailFrom = emailDomainVerified ? 'no-reply@${domain}' : 'DoNotReply@${managedDomain.properties.mailFromSenderDomain}'

resource web 'Microsoft.Web/sites@2023-12-01' = {
  name: names.webApp
  location: location
  tags: tags
  kind: 'app,linux,container'
  identity: { type: 'SystemAssigned' }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    clientAffinityEnabled: false
    siteConfig: {
      linuxFxVersion: 'DOCKER|${registry.properties.loginServer}/somockup-web:${imageTag}'
      acrUseManagedIdentityCreds: true
      alwaysOn: true
      healthCheckPath: '/healthz'
      http20Enabled: true
      minTlsVersion: '1.2'
      ftpsState: 'Disabled'
      appSettings: [
        { name: 'WEBSITES_PORT', value: '8080' }
        { name: 'WEBSITES_ENABLE_APP_SERVICE_STORAGE', value: 'true' }   // /home survives restarts and redeploys
        { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
        { name: 'Storage__Root', value: '/home/data' }
        { name: 'Portal__BrandName', value: brandName }
        { name: 'Portal__PublicBaseUrl', value: publicBaseUrl }
        { name: 'Portal__RedirectToPublicHost', value: string(customDomainReady) }
        { name: 'Portal__AllowIndexing', value: string(customDomainReady) }
        { name: 'Portal__BehindProxy', value: 'true' }
        { name: 'Portal__SupportEmail', value: 'support@${domain}' }
        { name: 'Portal__LegalName', value: legalName }
        { name: 'Portal__PostalAddress', value: postalAddress }
        { name: 'Portal__SupportPhone', value: supportPhone }
        { name: 'Razorpay__Mode', value: 'Live' }
        { name: 'Razorpay__KeyId', value: '@Microsoft.KeyVault(VaultName=${vault.name};SecretName=razorpay-key-id)' }
        { name: 'Razorpay__KeySecret', value: '@Microsoft.KeyVault(VaultName=${vault.name};SecretName=razorpay-key-secret)' }
        { name: 'Razorpay__WebhookSecret', value: '@Microsoft.KeyVault(VaultName=${vault.name};SecretName=razorpay-webhook-secret)' }
        { name: 'Email__Mode', value: 'AzureCommunicationServices' }
        { name: 'Email__Endpoint', value: 'https://${communication.properties.hostName}' }
        { name: 'Email__From', value: emailFrom }
        { name: 'Archive__Mode', value: 'AzureBlob' }
        { name: 'Archive__AccountUrl', value: storage.properties.primaryEndpoints.blob }
      ]
    }
  }
}

resource noFtp 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2023-12-01' = {
  parent: web
  name: 'ftp'
  properties: { allow: false }
}

resource noScmBasicAuth 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2023-12-01' = {
  parent: web
  name: 'scm'
  properties: { allow: false }
}

resource webLogs 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'to-log-analytics'
  scope: web
  properties: {
    workspaceId: logs.id
    logs: [ { categoryGroup: 'allLogs', enabled: true } ]
    metrics: [ { category: 'AllMetrics', enabled: true } ]
  }
}

// ---- Role assignments for the app's managed identity ----------------------------------------------------------------

resource pullImages 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, web.id, roles.acrPull)
  scope: registry
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.acrPull)
    principalId: web.identity.principalId
    principalType: 'ServicePrincipal'
  }
}

resource writeArchive 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storage.id, web.id, roles.storageBlobDataContributor)
  scope: storage
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.storageBlobDataContributor)
    principalId: web.identity.principalId
    principalType: 'ServicePrincipal'
  }
}

resource readSecrets 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, web.id, roles.keyVaultSecretsUser)
  scope: vault
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.keyVaultSecretsUser)
    principalId: web.identity.principalId
    principalType: 'ServicePrincipal'
  }
}

// Scoped to the one Communication Services resource. Azure documents a narrower custom role for sending
// (Microsoft.Communication/CommunicationServices/Read and Write, Microsoft.Communication/EmailServices/write);
// switch to it if your organisation requires least privilege.
resource sendEmail 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(communication.id, web.id, roles.contributor)
  scope: communication
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.contributor)
    principalId: web.identity.principalId
    principalType: 'ServicePrincipal'
  }
}

// ---- Outputs (read by deploy.ps1) -----------------------------------------------------------------------------------

output webAppName string = web.name
output defaultHostName string = web.properties.defaultHostName
output customDomainVerificationId string = web.properties.customDomainVerificationId
output registryName string = registry.name
output registryLoginServer string = registry.properties.loginServer
output emailServiceName string = emailService.name
output emailEndpoint string = 'https://${communication.properties.hostName}'
output emailFrom string = emailFrom
output storageAccountName string = storage.name
output keyVaultName string = vault.name
