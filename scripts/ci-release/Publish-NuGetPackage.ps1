[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('Check', 'Push')]
    [string] $Stage,

    [Parameter(Mandatory)]
    [string] $ModPackageDirectory,

    [Parameter(Mandatory)]
    [string] $NuGetDirectory,

    [Parameter(Mandatory)]
    [string] $Version,

    [string] $DotNetExecutable = 'dotnet',

    [string] $FlatContainerBaseUri = 'https://api.nuget.org/v3-flatcontainer'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'ReleaseTools.ps1')

function Set-PublishOutput {
    param(
        [Parameter(Mandatory)]
        [ValidateSet('true', 'false')]
        [string] $Publish
    )

    if (-not [string]::IsNullOrEmpty($env:GITHUB_OUTPUT)) {
        [System.IO.File]::AppendAllText(
            $env:GITHUB_OUTPUT,
            "publish=$Publish`n",
            [System.Text.UTF8Encoding]::new($false))
    }
}

function Protect-NuGetSecretText {
    param(
        [AllowNull()]
        [AllowEmptyString()]
        [string] $Text,

        [Parameter(Mandatory)]
        [AllowEmptyString()]
        [string] $Secret
    )

    if ([string]::IsNullOrEmpty($Text) -or [string]::IsNullOrEmpty($Secret)) {
        return [string] $Text
    }

    $protected = $Text
    $redactionValues = @($Secret)
    $trimmedSecret = $Secret.Trim()
    if ($trimmedSecret.Length -gt 0 -and $trimmedSecret -cne $Secret) {
        $redactionValues += $trimmedSecret
    }
    foreach ($value in ($redactionValues | Sort-Object -Property Length -Descending)) {
        $protected = $protected.Replace($value, '[REDACTED]')
    }
    return $protected
}

# Both stages independently verify that the local package filename, nuspec, and
# normalized core properties match this run's tag-derived release version.
$artifacts = Select-ReleaseArtifacts `
    -ModPackageDirectory $ModPackageDirectory `
    -NuGetDirectory $NuGetDirectory `
    -ExpectedVersion $Version
$packageId = $artifacts.NuGetPackageId
$normalizedVersion = $artifacts.NuGetNormalizedVersion

if ($Stage -eq 'Check') {
    # Presence only: never echo or otherwise inspect the configured username.
    # Ignoring the configured branch here prevents any network or tool call.
    if ([string]::IsNullOrWhiteSpace([string]$env:NUGET_USERNAME)) {
        Write-Warning 'NUGET_USERNAME is not configured; skipping NuGet authentication and publication. The GitHub draft release is retained; no NuGet credentials were requested and no package was published.'
        Set-PublishOutput -Publish 'false'
        return
    }

    $availability = Get-NuGetVersionAvailability `
        -PackageId $packageId `
        -NormalizedVersion $normalizedVersion `
        -FlatContainerBaseUri $FlatContainerBaseUri

    if ($availability.Availability -eq 'Occupied') {
        # An occupied identity says nothing about who published it or whether
        # its contents match this build. Never replace it or attribute a tag.
        Write-Warning "NuGet package $packageId version $normalizedVersion already exists on nuget.org. Skipping the effective push; the existing package was not replaced and its contents were not verified against the current build. The GitHub draft release is unaffected and remains available for inspection and retry."
        Set-PublishOutput -Publish 'false'
        return
    }
    if ($availability.Availability -ne 'Available') {
        throw "NuGet availability for package '$packageId' version '$normalizedVersion' was not recognized. Publication must stop rather than guess."
    }

    $reason = if ($availability.Reason -eq 'PackageIndexNotFound') {
        'no package index exists yet'
    }
    else {
        'the normalized version is not listed'
    }
    Write-Output "NuGet package $packageId version $normalizedVersion is available to publish ($reason). Configured OIDC login and push will proceed after this check."
    Set-PublishOutput -Publish 'true'
    return
}

# Push receives the login action's short-lived key only through the environment.
# dotnet nuget push reads NUGET_API_KEY itself; it is never placed in argv.
# No duplicate-suppression flag is used: an unexpected push conflict must fail.
$apiKey = [string] $env:NUGET_API_KEY
if ([string]::IsNullOrWhiteSpace($apiKey)) {
    throw 'NuGet authentication failed: NUGET_API_KEY is missing or empty. This is a failure, not a skip. The GitHub draft was retained for inspection and retry.'
}

$pushArguments = @(
    'nuget', 'push', $artifacts.NuGetPackagePath,
    '--source', 'https://api.nuget.org/v3/index.json'
)
try {
    $captured = Invoke-NativeCaptured -FilePath $DotNetExecutable -ArgumentList $pushArguments
}
catch {
    $safeStartError = Protect-NuGetSecretText -Text ([string] $_.Exception.Message) -Secret $apiKey
    throw "NuGet push could not be started. This is a failure, not a skip. The GitHub draft was retained; no automatic cleanup, deletion, or retry was attempted. $safeStartError"
}

$safeStdout = Protect-NuGetSecretText -Text ([string] $captured.StandardOutput) -Secret $apiKey
$safeStderr = Protect-NuGetSecretText -Text ([string] $captured.StandardError) -Secret $apiKey

if ($captured.ExitCode -ne 0) {
    $details = @()
    if (-not [string]::IsNullOrWhiteSpace($safeStdout)) { $details += $safeStdout.Trim() }
    if (-not [string]::IsNullOrWhiteSpace($safeStderr)) { $details += $safeStderr.Trim() }
    $detailText = if ($details.Count -gt 0) { " Tool output:`n$($details -join "`n")" } else { '' }
    throw "NuGet push failed with exit code $($captured.ExitCode). This is a failure, not a skip. The GitHub draft was retained; no automatic cleanup, deletion, or retry was attempted.$detailText"
}

# Redact before surfacing either stream. Successful tool output is still useful
# in the run log, but a derived credential or username must never appear there.
if (-not [string]::IsNullOrWhiteSpace($safeStdout)) { Write-Output $safeStdout }
if (-not [string]::IsNullOrWhiteSpace($safeStderr)) { Write-Output $safeStderr }
Write-Output "NuGet package $packageId version $normalizedVersion was pushed successfully using the short-lived OIDC key. The GitHub draft release was not modified by this stage."
