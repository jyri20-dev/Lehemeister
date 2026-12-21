# Sorteerija S1: kontrollib, et third-party\dxfsorter\DxfSorter.Core failid on baitideni Jüri pin'itud commit'i omad
# (SHA-256 ilma CR-ita, nagu SORTER_SOURCE.md tabelis). Väljumiskood 0 = kõik vastab, 1 = mõni fail on muudetud, puudu või lisatud.
# Kasutus: powershell -ExecutionPolicy Bypass -File tools\sorter\Test-SorterSource.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$folder = Join-Path $root 'third-party\dxfsorter\DxfSorter.Core'
$manifest = Join-Path $root 'third-party\dxfsorter\SORTER_SOURCE.md'
$expected = @{}
foreach ($line in [IO.File]::ReadAllLines($manifest)) {
    if ($line -match '^\| `([^`]+\.vb)` \| `([0-9a-f]{64})` \|') { $expected[$Matches[1]] = $Matches[2] }
}
$sha = [Security.Cryptography.SHA256]::Create()
$bad = @()
$seen = @{}
foreach ($file in Get-ChildItem -LiteralPath $folder -Filter '*.vb' -File) {
    $seen[$file.Name] = $true
    $bytes = [IO.File]::ReadAllBytes($file.FullName) | Where-Object { $_ -ne 13 }
    $hash = -join ($sha.ComputeHash([byte[]]$bytes) | ForEach-Object { $_.ToString('x2') })
    if (-not $expected.ContainsKey($file.Name)) { $bad += "lisatud: $($file.Name)" }
    elseif ($expected[$file.Name] -ne $hash) { $bad += "muudetud: $($file.Name)" }
}
foreach ($name in $expected.Keys) { if (-not $seen.ContainsKey($name)) { $bad += "puudu: $name" } }
if ($bad.Count -gt 0) {
    $bad | ForEach-Object { Write-Output "DxfSorter.Core: $_" }
    Write-Output "SORTER SOURCE FAILED ($($bad.Count))"
    exit 1
}
Write-Output "SORTER SOURCE OK: $($expected.Count) faili vastavad SORTER_SOURCE.md-le"
exit 0
