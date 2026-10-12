<#
.SYNOPSIS
  Kontrollib, et DrawingPrep teegi, testide ja näidisjoonise failid vastavad SOURCE.md tabelile (SHA256 tekstist ilma BOM-i ja CR-ita).
.DESCRIPTION
  Tabelis on .cs-failid, mõlemad .csproj-failid ja examples/ all olev näidisjoonis. Fail, mida tabelis ei ole, on viga.
  Töötab nii Windows PowerShell 5.1 kui pwsh 7-ga.
.PARAMETER Update
  Arvutab räsid uuesti ja kirjutab need SOURCE.md tabelisse. Kasuta ainult koos muudatuse kirjeldusega SOURCE.md-s.
  Keeldub (exit 1, tabelit ei kirjutata), kui "ei"-rea fail on muutunud: muuda veerg "jah (Mx)"-ks ja kirjelda muudatus
  jaotises "Muudatused Calculaatori koodis", alles siis -Update. Keeldub ka siis, kui tabeli fail puudub või failil pole tabelis rida
  (uue faili korral lisa tabelisse rida räsiga `-`).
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
    # | `teegi fail` | `Calculaatori fail` või — | `SHA256` või - | ei / jah (Mx) / uus (Mx) |
    if ($lines[$i] -match '^\| `([^`]+)` \| (`[^`]+`|—) \| `([0-9a-f]{64}|-)` \| (jah|ei|uus)[^|]* \|$') {
        $rows += [pscustomobject]@{ Index = $i; Path = $Matches[1]; Calc = $Matches[2].Trim('`'); Hash = $Matches[3]; Kind = $Matches[4] }
    }
}
if ($rows.Count -eq 0) { throw 'SOURCE.md tabelist ei leitud ühtegi rida.' }

$listed = @{}
$failures = New-Object System.Collections.Generic.List[string]
$updated = New-Object System.Collections.Generic.List[string]
foreach ($row in $rows) {
    $file = Join-Path $root $row.Path
    if (-not (Test-Path -LiteralPath $file)) { $failures.Add("$($row.Path): fail puudub"); continue }
    $listed[(Resolve-Path -LiteralPath $file).Path.ToLowerInvariant()] = $true
    $hash = Get-NormalizedHash ([IO.File]::ReadAllText($file, $utf8))
    $changed = ($hash -ne $row.Hash)
    if ($Update) {
        if ($changed -and $row.Kind -eq 'ei' -and $row.Hash -ne '-') {
            # "ei" tähendab "sama mis Calculaatoris": räsi vaikne ümberarvutus peidaks muudetud faili.
            $failures.Add("$($row.Path): tabelis on 'ei', aga fail on muutunud: muuda veerg 'jah (Mx)'-ks ja kirjelda muudatus SOURCE.md jaotises 'Muudatused Calculaatori koodis', alles siis -Update")
        } elseif ($changed) {
            $lines[$row.Index] = $lines[$row.Index] -replace '`([0-9a-f]{64}|-)`', ('`' + $hash + '`')
            $updated.Add($row.Path)
        }
    } elseif ($changed) {
        $failures.Add("$($row.Path): räsi ei vasta SOURCE.md-le (muudetud ilma SOURCE.md uuenduseta?)")
    }
    if ($CalculaatorRepo -and $row.Kind -eq 'ei') {
        $original = Get-CalculaatorText $row.Calc
        if ($null -eq $original) { $failures.Add("$($row.Calc): ei leitud Calculaatori commit'ist $commit") }
        elseif ((Get-NormalizedHash $original) -ne $hash) { $failures.Add("$($row.Path): erineb Calculaatori failist $($row.Calc), kuigi tabelis on 'ei'") }
    }
}
# Tabelis peavad olema kõik teegi ja testide .cs- ja .csproj-failid ning kõik näidisjoonised.
foreach ($folder in @('DrawingPrep.Core', 'DrawingPrep.Regression', 'examples')) {
    $dir = Join-Path $root $folder
    if (-not (Test-Path -LiteralPath $dir)) { continue }
    $all = Get-ChildItem -LiteralPath $dir -Recurse -File | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }
    foreach ($item in $all) {
        $tracked = ($folder -eq 'examples') -or ($item.Extension -eq '.cs') -or ($item.Extension -eq '.csproj')
        if ($tracked -and -not $listed.ContainsKey($item.FullName.ToLowerInvariant())) { $failures.Add("$($item.FullName): fail puudub SOURCE.md tabelist") }
    }
}

if ($failures.Count -gt 0) {
    foreach ($failure in $failures) { Write-Host "FAIL: $failure" }
    if ($Update) { Write-Host 'SOURCE.md-d ei kirjutatud.' }
    exit 1
}
if ($Update) {
    [IO.File]::WriteAllLines($sourceFile, $lines, $utf8)
    foreach ($path in $updated) { Write-Host "Uuendatud: $path" }
    Write-Host "SOURCE.md räsid uuendatud ($($rows.Count) faili, neist $($updated.Count) muutunud)."
    exit 0
}
Write-Host "PASS: DrawingPrep $($rows.Count) faili vastavad SOURCE.md-le."
