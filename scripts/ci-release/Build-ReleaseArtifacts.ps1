[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $RepositoryRoot,

    [Parameter(Mandatory)]
    [string] $Version,

    [string] $DotNetExecutable = 'dotnet'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'ReleaseTools.ps1')

$identity = ConvertFrom-ReleaseTag -Tag $Version
if ($identity.Version -cne $Version) {
    throw "Release version '$Version' must be the validated tag-derived version without a leading v."
}

$resolvedRoot = [System.IO.Path]::GetFullPath($RepositoryRoot)
if (-not [System.IO.Directory]::Exists($resolvedRoot)) {
    throw "Repository root '$RepositoryRoot' does not exist."
}
$solution = Join-Path $resolvedRoot 'Blasphemous.CustomBackgrounds.sln'
$modProject = Join-Path $resolvedRoot 'Blasphemous.CustomBackgrounds/Blasphemous.CustomBackgrounds.csproj'
$modPackageDirectory = Join-Path $resolvedRoot 'publish'
$nugetDirectory = Join-Path $resolvedRoot 'artifacts/release/nuget'
if (-not [System.IO.File]::Exists($solution) -or -not [System.IO.File]::Exists($modProject)) {
    throw "Expected release solution and Mod project under '$resolvedRoot'."
}
if ([System.IO.Directory]::Exists($nugetDirectory) -and
    @(Get-ChildItem -LiteralPath $nugetDirectory -Force -ErrorAction Stop).Count -gt 0) {
    throw "NuGet output directory '$nugetDirectory' must be empty before packing so stale packages cannot be mistaken for this build."
}

function Invoke-DotNetReleaseStep {
    param(
        [Parameter(Mandatory)] [string] $Label,
        [Parameter(Mandatory)] [string[]] $Arguments
    )

    Write-Output "dotnet $Label"
    & $DotNetExecutable @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet $Label failed with exit code $LASTEXITCODE."
    }
}

$common = @(
    "-p:Version=$Version",
    '-p:DeployToGame=false',
    '-p:GeneratePackageOnBuild=false'
)

Invoke-DotNetReleaseStep -Label 'restore (Release inputs)' -Arguments (@('restore', $solution) + $common)
Invoke-DotNetReleaseStep -Label 'build (Release, no automatic package on build)' -Arguments (@(
    'build', $solution, '--configuration', 'Release', '--no-restore'
) + $common)
Invoke-DotNetReleaseStep -Label 'test (Release, no build)' -Arguments (@(
    'test', $solution, '--configuration', 'Release', '--no-build', '--no-restore'
) + $common)

# Explicit packing is the only NuGet package producer for a release. The
# fresh package stays local until optional OIDC publication after the draft;
# it is never attached to GitHub.
[System.IO.Directory]::CreateDirectory($nugetDirectory) | Out-Null
Invoke-DotNetReleaseStep -Label 'pack (Release, explicit tag-derived NuGet version)' -Arguments (@(
    'pack', $modProject,
    '--configuration', 'Release',
    '--no-build',
    '--no-restore',
    '--output', $nugetDirectory,
    "-p:Version=$Version",
    "-p:PackageVersion=$Version",
    '-p:DeployToGame=false',
    '-p:GeneratePackageOnBuild=false'
))

$artifacts = Select-ReleaseArtifacts `
    -ModPackageDirectory $modPackageDirectory `
    -NuGetDirectory $nugetDirectory `
    -ExpectedVersion $Version
Write-Output "Packed Mod ZIP: $($artifacts.ModZipPath)"
Write-Output "Packed fresh NuGet package for publication checks: $($artifacts.NuGetPackagePath)"
