[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Test-AbsoluteHttpUrl {
    [CmdletBinding()]
    [OutputType([bool])]
    param(
        [AllowEmptyString()]
        [string] $Value = ''
    )

    if ([string]::IsNullOrWhiteSpace($Value)) { return $false }
    $uri = $null
    if (-not [System.Uri]::TryCreate($Value, [System.UriKind]::Absolute, [ref] $uri)) { return $false }
    if (-not $uri.IsAbsoluteUri -or [string]::IsNullOrWhiteSpace($uri.Host)) { return $false }
    return ($uri.Scheme -eq 'http' -or $uri.Scheme -eq 'https')
}

function New-DiscordReleasePayload {
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [AllowEmptyString()]
        [string] $ReleaseName = '',

        [AllowEmptyString()]
        [string] $ReleaseTag = '',

        [Parameter(Mandatory)]
        [string] $ReleaseUrl
    )

    $displayName = $ReleaseName.Trim()
    if ([string]::IsNullOrWhiteSpace($displayName)) { $displayName = $ReleaseTag.Trim() }
    if ([string]::IsNullOrWhiteSpace($displayName)) { $displayName = 'GitHub release' }
    $payload = [ordered] @{
        content          = "$displayName was published: $ReleaseUrl"
        allowed_mentions = [ordered] @{
            parse = @()
        }
    }
    return ($payload | ConvertTo-Json -Depth 4 -Compress)
}

function Send-DiscordNotification {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string] $WebhookUrl,

        [Parameter(Mandatory)]
        [string] $PayloadJson
    )

    $client = [System.Net.Http.HttpClient]::new()
    $requestContent = $null
    $response = $null
    try {
        $requestContent = [System.Net.Http.StringContent]::new(
            $PayloadJson, [System.Text.Encoding]::UTF8, 'application/json')
        try {
            $response = $client.PostAsync($WebhookUrl, $requestContent).GetAwaiter().GetResult()
        }
        catch {
            # Discard the transport exception: its text can contain the webhook
            # URL or token, and only a generic failure belongs in the log.
            throw 'Discord notification request failed before an HTTP response was received.'
        }
        if (-not $response.IsSuccessStatusCode) {
            # Never read or print the response body or headers. The status code
            # alone is enough to make the failure actionable.
            throw "Discord notification failed with HTTP status $([int] $response.StatusCode)."
        }
    }
    finally {
        if ($null -ne $response) { $response.Dispose() }
        if ($null -ne $requestContent) { $requestContent.Dispose() }
        $client.Dispose()
    }
}

# The webhook arrives as environment data and is never written to output.
$webhookUrl = if (Test-Path 'Env:WEBHOOK_URL') { ([string] $env:WEBHOOK_URL).Trim() } else { '' }
if ([string]::IsNullOrWhiteSpace($webhookUrl)) {
    Write-Warning 'WEBHOOK_URL is not configured; skipping the Discord release notification.'
    return
}
if (-not (Test-AbsoluteHttpUrl -Value $webhookUrl)) {
    throw 'WEBHOOK_URL must be an absolute http or https URL; refusing to send the Discord release notification.'
}

$releaseName = if (Test-Path 'Env:RELEASE_NAME') { [string] $env:RELEASE_NAME } else { '' }
$releaseTag = if (Test-Path 'Env:RELEASE_TAG') { [string] $env:RELEASE_TAG } else { '' }
$releaseUrl = if (Test-Path 'Env:RELEASE_URL') { ([string] $env:RELEASE_URL).Trim() } else { '' }
if (-not (Test-AbsoluteHttpUrl -Value $releaseUrl)) {
    throw 'Release URL must be an absolute http or https URL; refusing to send the Discord release notification.'
}

$payloadJson = New-DiscordReleasePayload -ReleaseName $releaseName -ReleaseTag $releaseTag -ReleaseUrl $releaseUrl
Send-DiscordNotification -WebhookUrl $webhookUrl -PayloadJson $payloadJson
Write-Output 'Discord release notification delivered.'
