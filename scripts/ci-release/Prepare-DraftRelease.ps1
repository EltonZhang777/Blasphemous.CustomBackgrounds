[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $ModPackageDirectory,

    [Parameter(Mandatory)]
    [string] $NuGetDirectory,

    [string] $GhExecutable = 'gh'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'ReleaseTools.ps1')

# Only the validated event values cross this boundary as environment data.
# The raw tag is revalidated and title/version are checked against its identity.
$rawTag = if (Test-Path 'Env:RELEASE_TAG') { [string] $env:RELEASE_TAG } else { '' }
$version = if (Test-Path 'Env:RELEASE_VERSION') { [string] $env:RELEASE_VERSION } else { '' }
$title = if (Test-Path 'Env:RELEASE_TITLE') { [string] $env:RELEASE_TITLE } else { '' }

Invoke-DraftRelease `
    -Tag $rawTag `
    -Version $version `
    -Title $title `
    -ModPackageDirectory $ModPackageDirectory `
    -NuGetDirectory $NuGetDirectory `
    -GhExecutable $GhExecutable
