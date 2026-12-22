Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression.FileSystem

# SemVer 2.0.0 using ASCII digits, with one optional lowercase "v" tag prefix.
# \A and \z keep surrounding whitespace or a trailing newline out of the match.
$script:ReleaseTagPattern = '\Av?(?<version>(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)(?:-(?:(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*))*))?(?:\+(?:[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?)\z'

function ConvertFrom-ReleaseTag {
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter(Mandatory)]
        [AllowEmptyString()]
        [string] $Tag
    )

    if (-not ($Tag -cmatch $script:ReleaseTagPattern)) {
        throw [System.ArgumentException]::new(
            "Tag '$Tag' is not a valid SemVer 2.0.0 release tag with an optional lowercase v prefix.")
    }

    $version = $Matches['version']
    [pscustomobject] @{
        PSTypeName = 'Blasphemous.CustomBackgrounds.ReleaseTagIdentity'
        Tag        = $Tag
        Version    = $version
        Title      = "Custom Backgrounds $version"
    }
}

function Invoke-NativeCaptured {
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter(Mandatory)]
        [string] $FilePath,

        [string[]] $ArgumentList = @()
    )

    $stdoutPath = [System.IO.Path]::GetTempFileName()
    $stderrPath = [System.IO.Path]::GetTempFileName()
    try {
        & $FilePath @ArgumentList 1> $stdoutPath 2> $stderrPath
        $exitCode = $LASTEXITCODE
        return [pscustomobject] @{
            ExitCode       = [int] $exitCode
            StandardOutput = [System.IO.File]::ReadAllText($stdoutPath)
            StandardError  = [System.IO.File]::ReadAllText($stderrPath)
        }
    }
    finally {
        [System.IO.File]::Delete($stdoutPath)
        [System.IO.File]::Delete($stderrPath)
    }
}

function Confirm-ReleaseCommitIsOnFetchedMain {
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter(Mandatory)]
        [string] $RepositoryRoot,

        [Parameter(Mandatory)]
        [string] $TagCommit,

        [string] $GitExecutable = 'git'
    )

    if (-not [System.IO.Directory]::Exists($RepositoryRoot)) {
        throw "Repository root '$RepositoryRoot' does not exist. Release ancestry cannot be established."
    }

    # This is deliberately a fresh, forward fetch of main without tags. Do not
    # substitute a potentially stale local ref or a tag fetched from the remote.
    $fetch = Invoke-NativeCaptured -FilePath $GitExecutable -ArgumentList @(
        '-C', $RepositoryRoot, 'fetch', '--no-tags', 'origin', 'main'
    )
    if ($fetch.ExitCode -ne 0) {
        $detail = $fetch.StandardError.Trim()
        throw "Could not freshly fetch origin/main without tags (git exit $($fetch.ExitCode)). Ancestry was not established. $detail"
    }

    $mainRevision = Invoke-NativeCaptured -FilePath $GitExecutable -ArgumentList @(
        '-C', $RepositoryRoot, 'rev-parse', '--verify', '--end-of-options', 'FETCH_HEAD^{commit}'
    )
    $mainCommit = $mainRevision.StandardOutput.Trim()
    if ($mainRevision.ExitCode -ne 0 -or [string]::IsNullOrWhiteSpace($mainCommit)) {
        throw "Could not resolve freshly fetched origin/main for repository '$RepositoryRoot'. Ancestry was not established."
    }

    $candidate = Invoke-NativeCaptured -FilePath $GitExecutable -ArgumentList @(
        '-C', $RepositoryRoot, 'rev-parse', '--verify', '--end-of-options', "${TagCommit}^{commit}"
    )
    $candidateCommit = $candidate.StandardOutput.Trim()
    if ($candidate.ExitCode -ne 0 -or [string]::IsNullOrWhiteSpace($candidateCommit)) {
        throw "Could not resolve the candidate release commit '$TagCommit'. Ancestry was not established."
    }

    $ancestorCheck = Invoke-NativeCaptured -FilePath $GitExecutable -ArgumentList @(
        '-C', $RepositoryRoot, 'merge-base', '--is-ancestor', $candidateCommit, $mainCommit
    )
    if ($ancestorCheck.ExitCode -eq 1) {
        throw "Release commit '$candidateCommit' is not an ancestor of freshly fetched origin/main ($mainCommit)."
    }
    if ($ancestorCheck.ExitCode -ne 0) {
        $detail = $ancestorCheck.StandardError.Trim()
        throw "Could not establish whether release commit '$candidateCommit' is an ancestor of freshly fetched origin/main ($mainCommit) (git exit $($ancestorCheck.ExitCode)). $detail"
    }

    [pscustomobject] @{
        PSTypeName = 'Blasphemous.CustomBackgrounds.ReleaseAncestry'
        TagCommit  = $candidateCommit
        MainCommit = $mainCommit
    }
}

function Get-SingleXmlChild {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [System.Xml.XmlNode] $Parent,
        [Parameter(Mandatory)] [string] $LocalName,
        [Parameter(Mandatory)] [string] $Context
    )

    $children = @($Parent.ChildNodes | Where-Object {
        $_.NodeType -eq [System.Xml.XmlNodeType]::Element -and $_.LocalName -ceq $LocalName
    })
    if ($children.Count -ne 1) {
        throw "$Context expected exactly one '$LocalName' element, found $($children.Count)."
    }
    return $children[0]
}

function Read-ZipXmlEntry {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [System.IO.Compression.ZipArchiveEntry] $Entry,
        [Parameter(Mandatory)] [string] $Description
    )

    $stream = $Entry.Open()
    $reader = [System.IO.StreamReader]::new($stream, [System.Text.Encoding]::UTF8, $true)
    try {
        [xml] $document = $reader.ReadToEnd()
        return $document
    }
    catch {
        throw "$Description entry '$($Entry.FullName)' is not valid XML: $($_.Exception.Message)"
    }
    finally {
        $reader.Dispose()
    }
}

function Select-ReleaseArtifacts {
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter(Mandatory)] [string] $ModPackageDirectory,
        [Parameter(Mandatory)] [string] $NuGetDirectory,
        [Parameter(Mandatory)] [string] $ExpectedVersion
    )

    $identity = ConvertFrom-ReleaseTag -Tag $ExpectedVersion
    if ($identity.Version -cne $ExpectedVersion) {
        throw "ExpectedVersion must be the tag-derived release version without a leading v, got '$ExpectedVersion'."
    }

    if (-not [System.IO.Directory]::Exists($ModPackageDirectory)) {
        throw "Expected exactly one Mod ZIP named 'CustomBackgrounds.zip', but directory '$ModPackageDirectory' does not exist."
    }
    $modArchives = @(Get-ChildItem -LiteralPath $ModPackageDirectory -Filter '*.zip' -File -ErrorAction Stop | Sort-Object Name)
    if ($modArchives.Count -ne 1) {
        $foundNames = @($modArchives | ForEach-Object { $_.Name }) -join ', '
        throw "Expected exactly one Mod ZIP in '$ModPackageDirectory', found $($modArchives.Count): $foundNames."
    }
    $modZip = $modArchives[0]
    if ($modZip.Name -cne 'CustomBackgrounds.zip') {
        throw "Mod ZIP '$($modZip.Name)' does not match the expected Mod ZIP 'CustomBackgrounds.zip'."
    }

    $modArchive = $null
    try {
        try {
            $modArchive = [System.IO.Compression.ZipFile]::OpenRead($modZip.FullName)
        }
        catch {
            throw "Mod ZIP '$($modZip.Name)' could not be opened as an archive: $($_.Exception.Message)"
        }
        $modEntries = @($modArchive.Entries)
        $pluginEntry = @($modEntries | Where-Object {
            $_.FullName -ceq 'plugins/CustomBackgrounds.dll' -and $_.Length -gt 0
        })
        if ($pluginEntry.Count -ne 1) {
            throw "Mod ZIP '$($modZip.Name)' does not contain plugins/CustomBackgrounds.dll."
        }
        $forbiddenEntry = @($modEntries | Where-Object {
            $_.FullName -match '(?i)\.(nupkg|snupkg)$'
        })
        if ($forbiddenEntry.Count -ne 0) {
            throw "Mod ZIP '$($modZip.Name)' unexpectedly contains a NuGet package: $(($forbiddenEntry.FullName) -join ', ')."
        }
    }
    finally {
        if ($null -ne $modArchive) { $modArchive.Dispose() }
    }

    if (-not [System.IO.Directory]::Exists($NuGetDirectory)) {
        throw "Expected exactly one NuGet package, but directory '$NuGetDirectory' does not exist."
    }
    $packages = @(Get-ChildItem -LiteralPath $NuGetDirectory -Filter '*.nupkg' -File -ErrorAction Stop | Sort-Object Name)
    if ($packages.Count -ne 1) {
        $foundNames = @($packages | ForEach-Object { $_.Name }) -join ', '
        throw "Expected exactly one NuGet package in '$NuGetDirectory', found $($packages.Count): $foundNames."
    }
    $package = $packages[0]

    $packageId = 'Blasphemous.CustomBackgrounds'
    # NuGet package filenames and core properties use normalized version identity.
    # The observed NuGet tooling keeps prerelease labels and drops build metadata.
    $normalizedVersion = ($identity.Version -split '\+', 2)[0]
    $expectedPackageName = "$packageId.$normalizedVersion.nupkg"
    if ($package.Name -cne $expectedPackageName) {
        throw "NuGet package filename '$($package.Name)' does not match expected '$expectedPackageName' (id '$packageId', normalized version '$normalizedVersion')."
    }

    $packageArchive = $null
    try {
        try {
            $packageArchive = [System.IO.Compression.ZipFile]::OpenRead($package.FullName)
        }
        catch {
            throw "NuGet package '$($package.Name)' could not be opened as an archive: $($_.Exception.Message)"
        }

        $nuspecEntries = @($packageArchive.Entries | Where-Object { $_.FullName -match '(?i)^[^/]+\.nuspec$' })
        if ($nuspecEntries.Count -ne 1) {
            throw "NuGet package '$($package.Name)' expected exactly one root nuspec entry, found $($nuspecEntries.Count)."
        }
        $nuspec = Read-ZipXmlEntry -Entry $nuspecEntries[0] -Description "NuGet package '$($package.Name)' nuspec"
        $metadata = Get-SingleXmlChild -Parent $nuspec.DocumentElement -LocalName 'metadata' -Context "NuGet package '$($package.Name)' nuspec"
        $nuspecId = (Get-SingleXmlChild -Parent $metadata -LocalName 'id' -Context "NuGet package '$($package.Name)' nuspec metadata").InnerText
        $nuspecVersion = (Get-SingleXmlChild -Parent $metadata -LocalName 'version' -Context "NuGet package '$($package.Name)' nuspec metadata").InnerText
        if ($nuspecId -cne $packageId) {
            throw "NuGet package '$($package.Name)' nuspec does not match expected package identity '$packageId' (found '$nuspecId')."
        }
        if ($nuspecVersion -cne $identity.Version) {
            throw "NuGet package '$($package.Name)' nuspec version '$nuspecVersion' does not match the release version '$($identity.Version)'."
        }

        $coreEntries = @($packageArchive.Entries | Where-Object {
            $_.FullName -match '(?i)^package/services/metadata/core-properties/[^/]+\.psmdcp$'
        })
        if ($coreEntries.Count -ne 1) {
            throw "NuGet package '$($package.Name)' expected exactly one core-properties entry, found $($coreEntries.Count)."
        }
        $core = Read-ZipXmlEntry -Entry $coreEntries[0] -Description "NuGet package '$($package.Name)' core properties"
        $coreId = (Get-SingleXmlChild -Parent $core.DocumentElement -LocalName 'identifier' -Context "NuGet package '$($package.Name)' core properties").InnerText
        $coreVersion = (Get-SingleXmlChild -Parent $core.DocumentElement -LocalName 'version' -Context "NuGet package '$($package.Name)' core properties").InnerText
        if ($coreId -cne $packageId) {
            throw "NuGet package '$($package.Name)' core-properties identifier '$coreId' does not match expected package identity '$packageId'."
        }
        if ($coreVersion -cne $normalizedVersion) {
            throw "NuGet package '$($package.Name)' core-properties version '$coreVersion' does not match the normalized package version '$normalizedVersion'."
        }
    }
    finally {
        if ($null -ne $packageArchive) { $packageArchive.Dispose() }
    }

    [pscustomobject] @{
        PSTypeName             = 'Blasphemous.CustomBackgrounds.ReleaseArtifacts'
        Version                = $identity.Version
        NuGetPackageId         = $packageId
        NuGetNormalizedVersion = $normalizedVersion
        ModZipPath             = $modZip.FullName
        NuGetPackagePath       = $package.FullName
    }
}

$script:ReleaseDraftNote = 'Draft prepared by the tag-driven release workflow. Review all assets and notes before publishing.'

function Get-RequiredJsonProperty {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [object] $Object,
        [Parameter(Mandatory)] [string] $Name,
        [Parameter(Mandatory)] [string] $Context
    )

    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) {
        throw "$Context is missing required property '$Name'. GitHub release inspection output was incomplete."
    }
    return $property.Value
}

function ConvertFrom-GhReleasePagesJson {
    [CmdletBinding()]
    param(
        [AllowEmptyString()] [string] $Json,
        [string] $Context = 'GitHub release inspection'
    )

    if ([string]::IsNullOrWhiteSpace($Json)) {
        throw "$Context returned no JSON output. Refusing to infer release state."
    }
    try {
        $pages = ConvertFrom-Json -InputObject $Json -NoEnumerate -ErrorAction Stop
    }
    catch {
        throw "$Context output could not be parsed as JSON: $($_.Exception.Message)"
    }
    if ($pages -isnot [System.Array]) {
        throw "$Context output was not the expected paginated JSON array. Refusing to infer release state."
    }

    $releases = [System.Collections.Generic.List[object]]::new()
    foreach ($page in $pages) {
        if ($page -isnot [System.Array]) {
            throw "$Context output contained a page that was not a JSON array. Refusing to infer release state."
        }
        foreach ($release in $page) {
            if ($null -eq $release) {
                throw "$Context output contained a null release record. Refusing to infer release state."
            }
            $releases.Add($release)
        }
    }
    return , $releases.ToArray()
}

function Get-GhReleases {
    [CmdletBinding()]
    param(
        [string] $GhExecutable = 'gh'
    )

    # Read all release pages, including drafts, through GitHub's REST API.
    # The CLI resolves {owner}/{repo} from GH_REPO or the checked-out origin.
    $inspection = Invoke-NativeCaptured -FilePath $GhExecutable -ArgumentList @(
        'api', '--paginate', '--slurp', 'repos/{owner}/{repo}/releases?per_page=100'
    )
    if ($inspection.ExitCode -ne 0) {
        $detail = $inspection.StandardError.Trim()
        if ([string]::IsNullOrEmpty($detail)) { $detail = $inspection.StandardOutput.Trim() }
        throw "Could not inspect GitHub releases (gh exit $($inspection.ExitCode)). Refusing to create or modify a release. $detail"
    }
    return , (ConvertFrom-GhReleasePagesJson -Json $inspection.StandardOutput)
}

function Get-ReleaseAssetNames {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [object] $Release,
        [Parameter(Mandatory)] [string] $Context
    )

    # Read the property directly: returning an array through a PowerShell
    # function would enumerate it and lose the distinction from one asset.
    $assetsProperty = $Release.PSObject.Properties['assets']
    if ($null -eq $assetsProperty) {
        throw "$Context is missing required property 'assets'. GitHub release inspection output was incomplete."
    }
    $assets = $assetsProperty.Value
    if ($assets -isnot [System.Array]) {
        throw "$Context property 'assets' was not an array. Refusing to infer existing assets."
    }
    $names = [System.Collections.Generic.List[string]]::new()
    foreach ($asset in $assets) {
        if ($null -eq $asset) {
            throw "$Context contained a null asset record. Refusing to infer existing assets."
        }
        $name = Get-RequiredJsonProperty -Object $asset -Name 'name' -Context "$Context asset"
        if ($name -isnot [string] -or [string]::IsNullOrWhiteSpace($name)) {
            throw "$Context contained an asset without a non-empty name. Refusing to infer existing assets."
        }
        $names.Add($name)
    }
    return , $names.ToArray()
}

function Select-DraftRelease {
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [AllowEmptyCollection()] [object[]] $Releases,
        [Parameter(Mandatory)] [string] $Tag
    )

    $matching = [System.Collections.Generic.List[object]]::new()
    foreach ($release in $Releases) {
        if ($null -eq $release) {
            throw 'GitHub release inspection contained a null release record. Refusing to infer release state.'
        }
        $tagName = Get-RequiredJsonProperty -Object $release -Name 'tag_name' -Context 'GitHub release'
        if ($tagName -isnot [string]) {
            throw "GitHub release property 'tag_name' was not a string. Refusing to infer release state."
        }
        if ($tagName -ceq $Tag) {
            $draft = Get-RequiredJsonProperty -Object $release -Name 'draft' -Context "GitHub release for literal tag '$Tag'"
            if ($draft -isnot [bool]) {
                throw "GitHub release property 'draft' for literal tag '$Tag' was not a boolean. Refusing to infer release state."
            }
            $matching.Add($release)
        }
    }

    $published = @($matching | Where-Object { $_.draft -eq $false })
    if ($published.Count -gt 0) {
        throw "A published GitHub release already exists for literal tag '$Tag'. Refusing to modify any release or upload an asset."
    }
    $drafts = @($matching | Where-Object { $_.draft -eq $true })
    if ($drafts.Count -gt 1) {
        throw "More than one draft GitHub release exists for literal tag '$Tag' ($($drafts.Count) found). Refusing to choose or modify a draft."
    }
    if ($drafts.Count -eq 1) {
        return [pscustomobject] @{
            PSTypeName = 'Blasphemous.CustomBackgrounds.GitHubReleaseState'
            State      = 'ExistingDraft'
            Release    = $drafts[0]
        }
    }
    return [pscustomobject] @{
        PSTypeName = 'Blasphemous.CustomBackgrounds.GitHubReleaseState'
        State      = 'Absent'
        Release    = $null
    }
}

function Invoke-DraftRelease {
    [CmdletBinding()]
    param(
        [AllowEmptyString()] [string] $Tag,
        [AllowEmptyString()] [string] $Version,
        [AllowEmptyString()] [string] $Title,
        [Parameter(Mandatory)] [string] $ModPackageDirectory,
        [Parameter(Mandatory)] [string] $NuGetDirectory,
        [string] $GhExecutable = 'gh'
    )

    # Validate all caller-supplied release identity and local artifacts before
    # inspecting or changing GitHub state.
    $identity = ConvertFrom-ReleaseTag -Tag $Tag
    if ($Version -cne $identity.Version) {
        throw "Release version '$Version' does not match the tag-derived version '$($identity.Version)'. Refusing to inspect or modify a release."
    }
    if ($Title -cne $identity.Title) {
        throw "Release title '$Title' does not match the tag-derived title '$($identity.Title)'. Refusing to inspect or modify a release."
    }
    $artifacts = Select-ReleaseArtifacts `
        -ModPackageDirectory $ModPackageDirectory `
        -NuGetDirectory $NuGetDirectory `
        -ExpectedVersion $Version

    $modAssetName = 'CustomBackgrounds.zip'
    if ([System.IO.Path]::GetFileName($artifacts.ModZipPath) -cne $modAssetName) {
        throw "Selected Mod artifact name is not '$modAssetName'. Refusing to attach an unexpected file name."
    }
    $nugetFileName = [System.IO.Path]::GetFileName($artifacts.NuGetPackagePath)
    Write-Output "Release artifacts validated: Mod ZIP '$modAssetName'; separately built NuGet package '$nugetFileName' (never attached to GitHub)."

    $releases = Get-GhReleases -GhExecutable $GhExecutable
    $selection = Select-DraftRelease -Releases $releases -Tag $Tag
    $mode = $selection.State
    $existing = $selection.Release
    $expectedFinalNames = [System.Collections.Generic.List[string]]::new()
    $oldName = $null
    $oldBody = $null
    $oldPrerelease = $false
    $existingId = $null

    if ($mode -eq 'ExistingDraft') {
        $context = "Existing draft GitHub release for literal tag '$Tag'"
        $existingId = Get-RequiredJsonProperty -Object $existing -Name 'id' -Context $context
        if ($existingId -isnot [long] -and $existingId -isnot [int]) {
            throw "$context had no numeric 'id'. Refusing to modify it."
        }
        $oldName = Get-RequiredJsonProperty -Object $existing -Name 'name' -Context $context
        $oldBody = Get-RequiredJsonProperty -Object $existing -Name 'body' -Context $context
        $oldPrerelease = Get-RequiredJsonProperty -Object $existing -Name 'prerelease' -Context $context
        if ($oldPrerelease -isnot [bool]) {
            throw "$context property 'prerelease' was not a boolean. Refusing to modify it."
        }
        if ($null -ne $oldName -and $oldName -isnot [string]) {
            throw "$context property 'name' was neither a string nor null. Refusing to modify it."
        }
        if ($null -ne $oldBody -and $oldBody -isnot [string]) {
            throw "$context property 'body' was neither a string nor null. Refusing to modify it."
        }

        $assetNames = Get-ReleaseAssetNames -Release $existing -Context $context
        $existingTargetCount = @($assetNames | Where-Object { $_ -ceq $modAssetName }).Count
        if ($existingTargetCount -gt 1) {
            throw "$context contains $existingTargetCount assets named '$modAssetName'. Refusing to replace an ambiguous asset set."
        }
        $unexpectedNames = @($assetNames | Where-Object { $_ -cne $modAssetName })
        if ($unexpectedNames.Count -gt 0) {
            $displayNames = @($unexpectedNames | ForEach-Object { "'$_'" }) -join ', '
            Write-Warning "Existing draft for literal tag '$Tag' has unexpected asset(s): $displayNames. The workflow is preserving them and will not delete or modify them."
        }
        foreach ($name in $unexpectedNames) { $expectedFinalNames.Add($name) }
        $expectedFinalNames.Add($modAssetName)

        Write-Output "Reusing the existing draft for literal tag '$Tag'. Preserving its title, notes, and prerelease flag ($oldPrerelease)."
        $uploadArgs = @('release', 'upload', $Tag, $artifacts.ModZipPath)
        if ($existingTargetCount -eq 1) {
            Write-Output "Replacing the existing '$modAssetName' with the fresh build using gh --clobber. gh deletes the old asset before uploading the replacement; this replacement is not atomic."
            $uploadArgs += '--clobber'
        }
        else {
            Write-Output "The draft has no existing '$modAssetName'; uploading the fresh build without deleting any asset."
        }
    }
    elseif ($mode -eq 'Absent') {
        $expectedFinalNames.Add($modAssetName)
        Write-Output "No GitHub release exists for literal tag '$Tag'. Creating a draft titled '$Title' with only the expected Mod ZIP to follow."

        # Create metadata and attach the asset as separate CLI operations. A
        # failed upload must leave the draft in place; there is no cleanup path.
        $createArgs = @(
            'release', 'create', $Tag, '--draft', '--verify-tag', '--title', $Title, '--notes', $script:ReleaseDraftNote
        )
        $create = Invoke-NativeCaptured -FilePath $GhExecutable -ArgumentList $createArgs
        if ($create.ExitCode -ne 0) {
            $detail = $create.StandardError.Trim()
            if ([string]::IsNullOrEmpty($detail)) { $detail = $create.StandardOutput.Trim() }
            throw "Could not create the GitHub draft for literal tag '$Tag' (gh exit $($create.ExitCode)). No cleanup was attempted; a draft may exist and must be inspected before retry. $detail"
        }
        if (-not [string]::IsNullOrWhiteSpace($create.StandardOutput)) {
            Write-Output $create.StandardOutput.Trim()
        }
        $uploadArgs = @('release', 'upload', $Tag, $artifacts.ModZipPath)
    }

    $upload = Invoke-NativeCaptured -FilePath $GhExecutable -ArgumentList $uploadArgs
    if ($upload.ExitCode -ne 0) {
        $detail = $upload.StandardError.Trim()
        if ([string]::IsNullOrEmpty($detail)) { $detail = $upload.StandardOutput.Trim() }
        if ($mode -eq 'ExistingDraft' -and @($uploadArgs | Where-Object { $_ -ceq '--clobber' }).Count -eq 1) {
            throw "Could not replace '$modAssetName' in the existing draft for literal tag '$Tag' (gh exit $($upload.ExitCode)). The draft is retained for inspection and retry. Replacement is not atomic: gh may already have deleted the previous asset before the upload failed. $detail"
        }
        throw "Could not upload '$modAssetName' to the draft for literal tag '$Tag' (gh exit $($upload.ExitCode)). The draft is retained for inspection and retry and was not deleted. $detail"
    }
    if (-not [string]::IsNullOrWhiteSpace($upload.StandardOutput)) {
        Write-Output $upload.StandardOutput.Trim()
    }

    # A read-after-write check catches incomplete or unexpected results. Any
    # failure from here on reports failure while retaining the draft unchanged.
    try {
        $afterReleases = Get-GhReleases -GhExecutable $GhExecutable
        $afterSelection = Select-DraftRelease -Releases $afterReleases -Tag $Tag
    }
    catch {
        throw "Post-write verification for literal tag '$Tag' failed: $($_.Exception.Message) The draft is retained for inspection and retry; it was not deleted."
    }
    if ($afterSelection.State -ne 'ExistingDraft') {
        throw "Post-write verification expected one draft for literal tag '$Tag', but none was found. The draft state was not modified further."
    }
    $after = $afterSelection.Release
    $afterContext = "Draft GitHub release after write for literal tag '$Tag'"
    $afterId = Get-RequiredJsonProperty -Object $after -Name 'id' -Context $afterContext
    $afterName = Get-RequiredJsonProperty -Object $after -Name 'name' -Context $afterContext
    $afterBody = Get-RequiredJsonProperty -Object $after -Name 'body' -Context $afterContext
    $afterPrerelease = Get-RequiredJsonProperty -Object $after -Name 'prerelease' -Context $afterContext
    if ($afterPrerelease -isnot [bool]) {
        throw "Post-write verification failed: '$afterContext' prerelease state was not a boolean. The draft is retained for inspection and retry."
    }
    try {
        $afterNames = Get-ReleaseAssetNames -Release $after -Context $afterContext
    }
    catch {
        throw "Post-write verification failed: $($_.Exception.Message) The draft is retained for inspection and retry."
    }

    if ($mode -eq 'Absent') {
        if ($afterName -cne $Title -or $afterBody -cne $script:ReleaseDraftNote) {
            throw "Post-write verification found unexpected draft title or notes for literal tag '$Tag'. The draft is retained for inspection; it was not edited or deleted."
        }
    }
    else {
        if ($afterId -ne $existingId -or $afterName -cne $oldName -or $afterBody -cne $oldBody -or $afterPrerelease -ne $oldPrerelease) {
            throw "Post-write verification found that existing draft identity, title, notes, or prerelease state did not remain unchanged for literal tag '$Tag'. The draft is retained for inspection; it was not edited or deleted."
        }
    }

    $assetSetMatches = $afterNames.Count -eq $expectedFinalNames.Count
    if ($assetSetMatches) {
        foreach ($expectedName in $expectedFinalNames) {
            $actualCount = @($afterNames | Where-Object { $_ -ceq $expectedName }).Count
            $expectedCount = @($expectedFinalNames | Where-Object { $_ -ceq $expectedName }).Count
            if ($actualCount -ne $expectedCount) { $assetSetMatches = $false; break }
        }
    }
    if (-not $assetSetMatches) {
        throw "Post-write verification found an unexpected asset set on the draft for literal tag '$Tag'. Expected: $($expectedFinalNames -join ', '); found: $($afterNames -join ', '). The draft is retained for inspection; no asset was deleted."
    }

    if ($mode -eq 'Absent') {
        Write-Output "Created draft GitHub release for literal tag '$Tag' with title '$Title' and only asset '$modAssetName'. The draft was not published."
    }
    else {
        Write-Output "Updated draft GitHub release for literal tag '$Tag' with the fresh '$modAssetName'. Existing title, notes, prerelease flag ($oldPrerelease), and other assets were preserved."
    }
}

function Get-NuGetFlatContainerIndexUri {
    [CmdletBinding()]
    [OutputType([uri])]
    param(
        [Parameter(Mandatory)]
        [string] $PackageId,

        [string] $FlatContainerBaseUri = 'https://api.nuget.org/v3-flatcontainer'
    )

    if ($PackageId -cnotmatch '\A[A-Za-z0-9]+(?:[._-][A-Za-z0-9]+)*\z') {
        throw "NuGet package id '$PackageId' is not a valid flat-container path segment."
    }

    $baseUri = $null
    if (-not [uri]::TryCreate($FlatContainerBaseUri, [System.UriKind]::Absolute, [ref] $baseUri)) {
        throw "NuGet flat-container base URI '$FlatContainerBaseUri' is not an absolute URI."
    }
    $isAllowedTransport = $baseUri.Scheme -eq 'https' -or ($baseUri.Scheme -eq 'http' -and $baseUri.IsLoopback)
    if (-not $isAllowedTransport -or -not [string]::IsNullOrEmpty($baseUri.UserInfo) -or
        -not [string]::IsNullOrEmpty($baseUri.Query) -or -not [string]::IsNullOrEmpty($baseUri.Fragment)) {
        throw "NuGet flat-container base URI must use HTTPS, except for loopback test servers, and must not carry credentials, a query, or a fragment."
    }

    # Flat-container package paths always use the lowercased package id. The
    # version list itself is the authority for normalized package identities.
    $lowerPackageId = $PackageId.ToLowerInvariant()
    $trimmedBaseUri = $baseUri.AbsoluteUri.TrimEnd('/')
    return [uri] "$trimmedBaseUri/$lowerPackageId/index.json"
}

function ConvertFrom-NuGetFlatContainerIndexResponse {
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter(Mandatory)]
        [string] $PackageId,

        [Parameter(Mandatory)]
        [string] $NormalizedVersion,

        [Parameter(Mandatory)]
        [int] $StatusCode,

        [AllowNull()]
        [AllowEmptyString()]
        [string] $Content = ''
    )

    $result = [ordered] @{
        PSTypeName        = 'Blasphemous.CustomBackgrounds.NuGetVersionAvailability'
        PackageId         = $PackageId
        NormalizedVersion = $NormalizedVersion
        StatusCode        = $StatusCode
        Availability      = $null
        Reason            = $null
    }

    if ($StatusCode -eq 404) {
        # No package has been published under this id yet, so the normalized
        # version is absent rather than occupied.
        $result.Availability = 'Available'
        $result.Reason = 'PackageIndexNotFound'
        return [pscustomobject] $result
    }
    if ($StatusCode -ne 200) {
        throw "NuGet flat-container index query for package '$PackageId' version '$NormalizedVersion' returned HTTP $StatusCode. Publication state is unknown, so this is a failure rather than an occupied-version skip."
    }

    try {
        $index = ConvertFrom-Json -InputObject $Content -ErrorAction Stop
    }
    catch {
        throw "NuGet flat-container index response for '$PackageId' is not valid JSON: $($_.Exception.Message)"
    }
    if ($null -eq $index -or $index -isnot [pscustomobject]) {
        throw "NuGet flat-container index response for '$PackageId' is not a JSON object."
    }
    $versionsProperty = $index.PSObject.Properties['versions']
    if ($null -eq $versionsProperty) {
        throw "NuGet flat-container index response for '$PackageId' is missing the 'versions' property."
    }
    $versions = $versionsProperty.Value
    if ($versions -isnot [System.Array]) {
        throw "NuGet flat-container index response for '$PackageId' has a non-array 'versions' property."
    }

    $isListed = $false
    foreach ($listedVersion in $versions) {
        if ($listedVersion -isnot [string] -or [string]::IsNullOrWhiteSpace($listedVersion)) {
            throw "NuGet flat-container index response for '$PackageId' contains a non-string or empty version entry."
        }
        if ([string]::Equals($listedVersion, $NormalizedVersion, [System.StringComparison]::OrdinalIgnoreCase)) {
            $isListed = $true
        }
    }

    # Occupancy is an identity fact only. The published bytes, authors, and
    # build provenance are deliberately not inferred or compared here.
    $result.Availability = if ($isListed) { 'Occupied' } else { 'Available' }
    $result.Reason = if ($isListed) { 'VersionListed' } else { 'VersionNotListed' }
    return [pscustomobject] $result
}

function Get-NuGetVersionAvailability {
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter(Mandatory)]
        [string] $PackageId,

        [Parameter(Mandatory)]
        [string] $NormalizedVersion,

        [string] $FlatContainerBaseUri = 'https://api.nuget.org/v3-flatcontainer'
    )

    $indexUri = Get-NuGetFlatContainerIndexUri -PackageId $PackageId -FlatContainerBaseUri $FlatContainerBaseUri
    try {
        $response = Invoke-WebRequest `
            -Uri $indexUri `
            -Method Get `
            -Headers @{ Accept = 'application/json' } `
            -SkipHttpErrorCheck `
            -TimeoutSec 30 `
            -ErrorAction Stop
    }
    catch {
        throw "Could not query NuGet flat-container package index '$indexUri' for package '$PackageId' version '$NormalizedVersion': $($_.Exception.Message) Publication state is unknown, so this is a failure rather than a skip."
    }

    return ConvertFrom-NuGetFlatContainerIndexResponse `
        -PackageId $PackageId `
        -NormalizedVersion $NormalizedVersion `
        -StatusCode ([int] $response.StatusCode) `
        -Content ([string] $response.Content)
}
