param(
    [string]$ApiBaseUrl = "http://localhost:5039"
)

$ErrorActionPreference = "Stop"
$runId = [Guid]::NewGuid().ToString("N").Substring(0, 10)
$headers = @{ Accept = "application/json" }

function Invoke-Json {
    param([string]$Method, [string]$Path, $Body = $null, $RequestHeaders = $headers)
    $parameters = @{
        Method = $Method
        Uri = "$ApiBaseUrl$Path"
        Headers = $RequestHeaders
    }
    if ($null -ne $Body) {
        $parameters.ContentType = "application/json"
        $parameters.Body = $Body | ConvertTo-Json -Depth 8
    }
    try {
        Invoke-RestMethod @parameters
    }
    catch {
        $status = $_.Exception.Response.StatusCode.value__
        $detail = $_.ErrorDetails.Message
        if ([string]::IsNullOrWhiteSpace($detail) -and $null -ne $_.Exception.Response) {
            $stream = $_.Exception.Response.GetResponseStream()
            if ($null -ne $stream) {
                $reader = [System.IO.StreamReader]::new($stream)
                try { $detail = $reader.ReadToEnd() } finally { $reader.Dispose() }
            }
        }
        if ([string]::IsNullOrWhiteSpace($detail)) { $detail = $_.Exception.Message }
        throw "HTTP $status for $Method $Path. $detail"
    }
}

$session = Invoke-Json POST "/api/v1/dev/auth/social-sign-in" @{
    provider = "GOOGLE"
    providerSubject = "integration-sprint-2-$runId"
    email = "integration-$runId@example.test"
    displayName = "Integration Test Creator"
}
$auth = @{ Accept = "application/json"; Authorization = "Bearer $($session.tokens.accessToken)" }

$documents = Invoke-Json GET "/api/v1/legal-documents/current" $null $auth
$requiredIds = @($documents | Where-Object {
    $_.isRequired -and $_.documentType -in @("TERMS_OF_SERVICE", "PRIVACY_NOTICE")
} | ForEach-Object { $_.id })
if ($requiredIds.Count -eq 0) { throw "No required activation documents were returned." }

$null = Invoke-Json POST "/api/v1/legal-acceptances" @{
    legalDocumentIds = $requiredIds
    acceptanceSource = "DEVELOPMENT"
} $auth
$creatorSlug = "integration-$runId"
$null = Invoke-Json PUT "/api/v1/users/me/profile" @{
    displayName = "Integration Test Creator"
    creatorSlug = $creatorSlug
} $auth

$category = (Invoke-Json GET "/api/v1/categories") |
    ForEach-Object { $_ } |
    Where-Object { $_.isActive } |
    Select-Object -First 1
if ($null -eq $category) { throw "No active story category is available for the smoke-test story." }
$categoryId = [string]$category.id

$story = Invoke-Json POST "/api/v1/creator/stories" @{
    title = "Integration Sprint 2 $runId"
    slug = $null
    synopsis = "Deterministic local smoke-test data"
    languageCode = "th"
    visibility = "PUBLIC"
    contentRating = "GENERAL"
    coverMediaAssetId = $null
    categoryIds = @($categoryId)
    tags = @("integration-test")
    storyType = "NOVEL"
    readingMode = "VERTICAL"
} $auth
$episode = Invoke-Json POST "/api/v1/creator/stories/$($story.id)/episodes" @{
    title = "Local vertical slice"
    episodeNumber = 1
    sortOrder = 1
    slug = $null
    synopsis = "Created by the Integration Sprint 2 smoke workflow"
    visibility = "PUBLIC"
} $auth
$content = Invoke-Json PUT "/api/v1/creator/stories/$($story.id)/episodes/$($episode.id)/content" @{
    blocks = @(@{ type = "TEXT"; textContent = "NovelVerse local integration smoke content $runId"; mediaAssetId = $null })
} $auth
$reloaded = Invoke-Json GET "/api/v1/creator/stories/$($story.id)/episodes/$($episode.id)/content" $null $auth
if ($reloaded.blocks.Count -ne 1 -or $reloaded.wordCount -lt 1) { throw "Persisted episode content did not reload." }

$story = Invoke-Json POST "/api/v1/creator/stories/$($story.id)/publish" $null $auth
$episode = Invoke-Json POST "/api/v1/creator/stories/$($story.id)/episodes/$($episode.id)/publish" $null $auth
$public = Invoke-Json GET "/api/v1/stories/$creatorSlug/$($story.slug)/episodes/$($episode.slug)/content"
if ($public.episodeId -ne $episode.id) { throw "Public episode content did not match the published episode." }

[pscustomobject]@{
    Result = "PASS"
    StoryId = $story.id
    EpisodeId = $episode.id
    WordCount = $public.wordCount
    PublicPath = "/api/v1/stories/$creatorSlug/$($story.slug)/episodes/$($episode.slug)/content"
}
