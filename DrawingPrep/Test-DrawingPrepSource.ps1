<#
.SYNOPSIS
  Kontrollib, et DrawingPrep teegi ja testide failid vastavad SOURCE.md tabelile (SHA256 tekstist ilma BOM-i ja CR-ita).
.PARAMETER Update
  Arvutab räsid uuesti ja kirjutab need SOURCE.md tabelisse. Kasuta ainult koos muudatuse kirjeldusega SOURCE.md-s.
.PARAMETER CalculaatorRepo
  Calculaatori git-repo. Kui antud, kontrollitakse ka, et "ei"-ridade failid on samad mis lähte-commit'is.
#>
param([switch]$Update, [string]$CalculaatorRepo)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$sourceFile = Join-Path $root 'SOURCE.md'
$commit = 'bb7107b'
$utf8 = New-Object System.Text.UTF8Encoding $false

function Get-NormalizedHash([string]$text) {
    $clean = $text.TrimStart([char]0xFEFF).Replace("`r", '')
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash($utf8.GetBytes($clean)))).Replace('-', '').ToLowerInvariant() } finally { $sha.Dispose() }
}

function Get-CalculaatorText([string]$path) {
    # Binaarselt ajutisse faili: PowerShelli torus muutuks täpitähtede kodeering konsooli koodilehe järgi.
    $temp = [IO.Path]::GetTempFileName()
    try {
        $process = Start-Process -FilePath 'git' -ArgumentList @('-C', "`"$CalculaatorRepo`"", 'show', "${commit}:$path") -RedirectStandardOutput $temp -NoNewWindow -Wait -PassThru
        if ($process.ExitCode -ne 0) { return $null }
        return [IO.File]::ReadAllText($temp, $utf8)
    } finally { Remove-Item -LiteralPath $temp -ErrorAction SilentlyContinue }
}

$lines = [IO.File]::ReadAllLines($sourceFile, $utf8)
$rows = @()
for ($i = 0; $i -lt $lines.Length; $i++) {
    if ($lines[$i] -match '^\| `(DrawingPrep\.(Core|Regression)/[^`]+)` \| (`[^`]+`|—) \| `([0-9a-f]{64}|-)` \| (jah|ei|uus)[^|]* \|$') {
        $rows += [pscustomobject]@{ Index = $i; Path = $Matches[1]; Calc = $Matches[3].Trim('`'); Hash = $Matches[4]; Kind = $Matches[5] }
    }
}
if ($rows.Count -eq 0) { throw 'SOURCE.md tabelist ei leitud ühtegi rida.' }

$listed = @{}
$failures = @()
foreach ($row in $rows) {
    $file = Join-Path $root $row.Path
    if (-not (Test-Path -LiteralPath $file)) { $failures += "$($row.Path): fail puudub"; continue }
    $listed[(Resolve-Path -LiteralPath $file).Path.ToLowerInvariant()] = $true
    $hash = Get-NormalizedHash ([IO.File]::ReadAllText($file, $utf8))
    if ($Update) {
        $lines[$row.Index] = $lines[$row.Index] -replace '`([0-9a-f]{64}|-)`', ('`' + $hash + '`')
    } elseif ($hash -ne $row.Hash) {
        $failures += "$($row.Path): räsi ei vasta SOURCE.md-le (muudetud ilma SOURCE.md uuenduseta?)"
    }
    if ($CalculaatorRepo -and $row.Kind -eq 'ei') {
        $original = Get-CalculaatorText $row.Calc
        if ($null -eq $original) { $failures += "$($row.Calc): ei leitud Calculaatori commit'ist $commit" }
        elseif ((Get-NormalizedHash $original) -ne $hash) { $failures += "$($row.Path): erineb Calculaatori failist $($row.Calc), kuigi tabelis on 'ei'" }
    }
}
foreach ($folder in @('DrawingPrep.Core', 'DrawingPrep.Regression')) {
    $dir = Join-Path $root $folder
    if (-not (Test-Path -LiteralPath $dir)) { continue }
    Get-ChildItem -LiteralPath $dir -Recurse -Filter *.cs |
        Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' -and -not $listed.ContainsKey($_.FullName.ToLowerInvariant()) } |
        ForEach-Object { $failures += "$($_.FullName): fail puudub SOURCE.md tabelist" }
}

if ($Update) {
    [IO.File]::WriteAllLines($sourceFile, $lines, $utf8)
    Write-Host "SOURCE.md räsid uuendatud ($($rows.Count) faili)."
    exit 0
}
if ($failures.Count -gt 0) { $failures | ForEach-Object { Write-Host "FAIL: $_" }; exit 1 }
Write-Host "PASS: DrawingPrep $($rows.Count) faili vastavad SOURCE.md-le."
