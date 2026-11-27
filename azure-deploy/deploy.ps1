<#
.SYNOPSIS
    Deploys the SoMockup portal (web/Uxc.Web with the uxc converter) to an Azure subscription.

.DESCRIPTION
    Creates or updates everything the site needs, then builds and runs it:

      1. Signs in to the tenant and selects the subscription.
      2. Registers the resource providers and creates the resource group.
      3. Deploys main.bicep: Log Analytics, Container Registry, Storage (the failures/successful archive),
         Key Vault (the Razorpay webhook secret), Azure Communication Services Email (an Azure-managed domain at
         once, plus your domain), a Linux App Service plan and web app with a managed identity, and the identity's
         role assignments. The app's settings (email endpoint and sender, archive, the Razorpay key id and key
         secret, a Key Vault reference for the webhook secret) are set by the template.
      4. Builds the container image in the registry ("az acr build": no local Docker needed). The build converts
         a golden mock-up and refuses an image whose converter is broken (below 95% on it).
      5. Restarts the app on the new image and waits until it answers.
      6. Prints the DNS records to add at your DNS host (GoDaddy) for the website and for email, and, once they
         resolve, binds somockup.com and www.somockup.com with free managed certificates and verifies the email
         domain. The app then switches to https://somockup.com and no-reply@somockup.com.

    Run it again after adding the DNS records, and whenever you want to deploy a new version. Every run is safe to
    repeat. The Razorpay key id and key secret are plain app settings (Razorpay__KeyId, Razorpay__KeySecret): the
    first run asks for them, later runs carry the app's current values over unchanged. To change them, set them on
    the web app (az webapp config appsettings set ... --settings Razorpay__KeyId=... Razorpay__KeySecret=...);
    the next run keeps the new values. The webhook secret is asked for on the first run and kept in Key Vault.

.PARAMETER SubscriptionId
    The Azure subscription to deploy to (a GUID).

.PARAMETER TenantId
    The Microsoft Entra tenant of that subscription (a GUID).

.EXAMPLE
    ./azure-deploy/deploy.ps1 -SubscriptionId 00000000-0000-0000-0000-000000000000 -TenantId 11111111-1111-1111-1111-111111111111

.EXAMPLE
    # Later runs: deploy a new version (the Razorpay settings are kept as they are).
    ./azure-deploy/deploy.ps1 -SubscriptionId <subscription> -TenantId <tenant>
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $SubscriptionId,

    [Parameter(Mandatory = $true)]
    [string] $TenantId,

    # Azure region for the app and its resources.
    [string] $Location = 'centralindia',

    [string] $ResourceGroup = 'rg-somockup',

    # Prefix for resource names: 3-15 lowercase letters, digits or hyphens, starting with a letter.
    [ValidatePattern('^[a-z][a-z0-9-]{2,14}$')]
    [string] $Name = 'somockup',

    [string] $Domain = 'somockup.com',

    [string] $BrandName = 'SoMockup',

    # Where Communication Services keeps its data, for example 'United States', 'Europe' or 'India'.
    [string] $DataLocation = 'United States',

    # App Service plan size. Conversions need memory: P1v3 (2 cores, 8 GB) or larger.
    [string] $AppServiceSku = 'P1v3',

    # The Razorpay webhook secret. Asked for on the first run when not given; stored only in Key Vault.
    # (The key id and key secret are not parameters: they are the web app's own settings, see the description.)
    [SecureString] $RazorpayWebhookSecret,

    # Shown on Contact Us and the policy pages (Razorpay checks them). Pass them on every run: they are app settings.
    [string] $LegalName = '',
    [string] $PostalAddress = '',
    [string] $SupportPhone = '',

    # The image tag to build and run (default: the git commit and the time).
    [string] $ImageTag,

    # Deploy the infrastructure and settings only, keeping the image the app already runs.
    [switch] $SkipBuild,

    # Build without the self-test conversion (not recommended).
    [switch] $SkipSelfTest,

    # Sign in with a device code (for shells without a browser).
    [switch] $UseDeviceCode,

    # Only stage the image build context and print where it is (no Azure calls).
    [switch] $StageOnly
)

# Version 1 only: Azure's JSON replies omit properties freely, and later versions throw on a missing property.
Set-StrictMode -Version 1
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$Repository = Split-Path -Parent $PSScriptRoot
$Template = Join-Path $PSScriptRoot 'main.bicep'
$ApiVersion = '2023-04-01'   # Microsoft.Communication
$EmailRecordKinds = @('Domain', 'SPF', 'DKIM', 'DKIM2')

# ---- Helpers -------------------------------------------------------------------------------------------------------

function Write-Step([string] $Text) {
    Write-Host ''
    Write-Host "==> $Text" -ForegroundColor Cyan
}

function Write-Note([string] $Text) {
    Write-Host "    $Text"
}

# Runs az. Secrets are never passed on the command line (see Invoke-Deployment), so a failure may name the arguments.
# -AllowFailure returns $null instead of throwing (and hides az's error text: the caller reports what is missing);
# -Stream shows az's output as it comes (long builds).
function Invoke-Az {
    param(
        [Parameter(Mandatory = $true)] [string[]] $Arguments,
        [switch] $Json,
        [switch] $AllowFailure,
        [switch] $Stream
    )
    $all = @($Arguments) + @('--only-show-errors')
    if ($Json) { $all += @('--output', 'json') }
    # Windows PowerShell turns a native command's redirected stderr into errors, which 'Stop' would make fatal.
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        if ($Stream) { & az @all | Out-Host; $output = $null }
        elseif ($AllowFailure) { $output = & az @all 2>$null }
        else { $output = & az @all }
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $previous }
    if ($code -ne 0) {
        if ($AllowFailure) { return $null }
        throw "az $($Arguments -join ' ') failed with exit code $code."
    }
    if ($Json) {
        $text = ($output | Out-String).Trim()
        if ($text) { return ($text | ConvertFrom-Json) }
        return ''
    }
    if ($null -eq $output) { return '' }
    return $output
}

function ConvertTo-PlainText([SecureString] $Secure) {
    if ($null -eq $Secure) { return '' }
    $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Secure)
    try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
}

function Write-JsonFile([string] $Path, $Value) {
    $json = $Value | ConvertTo-Json -Depth 20
    [IO.File]::WriteAllText($Path, $json, (New-Object Text.UTF8Encoding $false))
}

# Stable, globally unique resource names: the prefix plus 6 hex characters of a hash of subscription and group.
function Get-ResourceNames {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes("$SubscriptionId/$ResourceGroup".ToLowerInvariant()))
    }
    finally { $sha.Dispose() }
    $suffix = (($bytes[0..2] | ForEach-Object { $_.ToString('x2') }) -join '')
    $compact = ($Name -replace '[^a-z0-9]', '')
    if ($compact.Length -gt 12) { $compact = $compact.Substring(0, 12) }
    return [ordered]@{
        webApp        = "$Name-$suffix"
        plan          = "$Name-plan"
        registry      = "$($compact)acr$suffix"
        storage       = "$($compact)arc$suffix"
        keyVault      = "$compact-kv-$suffix"
        emailService  = "$Name-email-$suffix"
        communication = "$Name-acs-$suffix"
        logAnalytics  = "$Name-logs"
    }
}

# Copies only what the image build needs (sources, rules, vendored assets, version pins, one golden mock-up for
# the self-test), without bin/obj folders or local data, so the upload to the registry stays small.
function New-BuildContext {
    $stage = Join-Path ([IO.Path]::GetTempPath()) ("somockup-build-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
    $skip = @('bin', 'obj', 'App_Data', 'node_modules', '.vs', 'TestResults')

    function Copy-Filtered([string] $Source, [string] $Target) {
        if (Test-Path -LiteralPath $Source -PathType Leaf) {
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Target) | Out-Null
            Copy-Item -LiteralPath $Source -Destination $Target
            return
        }
        New-Item -ItemType Directory -Force -Path $Target | Out-Null
        foreach ($item in Get-ChildItem -LiteralPath $Source -Force) {
            if ($item.PSIsContainer) {
                if ($skip -contains $item.Name) { continue }
                Copy-Filtered $item.FullName (Join-Path $Target $item.Name)
            }
            else {
                Copy-Item -LiteralPath $item.FullName -Destination (Join-Path $Target $item.Name)
            }
        }
    }

    $paths = @(
        'global.json', 'Directory.Build.props', '.gitmodules', 'src', 'rules', 'vendor', 'tools/tessdata-version.json',
        'external/cssimg/global.json', 'external/cssimg/Directory.Build.props', 'external/cssimg/src',
        'external/cssimg/tools/chrome-version.json',
        'web/Uxc.Web',
        'tests/golden/synthetic/login-basic/mockup.png',
        'azure-deploy/Dockerfile', 'azure-deploy/chrome-no-sandbox.sh'
    )
    foreach ($relative in $paths) {
        $source = Join-Path $Repository $relative
        if (-not (Test-Path -LiteralPath $source)) {
            throw "The build needs '$relative', which is missing. Run this script from a complete clone (git submodule update --init for external/cssimg)."
        }
        Copy-Filtered $source (Join-Path $stage $relative)
    }
    return $stage
}

# The cssimg commit compiled into uxc (recorded in its artefacts). The staged copy has no git metadata, so it is read
# here and passed to the build.
function Get-CssimgCommit {
    $ErrorActionPreference = 'Continue'
    $commit = ''
    if (Get-Command git -ErrorAction SilentlyContinue) {
        $commit = (& git -C (Join-Path $Repository 'external/cssimg') rev-parse HEAD 2>$null)
        if ($LASTEXITCODE -ne 0) { $commit = '' }
    }
    $ErrorActionPreference = 'Stop'
    if ("$commit" -notmatch '^[0-9a-f]{40}$') {
        throw 'Could not read the external/cssimg commit. Run this script from a git clone with the submodule checked out (git submodule update --init).'
    }
    return "$commit".Trim()
}

function Get-StagedSize([string] $Path) {
    $bytes = (Get-ChildItem -LiteralPath $Path -Recurse -File | Measure-Object -Property Length -Sum).Sum
    return '{0:N1} MB' -f ($bytes / 1MB)
}

# Deploys main.bicep. Parameters (including any secrets) go through a temporary file that is deleted afterwards,
# so they never appear on a command line or in the deployment's logged arguments.
function Invoke-Deployment([bool] $DomainReady, [bool] $EmailVerified, [hashtable] $Secrets) {
    $parameters = [ordered]@{
        location            = @{ value = $Location }
        names               = @{ value = $Names }
        domain              = @{ value = $Domain }
        brandName           = @{ value = $BrandName }
        imageTag            = @{ value = $script:RunningTag }
        appServiceSku       = @{ value = $AppServiceSku }
        dataLocation        = @{ value = $DataLocation }
        customDomainReady   = @{ value = $DomainReady }
        emailDomainVerified = @{ value = $EmailVerified }
        legalName           = @{ value = $LegalName }
        postalAddress       = @{ value = $PostalAddress }
        supportPhone        = @{ value = $SupportPhone }
    }
    foreach ($key in $Secrets.Keys) { $parameters[$key] = @{ value = $Secrets[$key] } }
    $file = Join-Path ([IO.Path]::GetTempPath()) ("somockup-parameters-" + [guid]::NewGuid().ToString('N') + '.json')
    try {
        Write-JsonFile $file ([ordered]@{
                '$schema'      = 'https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#'
                contentVersion = '1.0.0.0'
                parameters     = $parameters
            })
        $deployment = Invoke-Az -Json -Arguments @(
            'deployment', 'group', 'create',
            '--resource-group', $ResourceGroup,
            '--name', ('somockup-' + (Get-Date -Format 'yyyyMMdd-HHmmss')),
            '--template-file', $Template,
            '--parameters', "@$file")
        return $deployment.properties.outputs
    }
    finally {
        Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue
    }
}

function Get-Site {
    return Invoke-Az -Json -AllowFailure -Arguments @('webapp', 'show', '--resource-group', $ResourceGroup, '--name', $Names.webApp)
}

# True when somockup.com and www.somockup.com are bound to the app with a certificate.
function Test-DomainReady {
    $site = Get-Site
    if (-not $site) { return $false }
    foreach ($hostName in @($Domain, "www.$Domain")) {
        $state = @($site.hostNameSslStates | Where-Object { $_.name -eq $hostName -and $_.sslState -eq 'SniEnabled' })
        if ($state.Count -eq 0) { return $false }
    }
    return $true
}

function Get-EmailDomainUrl([string] $Suffix = '') {
    return "https://management.azure.com/subscriptions/$SubscriptionId/resourceGroups/$ResourceGroup" +
        "/providers/Microsoft.Communication/emailServices/$($Names.emailService)/domains/$Domain$($Suffix)?api-version=$ApiVersion"
}

function Get-EmailDomain {
    return Invoke-Az -Json -AllowFailure -Arguments @('rest', '--method', 'get', '--url', (Get-EmailDomainUrl))
}

function Test-EmailVerified($EmailDomain) {
    if (-not $EmailDomain) { return $false }
    foreach ($kind in $EmailRecordKinds) {
        $state = $EmailDomain.properties.verificationStates.$kind
        if (-not $state -or $state.status -ne 'Verified') { return $false }
    }
    return $true
}

function Wait-Healthy([string] $HostName, [int] $Minutes) {
    $deadline = (Get-Date).AddMinutes($Minutes)
    while ((Get-Date) -lt $deadline) {
        try {
            $response = Invoke-WebRequest -Uri "https://$HostName/healthz" -UseBasicParsing -TimeoutSec 30
            if ($response.StatusCode -eq 200) { return $true }
        }
        catch { }
        Start-Sleep -Seconds 15
    }
    return $false
}

function Restart-Site([string] $HostName) {
    Invoke-Az -Arguments @('webapp', 'restart', '--resource-group', $ResourceGroup, '--name', $Names.webApp) | Out-Null
    Write-Note "Waiting for https://$HostName/healthz (the first start pulls the image; this can take several minutes)..."
    if (Wait-Healthy $HostName 20) {
        Write-Note 'The site is up.'
        return
    }
    Write-Warning ("The site did not answer within 20 minutes. Look at its log with: " +
        "az webapp log tail --resource-group $ResourceGroup --name $($Names.webApp)")
}

# ---- 0. Inputs ----------------------------------------------------------------------------------------------------

$guid = [guid]::Empty
if (-not [guid]::TryParse($SubscriptionId, [ref] $guid)) { throw "SubscriptionId '$SubscriptionId' is not a GUID." }
if (-not [guid]::TryParse($TenantId, [ref] $guid)) { throw "TenantId '$TenantId' is not a GUID." }
$Domain = $Domain.Trim().TrimEnd('.').ToLowerInvariant()
$Names = Get-ResourceNames

if (-not $ImageTag) {
    $commit = ''
    if (Get-Command git -ErrorAction SilentlyContinue) {
        $ErrorActionPreference = 'Continue'
        $commit = (& git -C $Repository rev-parse --short HEAD 2>$null)
        if ($LASTEXITCODE -ne 0) { $commit = '' }
        $ErrorActionPreference = 'Stop'
    }
    $ImageTag = (@($commit, (Get-Date -Format 'yyyyMMddHHmmss')) | Where-Object { $_ }) -join '-'
}

if ($StageOnly) {
    $stage = New-BuildContext
    Write-Host "Build context: $stage ($(Get-StagedSize $stage)), cssimg commit $(Get-CssimgCommit)"
    return
}

if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
    throw 'The Azure CLI (az) is required: https://learn.microsoft.com/cli/azure/install-azure-cli'
}

# ---- 1. Sign in ---------------------------------------------------------------------------------------------------

Write-Step "Signing in to tenant $TenantId"
$account = Invoke-Az -Json -AllowFailure -Arguments @('account', 'show')
if (-not $account -or $account.tenantId -ne $TenantId) {
    $login = @('login', '--tenant', $TenantId)
    if ($UseDeviceCode) { $login += '--use-device-code' }
    Invoke-Az -Arguments $login | Out-Null
}
Invoke-Az -Arguments @('account', 'set', '--subscription', $SubscriptionId) | Out-Null
$account = Invoke-Az -Json -Arguments @('account', 'show')
if ($account.id -ne $SubscriptionId -or $account.tenantId -ne $TenantId) {
    throw "Subscription $SubscriptionId is not in tenant $TenantId (az reports tenant $($account.tenantId))."
}
Write-Note "Subscription: $($account.name) ($SubscriptionId)"
Invoke-Az -Arguments @('bicep', 'install') -AllowFailure | Out-Null

# ---- 2. Providers and resource group ------------------------------------------------------------------------------

Write-Step 'Registering resource providers'
foreach ($provider in @('Microsoft.Web', 'Microsoft.ContainerRegistry', 'Microsoft.Storage', 'Microsoft.KeyVault',
        'Microsoft.Communication', 'Microsoft.OperationalInsights', 'Microsoft.Insights')) {
    Invoke-Az -Arguments @('provider', 'register', '--namespace', $provider, '--wait') | Out-Null
    Write-Note $provider
}

Write-Step "Resource group $ResourceGroup ($Location)"
$group = Invoke-Az -Json -AllowFailure -Arguments @('group', 'show', '--name', $ResourceGroup)
if ($group -and $group.properties.provisioningState -eq 'Deleting') {
    throw "Resource group $ResourceGroup is still being deleted. Run the script again once 'az group show --name $ResourceGroup' no longer finds it."
}
Invoke-Az -Arguments @('group', 'create', '--name', $ResourceGroup, '--location', $Location,
    '--tags', 'application=somockup', 'managed-by=azure-deploy/deploy.ps1') | Out-Null

# A deleted resource group leaves its Key Vault soft-deleted for 30 days, and the name stays taken until then. Bring it
# back (with its secrets) instead of failing the deployment on "a vault with the same name already exists".
$deletedVault = Invoke-Az -Json -AllowFailure -Arguments @('keyvault', 'show-deleted', '--name', $Names.keyVault)
if ($deletedVault) {
    Write-Note "Recovering the soft-deleted Key Vault $($Names.keyVault)"
    Invoke-Az -Arguments @('keyvault', 'recover', '--name', $Names.keyVault) | Out-Null
}

# ---- 3. Infrastructure --------------------------------------------------------------------------------------------

$siteExists = [bool](Get-Site)
$domainReady = Test-DomainReady
$emailVerified = Test-EmailVerified (Get-EmailDomain)

$secrets = @{}

# The Razorpay key id and key secret are plain app settings. The template rewrites every app setting, so the values
# the running app has now are read back and passed through unchanged; only a new site (or one still pointing at Key
# Vault) asks for them. They go to the template through the deleted-afterwards parameters file, never on a command line.
$razorpayKeyId = ''
$razorpayKeySecret = ''
if ($siteExists) {
    $current = Invoke-Az -Json -Arguments @('webapp', 'config', 'appsettings', 'list', '--resource-group', $ResourceGroup,
        '--name', $Names.webApp, '--query', "[?name=='Razorpay__KeyId' || name=='Razorpay__KeySecret']")
    foreach ($setting in @($current)) {
        if ($setting.name -eq 'Razorpay__KeyId') { $razorpayKeyId = [string] $setting.value }
        elseif ($setting.name -eq 'Razorpay__KeySecret') { $razorpayKeySecret = [string] $setting.value }
    }
    Remove-Variable current
}
if (-not $razorpayKeyId -or -not $razorpayKeySecret -or $razorpayKeyId.StartsWith('@') -or $razorpayKeySecret.StartsWith('@')) {
    Write-Step 'Razorpay live key (stored as the web app''s settings)'
    $razorpayKeyId = Read-Host 'Razorpay key id (rzp_live_...)'
    $razorpayKeySecret = ConvertTo-PlainText (Read-Host 'Razorpay key secret' -AsSecureString)
}
$razorpayKeyId = $razorpayKeyId.Trim()
if ($razorpayKeyId -notmatch '^rzp_live_[A-Za-z0-9]+$') {
    throw "The Razorpay key id must be a live key (rzp_live_...); the site has '$($razorpayKeyId.Split('_')[0..1] -join '_')_...'. Copy it from Razorpay Dashboard (Live Mode) > Account & Settings > API Keys and set Razorpay__KeyId on the web app."
}
if (-not $razorpayKeySecret.Trim()) { throw 'The Razorpay key secret is empty.' }
$secrets['razorpayKeyId'] = $razorpayKeyId
$secrets['razorpayKeySecret'] = $razorpayKeySecret.Trim()
Remove-Variable razorpayKeySecret

if (-not $siteExists -and -not $RazorpayWebhookSecret) {
    Write-Note 'Choose a webhook secret now and enter the same one in the Razorpay dashboard webhook later.'
    $RazorpayWebhookSecret = Read-Host 'Razorpay webhook secret' -AsSecureString
}
$plain = ConvertTo-PlainText $RazorpayWebhookSecret
if ($plain) { $secrets['razorpayWebhookSecret'] = $plain }
Remove-Variable plain
if (-not $siteExists -and -not $secrets.ContainsKey('razorpayWebhookSecret')) {
    throw 'The first deployment needs the Razorpay webhook secret: webhooks cannot be verified without it.'
}

if (-not $LegalName -or -not $PostalAddress -or -not $SupportPhone) {
    Write-Warning ('Contact Us and the policy pages will not show a business name, postal address or phone number. Razorpay ' +
        'checks them before activating payments: pass -LegalName, -PostalAddress and -SupportPhone.')
}

# The app keeps running its current image during a -SkipBuild run.
$script:RunningTag = $ImageTag
if ($SkipBuild -and $siteExists) {
    $fx = (Get-Site).siteConfig.linuxFxVersion
    if ($fx -match ':([^:]+)$') { $script:RunningTag = $Matches[1] }
}

Write-Step 'Deploying the Azure resources (main.bicep)'
$outputs = Invoke-Deployment $domainReady $emailVerified $secrets
$secrets.Clear()
$webApp = $outputs.webAppName.value
$defaultHost = $outputs.defaultHostName.value
$registry = $outputs.registryName.value
Write-Note "Web app:         $webApp ($defaultHost)"
Write-Note "Registry:        $($outputs.registryLoginServer.value)"
Write-Note "Archive storage: $($outputs.storageAccountName.value) (containers failures, successful)"
Write-Note "Key Vault:       $($outputs.keyVaultName.value)"
Write-Note "Email:           $($outputs.emailEndpoint.value), sending as $($outputs.emailFrom.value)"

# ---- 4. Image -----------------------------------------------------------------------------------------------------

if (-not $SkipBuild) {
    Write-Step "Building the image somockup-web:$ImageTag in $registry"
    $cssimgCommit = Get-CssimgCommit
    $stage = New-BuildContext
    Write-Note "Uploading the build context ($(Get-StagedSize $stage)); the build compiles uxc and the portal, fetches the pinned Chrome and OCR data and runs the self-test conversion."
    try {
        $selfTest = '1'
        if ($SkipSelfTest) { $selfTest = '0' }
        Invoke-Az -Stream -Arguments @('acr', 'build', '--registry', $registry, '--image', "somockup-web:$ImageTag",
            '--file', 'azure-deploy/Dockerfile', '--platform', 'linux/amd64', '--build-arg', "SELFTEST=$selfTest", '--build-arg', "CSSIMG_COMMIT=$cssimgCommit",
            '--timeout', '7200', $stage)
    }
    catch {
        throw ("The image build failed. Its log is above. If ACR Tasks are not available on this subscription " +
            "(some free and trial subscriptions), build azure-deploy/Dockerfile with Docker from a staged context " +
            "(-StageOnly prints one; pass --build-arg CSSIMG_COMMIT=$cssimgCommit) and push it to $($outputs.registryLoginServer.value)/somockup-web:$ImageTag, then rerun with -SkipBuild -ImageTag $ImageTag.")
    }
    finally {
        Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# ---- 5. Start -----------------------------------------------------------------------------------------------------

Write-Step 'Starting the site'
Restart-Site $defaultHost

# ---- 6. Domain and email ------------------------------------------------------------------------------------------

Write-Step "Custom domain $Domain"
$verificationId = $outputs.customDomainVerificationId.value
# The A record for the bare domain points at the app's inbound address, which its default host name resolves to.
$siteIp = '<the IP address of ' + $defaultHost + '>'
try {
    $address = [Net.Dns]::GetHostAddresses($defaultHost) | Where-Object { $_.AddressFamily -eq 'InterNetwork' } | Select-Object -First 1
    if ($address) { $siteIp = $address.IPAddressToString }
}
catch { }

$pendingHosts = @()
foreach ($hostName in @($Domain, "www.$Domain")) {
    $site = Get-Site
    if ($site.hostNames -notcontains $hostName) {
        $added = Invoke-Az -AllowFailure -Arguments @('webapp', 'config', 'hostname', 'add', '--resource-group', $ResourceGroup,
            '--webapp-name', $webApp, '--hostname', $hostName)
        if ($null -eq $added) { $pendingHosts += $hostName; continue }
        Write-Note "Bound $hostName"
    }
    $bound = @((Get-Site).hostNameSslStates | Where-Object { $_.name -eq $hostName -and $_.sslState -eq 'SniEnabled' })
    if ($bound.Count -gt 0) { continue }
    $certificate = @(Invoke-Az -Json -Arguments @('webapp', 'config', 'ssl', 'list', '--resource-group', $ResourceGroup) |
        Where-Object { $_.subjectName -eq $hostName -or ($_.hostNames -contains $hostName) }) | Select-Object -First 1
    if (-not $certificate) {
        Write-Note "Creating a free managed certificate for $hostName (a few minutes)..."
        $certificate = Invoke-Az -Json -AllowFailure -Arguments @('webapp', 'config', 'ssl', 'create', '--resource-group', $ResourceGroup,
            '--name', $webApp, '--hostname', $hostName)
    }
    if (-not $certificate) { $pendingHosts += $hostName; continue }
    $result = Invoke-Az -AllowFailure -Arguments @('webapp', 'config', 'ssl', 'bind', '--resource-group', $ResourceGroup, '--name', $webApp,
        '--certificate-thumbprint', $certificate.thumbprint, '--ssl-type', 'SNI', '--hostname', $hostName)
    if ($null -eq $result) { $pendingHosts += $hostName } else { Write-Note "HTTPS on $hostName" }
}

Write-Step "Email domain $Domain"
$emailDomain = Get-EmailDomain
if ($emailDomain -and -not (Test-EmailVerified $emailDomain)) {
    $body = Join-Path ([IO.Path]::GetTempPath()) ("somockup-verify-" + [guid]::NewGuid().ToString('N') + '.json')
    try {
        foreach ($kind in $EmailRecordKinds) {
            $state = $emailDomain.properties.verificationStates.$kind
            if ($state -and $state.status -in @('Verified', 'VerificationRequested', 'VerificationInProgress')) { continue }
            Write-JsonFile $body @{ verificationType = $kind }
            Invoke-Az -AllowFailure -Arguments @('rest', '--method', 'post', '--url', (Get-EmailDomainUrl '/initiateVerification'),
                '--body', "@$body") | Out-Null
        }
    }
    finally { Remove-Item -LiteralPath $body -Force -ErrorAction SilentlyContinue }
    Write-Note 'Verification requested; waiting up to 5 minutes...'
    $deadline = (Get-Date).AddMinutes(5)
    while ((Get-Date) -lt $deadline -and -not (Test-EmailVerified $emailDomain)) {
        Start-Sleep -Seconds 20
        $emailDomain = Get-EmailDomain
    }
}
$emailNowVerified = Test-EmailVerified $emailDomain
foreach ($kind in $EmailRecordKinds) {
    $status = 'unknown'
    if ($emailDomain -and $emailDomain.properties.verificationStates.$kind) { $status = $emailDomain.properties.verificationStates.$kind.status }
    Write-Note ("{0,-6} {1}" -f $kind, $status)
}

# ---- 7. Switch the site to the domain once it is ready --------------------------------------------------------------

$domainNowReady = Test-DomainReady
if ($domainNowReady -ne $domainReady -or $emailNowVerified -ne $emailVerified) {
    Write-Step 'Switching the site to the verified domain and sender'
    $script:RunningTag = $ImageTag
    if ($SkipBuild) {
        $fx = (Get-Site).siteConfig.linuxFxVersion
        if ($fx -match ':([^:]+)$') { $script:RunningTag = $Matches[1] }
    }
    $outputs = Invoke-Deployment $domainNowReady $emailNowVerified @{}
    Restart-Site $defaultHost
}

# ---- Summary ------------------------------------------------------------------------------------------------------

$records = @(
    [pscustomobject]@{ Purpose = 'Website'; Type = 'A'; Name = '@'; Value = $siteIp },
    [pscustomobject]@{ Purpose = 'Website'; Type = 'TXT'; Name = 'asuid'; Value = $verificationId },
    [pscustomobject]@{ Purpose = 'Website'; Type = 'CNAME'; Name = 'www'; Value = $defaultHost },
    [pscustomobject]@{ Purpose = 'Website'; Type = 'TXT'; Name = 'asuid.www'; Value = $verificationId }
)
if ($emailDomain -and $emailDomain.properties.verificationRecords) {
    foreach ($kind in @('Domain', 'SPF', 'DKIM', 'DKIM2', 'DMARC')) {
        $record = $emailDomain.properties.verificationRecords.$kind
        if ($record) { $records += [pscustomobject]@{ Purpose = "Email ($kind)"; Type = $record.type; Name = $record.name; Value = $record.value } }
    }
}
$hasDmarc = @($records | Where-Object { $_.Purpose -eq 'Email (DMARC)' }).Count -gt 0
if (-not $hasDmarc) {
    $records += [pscustomobject]@{ Purpose = 'Email (DMARC)'; Type = 'TXT'; Name = '_dmarc'; Value = "v=DMARC1; p=none; rua=mailto:support@$Domain" }
}

Write-Step 'Summary'
if ($domainNowReady) { Write-Note "Site:   https://$Domain (www and $defaultHost redirect to it)" }
else { Write-Note "Site:   https://$defaultHost (search engines are kept out until $Domain is attached)" }
if ($emailNowVerified) { Write-Note "Email:  sent as no-reply@$Domain" }
else { Write-Note "Email:  sent as $($outputs.emailFrom.value) until $Domain is verified for email" }
Write-Note "Logs:   az webapp log tail --resource-group $ResourceGroup --name $webApp"

if (-not $domainNowReady -or -not $emailNowVerified) {
    Write-Host ''
    Write-Host "Add these records at GoDaddy (My Products > $Domain > DNS > Add New Record), then run this script again:" -ForegroundColor Yellow
    $records | Format-Table -AutoSize -Wrap | Out-Host
    Write-Note 'GoDaddy names are relative to the domain: "@" is the domain itself. Remove any GoDaddy "Parked" A record'
    Write-Note 'for @ and any domain forwarding. A domain may have only ONE SPF (v=spf1) TXT record: if one exists'
    Write-Note '(for example for GoDaddy email), merge the include: entries into it instead of adding a second.'
    if ($pendingHosts.Count -gt 0) { Write-Note "Not bound yet: $($pendingHosts -join ', ') (their DNS records are missing or not yet visible)." }
}

Write-Host ''
Write-Host 'Remaining manual steps:' -ForegroundColor Yellow
Write-Note "1. Razorpay dashboard > Webhooks: https://$Domain/webhooks/razorpay with the events payment.captured and order.paid,"
Write-Note '   and the webhook secret you gave this script. Enable international payments (USD).'
Write-Note "2. Create the mailbox or forwarding for support@$Domain (shown on Contact Us; receives the contact form)."
Write-Note '3. Ask Azure support to raise the Communication Services email sending limits before launch if you expect volume.'
Write-Note "4. After $Domain is live: add it to Google Search Console and submit https://$Domain/sitemap.xml."
