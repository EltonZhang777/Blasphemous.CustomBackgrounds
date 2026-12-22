$ErrorActionPreference = 'Stop'

$rawFiles = & git -c core.quotePath=false ls-files -z -- '*.cs'
if ($LASTEXITCODE -ne 0) {
    Write-Error "git ls-files failed with exit code $LASTEXITCODE." -ErrorAction Continue
    exit 1
}

$files = @()
if ($null -ne $rawFiles) {
    $files = ([string]$rawFiles).Split([char]0, [System.StringSplitOptions]::RemoveEmptyEntries)
}

$invalidFiles = [System.Collections.Generic.List[string]]::new()
foreach ($file in $files) {
    $path = Join-Path -Path $PWD.ProviderPath -ChildPath $file
    $content = [System.IO.File]::ReadAllText($path)
    if ($content -match "(?<!\r)\n|\r(?!\n)") {
        $invalidFiles.Add($file)
    }
}

if ($invalidFiles.Count -gt 0) {
    Write-Error ("C# files must use CRLF: " + ($invalidFiles -join ', ')) -ErrorAction Continue
    exit 1
}

Write-Host "All tracked C# files use CRLF. Checked $($files.Count) C# files."
