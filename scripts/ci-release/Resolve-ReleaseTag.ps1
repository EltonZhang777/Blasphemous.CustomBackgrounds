[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $RepositoryRoot,

    [string] $GitExecutable = 'git'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'ReleaseTools.ps1')

$rawTag = if (Test-Path 'Env:RELEASE_TAG') { [string] $env:RELEASE_TAG } else { '' }
$identity = ConvertFrom-ReleaseTag -Tag $rawTag

$head = Invoke-NativeCaptured -FilePath $GitExecutable -ArgumentList @(
    '-C', $RepositoryRoot, 'rev-parse', '--verify', '--end-of-options', 'HEAD^{commit}'
)
$headCommit = $head.StandardOutput.Trim()
if ($head.ExitCode -ne 0 -or [string]::IsNullOrWhiteSpace($headCommit)) {
    throw "Could not resolve the checked-out tag commit for release tag '$rawTag'."
}

$ancestry = Confirm-ReleaseCommitIsOnFetchedMain `
    -RepositoryRoot $RepositoryRoot `
    -TagCommit $headCommit `
    -GitExecutable $GitExecutable

if (-not [string]::IsNullOrEmpty($env:GITHUB_OUTPUT)) {
    [System.IO.File]::AppendAllText(
        $env:GITHUB_OUTPUT,
        "version=$($identity.Version)`ntitle=$($identity.Title)`n",
        [System.Text.UTF8Encoding]::new($false))
}

$title = $identity.Title
Write-Output "Validated release tag '$rawTag': version '$($identity.Version)', title '$title'."
Write-Output "Checked-out commit $($ancestry.TagCommit) is an ancestor of freshly fetched origin/main $($ancestry.MainCommit)."
