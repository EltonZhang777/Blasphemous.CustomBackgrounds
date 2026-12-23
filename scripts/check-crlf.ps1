# Fails when a tracked C# file does not use CRLF line endings.
# Read-only: lists every offending file and exits 1.

$ErrorActionPreference = 'Stop'

$root = & git rev-parse --show-toplevel
if ($LASTEXITCODE -ne 0) {
    Write-Host 'Not inside a git repository.'
    exit 1
}

$files = @(& git -C $root -c core.quotePath=false ls-files -z -- '*.cs')
if ($LASTEXITCODE -ne 0) {
    Write-Host 'git ls-files failed.'
    exit 1
}

$bad = @()
foreach ($file in ($files -split "`0" | Where-Object { $_ -ne '' })) {
    $text = [System.IO.File]::ReadAllText((Join-Path $root $file))
    if ($text -match '(?<!\r)\n|\r(?!\n)') {
        $bad += $file
    }
}

if ($bad.Count -gt 0) {
    Write-Host 'Non-CRLF tracked C# files:'
    $bad | ForEach-Object { Write-Host "  $_" }
    exit 1
}

Write-Host 'All tracked C# files use CRLF.'
