[CmdletBinding()]
param(
    [Parameter(Mandatory)][Uri]$BaseUrl,
    [Parameter(Mandatory)][string]$ApprovedHostname,
    [Parameter(Mandatory)][ValidateSet('Beta')][string]$Environment,
    [Parameter(Mandatory)][string]$CoordinatedRelease,
    [string]$AccessToken,
    [string]$PreviousRevisionCursor
)

$ErrorActionPreference = 'Stop'
if ($BaseUrl.Scheme -ne 'https' -or $BaseUrl.Host -ne $ApprovedHostname -or $BaseUrl.IsLoopback -or
    $BaseUrl.AbsolutePath -ne '/' -or $BaseUrl.Query -or $BaseUrl.Fragment -or -not $BaseUrl.IsDefaultPort -or
    $ApprovedHostname -match '(^|[.-])(prod|production)([.-]|$)' -or
    $CoordinatedRelease -notmatch '^v\d+\.\d+\.\d+') {
    throw 'Deployed E2E safety rejected the environment, host, or coordinated release identity.'
}
$origin = $BaseUrl.GetLeftPart([UriPartial]::Authority).TrimEnd('/')
function Request([string]$path, [string]$method = 'GET', [hashtable]$headers = @{}, $form = $null) {
    $arguments = @{ Uri = "$origin$path"; Method = $method; Headers = $headers; SkipHttpErrorCheck = $true; MaximumRedirection = 0 }
    if ($form) { $arguments.Form = $form }
    return Invoke-WebRequest @arguments
}
$expectedRoutes = [ordered]@{
    '/api/v1/health/live' = 200
    '/api/v1/health/ready' = 200
    '/api/v1/stories?pageSize=1' = 200
    '/health' = 200
    '/' = 200
    '/login' = 200
    '/notifications' = 200
}
foreach ($route in $expectedRoutes.Keys) {
    $response = Request $route
    if ($response.StatusCode -ne $expectedRoutes[$route]) { throw "Route validation failed for $route with status $($response.StatusCode)." }
    if ($response.BaseResponse.RequestMessage.RequestUri.Scheme -ne 'https' -or
        $response.BaseResponse.RequestMessage.RequestUri.Host -ne $ApprovedHostname) {
        throw "The exact approved HTTPS origin was not preserved for $route."
    }
    if ($route -eq '/api/v1/stories?pageSize=1') {
        try { $stories = $response.Content | ConvertFrom-Json }
        catch { throw 'Anonymous public story read did not return JSON.' }
        if ($null -eq $stories.items) { throw 'Anonymous public story read returned the wrong representation.' }
    }
}
$authBoundary = Request '/api/v1/notifications?pageSize=1'
if ($authBoundary.StatusCode -ne 401) { throw 'Anonymous Notifications API boundary did not return 401.' }
$corsProbe = Request '/api/v1/stories?pageSize=1' 'GET' @{ Origin = 'https://unapproved.invalid' }
if ($corsProbe.Headers['Access-Control-Allow-Origin']) { throw 'An unapproved broad CORS origin was accepted.' }
$proxyProbe = Request '/api/v1/stories?pageSize=1' 'GET' @{ 'X-Forwarded-Proto' = 'http' }
if ($proxyProbe.StatusCode -ne 200 -or
    ($proxyProbe.Headers.Location -and ([Uri]$proxyProbe.Headers.Location).Scheme -eq 'http')) {
    throw 'Forwarded-protocol spoof altered the approved HTTPS response contract.'
}

$mediaResult = 'SKIPPED_NO_BETA_ACTOR'
$deleteResult = 'SKIPPED_NO_BETA_ACTOR'
$cursorResult = 'SKIPPED_NO_PREVIOUS_CURSOR'
if (-not [string]::IsNullOrWhiteSpace($AccessToken)) {
    $auth = @{ Authorization = "Bearer $AccessToken" }
    $notifications = Request '/api/v1/notifications?pageSize=1' 'GET' $auth
    if ($notifications.StatusCode -ne 200) { throw 'Authenticated Notifications route failed.' }
    if ($PreviousRevisionCursor) {
        $cursorResponse = Request "/api/v1/notifications?pageSize=1&cursor=$([Uri]::EscapeDataString($PreviousRevisionCursor))" 'GET' $auth
        if ($cursorResponse.StatusCode -ne 200) { throw 'Previous-revision cursor did not survive the approved key overlap.' }
        $cursorResult = 'PASS'
    }
    $temporaryImage = Join-Path ([IO.Path]::GetTempPath()) "novelverse-beta-media-$([Guid]::NewGuid().ToString('N')).png"
    $media = $null
    try {
        [IO.File]::WriteAllBytes($temporaryImage, [Convert]::FromBase64String(
            'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9Y9ZPWQAAAAASUVORK5CYII='))
        $expectedHash = (Get-FileHash -LiteralPath $temporaryImage -Algorithm SHA256).Hash
        $upload = Request '/api/v1/media-assets' 'POST' $auth @{ file = Get-Item $temporaryImage; purpose = 'USER_AVATAR' }
        if ($upload.StatusCode -ne 201) { throw 'Azure Files-backed media upload failed.' }
        $media = $upload.Content | ConvertFrom-Json
        $downloadedImage = "$temporaryImage.download"
        $content = Invoke-WebRequest -Uri "$origin/api/v1/media-assets/$($media.id)/content" `
            -Method GET -SkipHttpErrorCheck -OutFile $downloadedImage -PassThru
        $actualHash = (Get-FileHash -LiteralPath $downloadedImage -Algorithm SHA256).Hash
        if ($content.StatusCode -ne 200 -or $actualHash -ne $expectedHash) { throw 'Media read/hash verification failed.' }
        $mediaResult = 'PASS'
        $deleted = Request "/api/v1/media-assets/$($media.id)" 'DELETE' $auth
        if ($deleted.StatusCode -ne 204) { throw 'Media delete failed.' }
        $afterDelete = Request "/api/v1/media-assets/$($media.id)/content"
        if ($afterDelete.StatusCode -ne 404) { throw 'Deleted media remained readable.' }
        $deleteResult = 'PASS'
    }
    finally {
        if ($media -and $deleteResult -ne 'PASS') {
            try { $null = Request "/api/v1/media-assets/$($media.id)" 'DELETE' $auth } catch { }
        }
        Remove-Item -LiteralPath $temporaryImage -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath "$temporaryImage.download" -Force -ErrorAction SilentlyContinue
    }
}
[pscustomobject]@{
    result = 'PASS'
    environment = $Environment
    coordinatedRelease = $CoordinatedRelease
    https = $true
    routeBoundary = 'PASS'
    anonymousStoryRead = 'PASS'
    authBoundary = 'PASS'
    notifications = $(if ($AccessToken) { 'PASS' } else { 'SKIPPED_NO_BETA_ACTOR' })
    media = $mediaResult
    mediaDelete = $deleteResult
    cursorOverlap = $cursorResult
    broadCorsRejected = $true
    forwardedProtocolSpoofResponseContract = 'PASS_PROVIDER_BEHAVIOR_REQUIRES_BETA_VALIDATION'
}
